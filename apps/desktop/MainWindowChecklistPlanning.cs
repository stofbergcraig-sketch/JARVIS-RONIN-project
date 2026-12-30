using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal static class CalendarReview
    {
        private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");
        private static readonly Regex Conflicts = new Regex(
            @"\A(?:check (?:my |the )?calendar for conflicts|(?:check|show|find|flag) (?:(?:my |the )?calendar |(?:my |any )?)conflicts|(?:do i have|are there) any calendar conflicts)(?: (?<day>today|tomorrow))?\z",
            RegexOptions.CultureInvariant);

        internal static bool TryConflictDay(string command, out int offset)
        {
            var match = Conflicts.Match(command);
            offset = match.Groups["day"].Value == "tomorrow" ? 1 : 0;
            return match.Success;
        }

        internal static string ConflictsOn(IEnumerable<ScheduledItem> schedule, DateTime day, TimeZoneInfo zone)
        {
            var reminders = schedule.Where(item => !item.Timer).ToArray();
            var entries = OnDay(reminders, day, zone).ToArray();
            var durationWarnings = new List<string>();
            var prior = OnDay(reminders, day.AddDays(-1), zone).Concat(entries).ToArray();
            foreach (var start in prior)
            {
                var duration = Regex.Match(start.Title, @"\bfor (\d{1,3})\s*(h(?:ou)?rs?|hours?|mins?|minutes?)\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!duration.Success) continue;
                int minutes = int.Parse(duration.Groups[1].Value, British) *
                    (duration.Groups[2].Value.StartsWith("h",StringComparison.OrdinalIgnoreCase) ? 60 : 1);
                if (minutes < 1 || minutes > 1440) continue;
                var end = start.Utc.AddMinutes(minutes);
                foreach (var next in entries.Where(e => e.Utc > start.Utc && e.Utc < end.AddMinutes(15)))
                {
                    if (durationWarnings.Count == 3) break;
                    durationWarnings.Add(start.Title + (next.Utc < end ? " overlaps " : " leaves under 15 minutes before ") +
                        next.Title + " at " + next.Time.ToString("HH:mm", British) + ".");
                }
                if (durationWarnings.Count == 3) break;
            }
            var collisions = entries.GroupBy(entry => entry.Time.ToString("HH:mm", British))
                .Where(group => group.Count() > 1).ToArray();
            var tight = new List<string>();
            for (int i = 1; i < entries.Length; i++)
            {
                var previous = entries[i - 1];
                var next = entries[i];
                var gap = next.Utc - previous.Utc;
                if (previous.Time.ToString("HH:mm", British) == next.Time.ToString("HH:mm", British) ||
                    gap <= TimeSpan.Zero || gap >= TimeSpan.FromMinutes(15)) continue;
                if (tight.Count < 3)
                    tight.Add(previous.Time.ToString("HH:mm", British) + " to " + next.Time.ToString("HH:mm", British));
            }
            var lines = new List<string> { day.ToString("dddd d MMMM", British) + "." };
            if (collisions.Length == 0 && tight.Count == 0 && durationWarnings.Count == 0) lines.Add("No reminders share a start minute or start less than 15 minutes apart.");
            lines.AddRange(durationWarnings);
            foreach (var group in collisions.Take(3))
                lines.Add(group.Key + " has " + group.Count() + " reminder starts, including " +
                    String.Join(" and ", group.Take(2).Select(entry => entry.Title)) + ".");
            if (collisions.Length > 3) lines.Add((collisions.Length - 3) + " more shared start times appear in Calendar.");
            if (tight.Count > 0)
                lines.Add("Check travel time for closely spaced starts, including " + String.Join(", ", tight) + ".");
            lines.Add(RoninIdentity.Display + " Calendar stores start times. Lengths are estimated only where titles say how long. Check actual travel time.");
            return String.Join(" ", lines);
        }

        internal static string Evening(IEnumerable<ScheduledItem> schedule, BriefingSettings preferences, int thoughts,
            DateTime localDay, TimeZoneInfo zone)
        {
            var tomorrow = localDay.Date.AddDays(1);
            var entries = OnDay(schedule, tomorrow, zone).ToArray();
            var tasks = (preferences.Tasks ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(task => task.Trim().TrimEnd('.')).Where(task => task != "").ToArray();
            var result = new List<string> { "Evening briefing." };
            result.Add(entries.Length == 0 ? "There are no reminders in " + RoninIdentity.Display + " Calendar tomorrow." :
                "Tomorrow, " + String.Join(", then ", entries.Take(3)
                    .Select(entry => entry.Title + " at " + entry.Time.ToString("HH:mm", British))) + ".");
            if (entries.Length > 3) result.Add("There are " + (entries.Length - 3) + " more calendar reminders.");
            string priority = preferences.PriorityOn(tomorrow);
            if (!String.IsNullOrWhiteSpace(priority))
                result.Add("Tomorrow's saved priority is " + priority.Trim().TrimEnd('.') + ".");
            if (tasks.Length > 0) result.Add(tasks.Length + (tasks.Length == 1 ? " open task" : " open tasks") + ", starting with " + tasks[0] + ".");
            if (thoughts > 0) result.Add(thoughts + (thoughts == 1 ? " thought awaits review." : " thoughts await review."));
            if (tasks.Length == 0 && thoughts == 0) result.Add("Your saved task list and thought inbox are clear.");
            return String.Join(" ", result);
        }

        private sealed class CalendarStart
        {
            internal DateTime Time, Utc;
            internal string Title;
        }

        private static IEnumerable<CalendarStart> OnDay(IEnumerable<ScheduledItem> schedule, DateTime day, TimeZoneInfo zone)
        {
            return schedule.Where(item => !item.Timer).OrderBy(item => item.DueUtc)
                .Select(item => new CalendarStart { Time = TimeZoneInfo.ConvertTimeFromUtc(item.DueUtc, zone),
                    Utc = item.DueUtc, Title = item.Message.Trim().TrimEnd('.') })
                .Where(item => item.Time.Date == day.Date);
        }
    }

    internal sealed partial class MainWindow
    {
        private bool TryChecklistPlanning(string text, CommandSource source)
        {
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant()
                .Replace('’', '\'').TrimEnd('.', '!', '?'));
            bool evening = phrase == "evening briefing" || phrase == "give me my evening briefing" || phrase == "read my evening briefing";
            int dayOffset;
            if (!CalendarReview.TryConflictDay(phrase, out dayOffset) && !evening) return false;
            Append("You", text, ink);
            workQuestion = null;
            string message = "Your local calendar is unavailable.";
            if (settings != null)
            {
                try
                {
                    var scheduled = settings.ListScheduled();
                    message = evening ? CalendarReview.Evening(scheduled, settings.ReadBriefing(), settings.InboxCount(),
                        DateTime.Today, TimeZoneInfo.Local) + settings.ReadResponsibilities().Recap(DateTime.Today,TimeZoneInfo.Local) :
                        CalendarReview.ConflictsOn(scheduled, DateTime.Today.AddDays(dayOffset), TimeZoneInfo.Local);
                }
                catch (Exception error) { if (!Program.IsStorageError(error)) throw; }
            }
            // Calendar entries and tasks may be private. This readout stays local.
            ReportAttachment(message, false);
            return true;
        }

        internal static bool TrySavedExchangeSearch(string text, out string query)
        {
            var value = Regex.Match(IntentRouter.CommandText(text).Trim().TrimEnd('.', '!', '?'),
                @"\A(?:open|show|search) (?:my )?saved (?:chats|conversations|exchanges)(?: for (?<query>[^\r\n]{1,120}))?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            query = value.Groups["query"].Value.Trim();
            return value.Success;
        }

        private bool TryEngineeringViewer(string text, bool fromComposer)
        {
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).Trim().TrimEnd('.', '!', '?')).ToLowerInvariant();
            foreach (var viewer in OwnedForms.OfType<EngineeringViewer>())
            {
                if (!viewer.Visible || viewer.WindowState == System.Windows.Forms.FormWindowState.Minimized ||
                    !viewer.TryCommand(phrase)) continue;
                if (fromComposer) command.Clear();
                viewer.Activate();
                return true;
            }
            if (!Regex.IsMatch(phrase,
                @"\A(?:open (?:the )?(?:engineering viewer|cad viewer|assembly viewer|forge)|engineering viewer|cad viewer|(?:the )?forge)\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            if (fromComposer) command.Clear();
            EngineeringViewer.Open(this, phrase.EndsWith("forge", StringComparison.Ordinal));
            return true;
        }
    }
}
