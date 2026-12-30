using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Hermes.Storage
{
    // The closed set below is deliberate. User text, notes and journal results
    // are data only and cannot dispatch a command.
    internal enum ReviewKind { Calendar, Tomorrow, WorkingNotes }
    internal sealed class Responsibility
    {
        public string Name { get; set; }
        public ReviewKind Kind { get; set; }
        public string TaskName { get; set; }
        public string Zone { get; set; }
        public long FirstLocal { get; set; }
        public long EndLocal { get; set; }
        public int EveryDays { get; set; }
        public bool Notify { get; set; }
        public bool Paused { get; set; }
        public string Blocker { get; set; }
        public long LastDue { get; set; }
        public long LastInput { get; set; }
        public string LastReport { get; set; }

        internal bool OnChange { get { return EveryDays == -1; } }
        internal bool Waiting { get { return !String.IsNullOrWhiteSpace(Blocker); } }
        internal Responsibility Copy() { return (Responsibility)MemberwiseClone(); }

        internal void Validate()
        {
            if (String.IsNullOrWhiteSpace(Name) || Name.Length > 60 || Name.Any(Char.IsControl) ||
                String.IsNullOrWhiteSpace(Zone) || Zone.Length > 128 || !Enum.IsDefined(typeof(ReviewKind), Kind) ||
                (TaskName ?? "").Length > 48 || (TaskName ?? "").Any(Char.IsControl) ||
                (Kind == ReviewKind.WorkingNotes && String.IsNullOrWhiteSpace(TaskName)) ||
                EveryDays < -1 || EveryDays > 365 || (OnChange && Kind != ReviewKind.WorkingNotes) ||
                FirstLocal <= 0 || FirstLocal > DateTime.MaxValue.Ticks || EndLocal < new DateTime(FirstLocal).Date.Ticks ||
                EndLocal >= DateTime.MaxValue.Date.Ticks || LastDue < 0 || LastInput < 0 ||
                (Blocker ?? "").Length > 180 || (LastReport ?? "").Length > 800)
                throw new InvalidDataException("Check the rule name, task, repeat interval and end date.");
        }

        internal DateTime Local(DateTime utc)
        {
            return TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById(Zone));
        }

        // Return at most the most recent eligible occurrence. Local-clock arithmetic
        // keeps a daily 09:00 rule at 09:00 after daylight-saving transitions.
        internal DateTime? Occurrence(DateTime utc)
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(Zone);
            var first = new DateTime(FirstLocal);
            var today = TimeZoneInfo.ConvertTimeFromUtc(utc, zone).Date;
            var days = (today - first.Date).Days;
            if (days < 0) return null;
            var due = EveryDays <= 0 ? first : first.AddDays(days / EveryDays * EveryDays);
            for (int attempt = 0; attempt < 2 && due >= first; attempt++)
            {
                var instant = ScheduledUtc(due,zone);
                if (instant <= utc) return instant.Ticks > LastDue ? (DateTime?)instant : null;
                if (EveryDays <= 0) break;
                due = due.AddDays(-EveryDays);
            }
            return null;
        }

        private static DateTime ScheduledUtc(DateTime local, TimeZoneInfo zone)
        {
            // Both the preview and the worker advance a skipped spring minute to
            // the first valid time. Run a repeated autumn hour just once.
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
            return TimeZoneInfo.ConvertTimeToUtc(local,zone);
        }

        internal string NextCheck(DateTime utc)
        {
            if (Paused) return "Paused";
            if (Waiting) return "Awaiting input";
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(Zone);
                var end = new DateTime(EndLocal).Date;
                if (Local(utc).Date > end) return "End date reached";
                var first = new DateTime(FirstLocal);
                if (OnChange && ScheduledUtc(first,zone) <= utc) return "When working notes change";
                var due = Occurrence(utc);
                if (due.HasValue) return "Due now";
                var next = first;
                if (LastDue > 0)
                {
                    if (EveryDays <= 0) return "Complete";
                    var previous = TimeZoneInfo.ConvertTimeFromUtc(new DateTime(LastDue,DateTimeKind.Utc),zone);
                    if ((end - previous.Date).Days < EveryDays) return "No further check before the deadline";
                    next = previous.Date.AddDays(EveryDays) + first.TimeOfDay;
                }
                var local = TimeZoneInfo.ConvertTimeFromUtc(ScheduledUtc(next,zone),zone);
                return local.Date > end ? "No further check before the deadline" :
                    local.ToString("ddd d MMM yyyy, HH:mm",CultureInfo.GetCultureInfo("en-GB"));
            }
            catch (Exception e)
            {
                if (!(e is TimeZoneNotFoundException || e is InvalidTimeZoneException || e is ArgumentException)) throw;
                return "Review this schedule’s time zone";
            }
        }

        public override string ToString()
        {
            return Name + "   ·   " + (Paused ? "Paused" : Waiting ? "Decision needed" : OnChange ? "Watching working notes" :
                EveryDays == 0 ? "Once" : EveryDays == 1 ? "Daily" : "Every " + EveryDays + " days");
        }

        internal string Summary()
        {
            var kind = Kind == ReviewKind.Calendar ? "Calendar conflicts" : Kind == ReviewKind.Tomorrow ? "Evening briefing" : "Working notes · " + TaskName;
            return this + Environment.NewLine + kind + Environment.NewLine +
                "Next check  ·  " + NextCheck(DateTime.UtcNow) + Environment.NewLine +
                new DateTime(FirstLocal).ToString("dd MMM yyyy HH:mm") + " – " + new DateTime(EndLocal).ToString("dd MMM yyyy") +
                " · " + Zone + Environment.NewLine + (Notify ? "PC notice on change and timeline" : "Timeline only") +
                (Waiting ? Environment.NewLine + Environment.NewLine + Blocker : "") +
                (String.IsNullOrEmpty(LastReport) ? "" : Environment.NewLine + Environment.NewLine + LastReport);
        }
    }

    internal sealed class ResponsibilityBook
    {
        public List<Responsibility> Rules { get; set; }
        public List<string> Journal { get; set; }
        // Keep dates and labels separate from human-readable journal text. An
        // imported note or a rule title cannot masquerade as a completion.
        public List<FinishedReview> Completed { get; set; }
        internal sealed class FinishedReview
        {
            public long At { get; set; }
            public string Label { get; set; }
        }

        internal string Recap(DateTime day, TimeZoneInfo zone)
        {
            var names = Completed.Where(row => TimeZoneInfo.ConvertTimeFromUtc(
                new DateTime(row.At, DateTimeKind.Utc), zone).Date == day.Date).Select(row => row.Label).ToList();
            int pending = Rules.Count(row => row.Waiting);
            return (names.Count == 0 ? "" : " Completed today · " + String.Join(", ", names.Take(4)) +
                (names.Count > 4 ? " and " + (names.Count - 4) + " more" : "") + ".") +
                (pending == 0 ? "" : " Decision inbox · " + pending + " waiting.");
        }
        public bool Notice { get; set; }
        internal long Revision;
        internal bool Changed;
        public ResponsibilityBook() { Rules = new List<Responsibility>(); Journal = new List<string>(); Completed = new List<FinishedReview>(); }
        internal void Validate()
        {
            if (Rules == null || Rules.Count > 16 || Rules.Any(row => row == null) || Journal == null ||
                Journal.Count > 64 || Journal.Any(line => String.IsNullOrEmpty(line) || line.Length > 960))
                throw new InvalidDataException("Invalid scheduled work.");
            if (Completed == null || Completed.Count > 64 || Completed.Any(c => c == null || c.At <= 0 ||
                c.At > DateTime.MaxValue.Ticks || String.IsNullOrWhiteSpace(c.Label) || c.Label.Length > 60))
                throw new InvalidDataException("Invalid completed reviews.");
            foreach (var row in Rules) row.Validate();
        }
        internal void Record(Responsibility rule, string text, DateTime utc)
        {
            string entry = utc.ToString("yyyy-MM-dd HH:mm 'UTC'",CultureInfo.InvariantCulture) + "   ·   " + rule.Name + "   ·   " + text;
            Journal.Insert(0,entry.Length <= 960 ? entry : entry.Substring(0,959) + "…");
            if (Journal.Count > 64) Journal.RemoveAt(64);
            Changed = true;
        }
        internal void Put(Responsibility previous, Responsibility next, DateTime utc)
        {
            next.Validate();
            if (Rules.Any(r => r != previous && String.Equals(r.Name,next.Name,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Use a unique rule name.");
            if (previous == null && Rules.Count >= 16) throw new InvalidDataException("Limit reached. Cancel an old rule first.");
            if (new DateTime(next.EndLocal).Date < next.Local(utc).Date) throw new InvalidDataException("Choose an end date from today onwards.");
            bool reset = previous == null || previous.Kind != next.Kind || previous.TaskName != next.TaskName ||
                previous.Zone != next.Zone || previous.EveryDays != next.EveryDays || previous.FirstLocal != next.FirstLocal;
            if (reset)
            {
                next.LastDue = 0;
                next.LastInput = next.OnChange ? utc.Ticks : 0;
                next.LastReport = null;
                next.Blocker = null;
            }
            if (previous == null) Rules.Add(next);
            else Rules[Rules.IndexOf(previous)] = next;
            Record(next,previous == null ? "Scheduled." : "Schedule updated.",utc);
        }
        internal void Cancel(Responsibility row, DateTime utc)
        {
            if (Rules.Remove(row)) Record(row,"Cancelled.",utc);
        }

        internal string ChangeDeadline(string name, DateTime deadline, DateTime utc)
        {
            var old = Rules.SingleOrDefault(r => String.Equals(r.Name,name,StringComparison.OrdinalIgnoreCase));
            if (old == null) return null;
            if (deadline.Date < old.Local(utc).Date || deadline.Date < new DateTime(old.FirstLocal).Date)
                throw new InvalidDataException("Choose a deadline on or after today and the first check.");
            if (old.EndLocal == deadline.Date.Ticks) return "That deadline is already set.";
            var next = old.Copy();
            next.EndLocal = deadline.Date.Ticks;
            Put(old,next,utc);
            var message = "Deadline changed to " + deadline.ToString("d MMMM yyyy",CultureInfo.GetCultureInfo("en-GB")) +
                " for " + old.Name + ". " + (old.Paused ? "Still paused." : old.Waiting ? "Still waiting for input." : "The existing schedule continues.");
            Record(next,message,utc);
            return message;
        }
        internal void Pause(Responsibility row, DateTime utc)
        {
            row.Paused = !row.Paused;
            if (!row.Paused && row.Kind != ReviewKind.WorkingNotes) row.Blocker = null;
            Record(row,row.Paused ? "Paused." : "Resumed.",utc);
        }

        internal void Poll(DateTime utc, Func<Responsibility,NotebookEntry[]> notes, Func<Responsibility,string> calendar)
        {
            foreach (var rule in Rules.ToArray())
            {
                try
                {
                    var local = rule.Local(utc);
                    if (local.Date > new DateTime(rule.EndLocal).Date)
                    {
                        Rules.Remove(rule);
                        Record(rule,"End date reached.",utc);
                        continue;
                    }
                    if (rule.Paused || (rule.Waiting && rule.Kind != ReviewKind.WorkingNotes)) continue;
                    var due = rule.Occurrence(utc);
                    if (!due.HasValue) continue;
                    string report;
                    if (rule.Kind == ReviewKind.WorkingNotes)
                    {
                        var entries = notes(rule);
                        if (entries.Length == 0)
                        {
                            if (rule.OnChange || rule.Waiting) continue;
                            Block(rule,"Add a working note for “" + rule.TaskName + "” to continue.",utc);
                            continue;
                        }
                        var revision = entries.Max(n => n.UpdatedUtc.Ticks);
                        if (rule.OnChange && (revision <= rule.LastInput || revision < due.Value.Ticks)) continue;
                        rule.LastInput = revision;
                        // The journal retains topic names only. Body and source are
                        // never copied into the journal or desktop notification.
                        report = entries.Length + " working note(s). Latest title: " +
                            entries.OrderByDescending(n => n.UpdatedUtc).First().Topic + ".";
                    }
                    else report = calendar(rule);
                    if (String.IsNullOrWhiteSpace(report)) throw new InvalidDataException();
                    if (report.Length > 800) report = report.Substring(0,799) + "…";
                    if (!rule.OnChange) rule.LastDue = due.Value.Ticks;
                    if (rule.Notify && (rule.Waiting || rule.LastReport != report || rule.OnChange)) Notice = true;
                    rule.Blocker = null;
                    rule.LastReport = report;
                    Completed.Insert(0,new FinishedReview { At = utc.Ticks, Label = rule.Name });
                    if (Completed.Count > 64) Completed.RemoveAt(64);
                    Record(rule,"Completed. " + report,utc);
                    if (rule.EveryDays == 0) Rules.Remove(rule);
                }
                catch (Exception error)
                {
                    if (!(error is TimeZoneNotFoundException || error is InvalidTimeZoneException || error is InvalidDataException ||
                        error is IOException || error is InvalidOperationException || error is ArgumentException)) throw;
                    rule.Paused = true;
                    Block(rule,"Local check failed. Review the input and time zone, then resume.",utc);
                }
            }
        }

        private void Block(Responsibility row,string message,DateTime utc)
        {
            row.Blocker = message;
            if (row.Notify) Notice = true;
            Record(row,"Decision needed. " + message,utc);
        }
    }

    internal sealed partial class SettingsStore
    {
        private void CreateResponsibilities()
        {
            Execute("CREATE TABLE IF NOT EXISTS local_responsibilities_v1(id INTEGER PRIMARY KEY CHECK(id=1)," +
                "revision INTEGER NOT NULL CHECK(revision>0),payload TEXT NOT NULL CHECK(length(payload) BETWEEN 1 AND 1100000))");
        }
        internal ResponsibilityBook ReadResponsibilities()
        {
            return Query("SELECT revision,payload FROM local_responsibilities_v1 WHERE id=1",null,stmt => {
                string json = UnprotectConversation(ReadText(stmt,1),1100000,800000);
                var book = new JavaScriptSerializer { RecursionLimit = 6 }.Deserialize<ResponsibilityBook>(json);
                if (book == null) throw new InvalidDataException("No schedule.");
                book.Revision = Native.sqlite3_column_int64(stmt,0);
                book.Validate();
                return book;
            }).SingleOrDefault() ?? new ResponsibilityBook();
        }
        internal void SaveResponsibilities(ResponsibilityBook book)
        {
            book.Validate();
            var data = ProtectConversation(new JavaScriptSerializer { RecursionLimit = 6 }.Serialize(book));
            bool success = Update(book.Revision == 0 ? "INSERT OR IGNORE INTO local_responsibilities_v1 VALUES(1,1,?1)" :
                "UPDATE local_responsibilities_v1 SET revision=revision+1,payload=?1 WHERE id=1 AND revision=?2", stmt => {
                    BindText(stmt,1,data);
                    if (book.Revision != 0) BindInt(stmt,2,book.Revision);
                });
            if (!success) throw new InvalidDataException("Scheduled work changed. Reopen the manager before editing.");
            book.Revision++;
            book.Changed = false;
        }

        internal NotebookEntry[] TaskNotes(Responsibility rule)
        {
            return ReadNotebook(NotebookSection.Working).Where(n =>
                String.Equals(n.Folder,rule.TaskName,StringComparison.OrdinalIgnoreCase)).ToArray();
        }
    }
}
