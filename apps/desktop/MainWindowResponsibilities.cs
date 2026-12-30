using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Timer reviewsTimer;
        private ResponsibilityBook reviews;
        private bool managingReviews;

        private void StartResponsibilities()
        {
            if (settings == null || reviewsTimer != null || closing) return;
            reviewsTimer = new Timer { Interval = 15000 };
            reviewsTimer.Tick += delegate { PollResponsibilities(); };
            PollResponsibilities();
        }

        private void StopResponsibilities()
        {
            if (reviewsTimer != null) reviewsTimer.Dispose();
            reviewsTimer = null;
            reviews = null;
        }

        internal static void CheckDueResponsibilities(SettingsStore store, ResponsibilityBook book, DateTime now)
        {
            book.Poll(now,store.TaskNotes,rule => {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(rule.Zone);
                var today = TimeZoneInfo.ConvertTimeFromUtc(now,zone).Date;
                var appointments = store.ListScheduled();
                return rule.Kind == ReviewKind.Calendar ?
                    CalendarReview.ConflictsOn(appointments,today,zone) :
                    CalendarReview.Evening(appointments,store.ReadBriefing(),store.InboxCount(),today,zone) + book.Recap(today,zone);
            });
            if (book.Changed) store.SaveResponsibilities(book);
        }

        private void PollResponsibilities()
        {
            if (closing || managingReviews || reviewsTimer == null) return;
            if (voice != null && voice.IsTurnActive) { reviewsTimer.Start(); return; }
            try
            {
                PollWorkUpdates();
                if (reviews == null) reviews = settings.ReadResponsibilities();
                if (reviews.Rules.Count != 0) CheckDueResponsibilities(settings,reviews,DateTime.UtcNow);
                var settingsStyle = reviews.Notice ? settings.ReadDialogue() : null;
                if (reviews.Notice && settingsStyle.CheckIn == 2)
                {
                    reviews.Notice = false;
                    settings.SaveResponsibilities(reviews);
                }
                if (reviews.Notice && settingsStyle.AllowNotice(DateTime.Now) && !QuietNotifications && !hasTurn && (voice == null || !voice.IsTurnActive))
                {
                    reviews.Notice = false;
                    settings.SaveResponsibilities(reviews);
                    Append(HermesTheme.AssistantName,"Scheduled work has an update. Open the activity timeline to review it.",ink);
                    if (!ContainsFocus && tray != null)
                        tray.ShowBalloonTip(5000,RoninIdentity.Display,"Review scheduled work in the activity timeline.",ToolTipIcon.Info);
                }
                reviewsTimer.Enabled = reviews.Rules.Count != 0 || reviews.Notice || hasWorkSources;
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                reviews = null;
                reviewsTimer.Stop();
                Append(HermesTheme.AssistantName,"Scheduled reviews paused. Reopen the schedule manager to check local storage.",subdued);
            }
        }

        private DateTime workSourcesChecked = DateTime.MinValue;
        private bool hasWorkSources, pendingWorkNotice;

        private void PollWorkUpdates()
        {
            if (settings == null) return;
            DateTime now = DateTime.Now;
            if (workSourcesChecked.Date != now.Date)
            {
                pendingWorkNotice = RefreshWorkSources(settings, now, out hasWorkSources);
                workSourcesChecked = now.Date;
            }
            if (!pendingWorkNotice || QuietNotifications || hasTurn || (voice != null && voice.IsTurnActive)) return;
            var preferences = settings.ReadDialogue();
            if (!preferences.AllowNotice(now) && preferences.CheckIn != 2) return;
            pendingWorkNotice = false;
            if (!ConsumeWorkNotice(settings) || preferences.CheckIn == 2) return;
            Append(HermesTheme.AssistantName, "A local work or unread-mail export changed. Open Tasks > Work updates to review its summary.", ink);
            if (!ContainsFocus && tray != null)
                tray.ShowBalloonTip(5000, RoninIdentity.Display, "A local work or unread-mail export changed.", ToolTipIcon.Info);
        }

        internal static bool RefreshWorkSources(SettingsStore settings, DateTime now, out bool active)
        {
            active = false;
            bool pending = false;
            foreach (int id in new[] { 1, 2 })
            {
                var item = settings.BriefSource(id);
                if (item == null || item.Paused || string.IsNullOrWhiteSpace(item.Source)) continue;
                active = true;
                if (item.CheckedDay == LocalBriefSource.Day(now)) { pending |= item.Notice; continue; }
                try
                {
                    item.Refresh(id == 1, now);
                }
                catch (Exception error)
                {
                    if (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException ||
                        error is ArgumentException || error is System.ComponentModel.Win32Exception)
                    {
                        item.CheckedDay = LocalBriefSource.Day(now);
                        item.Missing = true;
                        item.Notice = false;
                    }
                    else throw;
                }
                settings.SaveBriefSource(id, item);
                pending |= item.Notice;
            }
            return pending;
        }

        internal static bool ConsumeWorkNotice(SettingsStore settings)
        {
            bool changed = false;
            foreach (int id in new[] { 1, 2 })
            {
                var item = settings.BriefSource(id);
                if (item == null || item.Paused || !item.Notice) continue;
                item.Notice = false;
                settings.SaveBriefSource(id, item);
                changed = true;
            }
            return changed;
        }

        private bool TryResponsibilities(string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).Trim().TrimEnd('.', '?', '!')).ToLowerInvariant();
            var deadline = Regex.Match(phrase,@"\A(?:set|change|move|extend) (?:the )?deadline (?:for|of) (.{1,60}) to (.+)\z");
            if (deadline.Success)
            {
                Append("You",text,ink);
                string answer;
                DateTime end;
                if (settings == null || managingReviews) answer = "Close the schedule editor before changing a deadline.";
                else if (!DateTime.TryParseExact(deadline.Groups[2].Value,
                    new[] { "yyyy-MM-dd","d/M/yyyy","d MMMM yyyy","d MMM yyyy" },
                    System.Globalization.CultureInfo.GetCultureInfo("en-GB"),System.Globalization.DateTimeStyles.None,out end))
                    answer = "Include the full date, for example 21 December 2027.";
                else try
                {
                    var pending = settings.ReadResponsibilities();
                    answer = pending.ChangeDeadline(deadline.Groups[1].Value.Trim(),end,DateTime.UtcNow);
                    if (answer == null) answer = "I couldn't find that exact rule. Open Schedule manager to see the names.";
                    else if (pending.Changed)
                    {
                        settings.SaveResponsibilities(pending);
                        reviews = pending;
                    }
                }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error) && !(error is TimeZoneNotFoundException) && !(error is InvalidTimeZoneException)) throw;
                    answer = "The deadline was not changed. Check the first date and time zone in Schedule manager.";
                }
                ReportAttachment(answer,false);
                return true;
            }
            if (Regex.IsMatch(phrase,@"\A(?:(?:show|check|view) (?:my |the )?)?(?:usage and capacity|task capacity|capacity overview)\z"))
            {
                Append("You",text,ink);
                string message;
                try
                {
                    message = settings == null ? "Local capacity unavailable." : CapacitySummary(settings,multiWork != null,watch.Running);
                }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error)) throw;
                    message = "Local capacity unavailable.";
                }
                ReportAttachment(message,false);
                return true;
            }
            if (Regex.IsMatch(phrase,@"\A(?:(?:show|open|review|check) (?:my |the )?)?(?:work updates|work brief|read-only mail brief|mail brief)\z"))
            { OpenWorkUpdates(null, EventArgs.Empty); return true; }
            var match = Regex.Match(phrase,@"\A(?:(?:show|open|view) (?:my |the )?)?(schedule manager|scheduled work|activity timeline|decision inbox)\z");
            if (!match.Success) return false;
            var name = match.Groups[1].Value;
            ManageResponsibilities(name == "activity timeline" ? 1 : name == "decision inbox" ? 2 : 0);
            return true;
        }

        internal static string CapacitySummary(SettingsStore store, bool group, bool sampling)
        {
            var book = store.ReadResponsibilities();
            return "Local capacity" + Environment.NewLine +
                (group ? "One request group running." : "Ready for a group of up to four requests.") +
                (sampling ? " A RAM check is active." : " No RAM check running.") + Environment.NewLine +
                book.Rules.Count + " of 16 schedule slots used, " + book.Rules.Count(r => r.Paused) + " paused, " +
                book.Rules.Count(r => r.Waiting) + " awaiting input." + Environment.NewLine +
                store.RoutineNames().Count + " of " + RoutinePlan.MaximumRoutines + " routines saved. " +
                store.ListScheduled().Count + " of 64 timer and reminder slots used." + Environment.NewLine +
                "External account allowances are unavailable to " + RoninIdentity.Display + ".";
        }

        private void OpenResponsibilities(object sender, EventArgs args) { ManageResponsibilities(0); }

        private void ManageResponsibilities(int page)
        {
            if (settings == null || closing || managingReviews || hasTurn || launchRequest != null) return;
            managingReviews = true;
            try
            {
                string revisit = null;
                ShowPlannerWindow(() => new ResponsibilitiesWindow(settings,page,websiteDecisions,url => revisit = url));
                if (!closing && revisit != null) ShowSiteWatch(revisit);
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                ReportAttachment("Scheduled work couldn't be loaded. Your saved rules were left intact.",false);
            }
            finally
            {
                managingReviews = false;
                reviews = null;
                PollResponsibilities();
            }
        }
    }

    internal sealed class ResponsibilitiesWindow : Form
    {
        private readonly SettingsStore store;
        private ResponsibilityBook book;
        private readonly Timer refresh = new Timer { Interval = 15000 };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = "Scheduled reviews" };
        private readonly TextBox detail = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, AccessibleName = "Selected review" };
        private readonly ComboBox page = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, AccessibleName = "View" };
        private readonly Button change, pause, cancel, answer;
        private readonly Label notice = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private Responsibility Selected { get { return list.SelectedItem as Responsibility; } }

        private readonly System.Collections.Generic.List<WebDecision> pendingSites;
        private readonly Action<string> revisit;

        internal ResponsibilitiesWindow(SettingsStore store,int section,
            System.Collections.Generic.List<WebDecision> pendingSites = null,Action<string> revisit = null)
        {
            this.pendingSites = pendingSites;
            this.revisit = revisit;
            this.store = store;
            book = store.ReadResponsibilities();
            SuspendLayout();
            PlannerStyle.Window(this,"Schedule manager",new Size(810,490),new Size(662,385));
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(14) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach (int height in new[] { 40,0,38,46 }) panel.RowStyles.Add(height == 0 ?
                new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.Absolute,height));
            HermesTheme.StyleChoice(page);
            page.Items.AddRange(new object[] { "Schedule manager", "Activity timeline", "Decision inbox" });
            page.SelectedIndex = section;
            page.SelectedIndexChanged += delegate { Reload(null); };
            var split = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill };
            split.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,44));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,56));
            PlannerStyle.Field(list);
            PlannerStyle.Field(detail);
            list.SelectedIndexChanged += delegate { SelectRule(); };
            split.Controls.Add(list,0,0);
            split.Controls.Add(detail,1,0);
            var actions = new FlowLayoutPanel { WrapContents = false, Dock = DockStyle.Fill };
            change = PlannerStyle.Button("Edit", () => Edit(Selected));
            pause = PlannerStyle.Button("Resume", () => Save(() => book.Pause(Selected,DateTime.UtcNow),Selected));
            cancel = PlannerStyle.Button("Cancel rule", () => {
                var request = list.SelectedItem as WebDecision;
                if (request != null) { pendingSites.Remove(request); Reload(null); return; }
                var target = Selected;
                if (target != null && SanityCheck.Confirm(this,"Cancel rule","“" + target.Name + "” will stop running on schedule.",
                    "Cancel this review and pause the rule if you might want it again."))
                    Save(() => book.Cancel(target,DateTime.UtcNow),null);
            });
            answer = PlannerStyle.Button("Add input", () => {
                var request = list.SelectedItem as WebDecision;
                if (request != null)
                {
                    if (revisit != null) { revisit(request.Address.AbsoluteUri); Close(); }
                    return;
                }
                using (var notes = new NotebookWindow(store,NotebookSection.Working,Selected.TaskName)) notes.ShowDialog(this);
                RefreshDue();
            });
            var close = PlannerStyle.Button("Close", Close);
            CancelButton = close;
            actions.Controls.AddRange(new Control[] { PlannerStyle.Button("New rule", () => Edit(null)),change,pause,cancel,answer,close });
            panel.Controls.Add(page,0,0);
            panel.Controls.Add(split,0,1);
            panel.Controls.Add(actions,0,2);
            panel.Controls.Add(notice,0,3);
            Controls.Add(panel);
            ResumeLayout(true);
            RefreshDue();
            refresh.Tick += delegate { if (Enabled) RefreshDue(); };
            Shown += delegate { refresh.Start(); };
        }

        private void SelectRule()
        {
            var row = Selected;
            var site = list.SelectedItem as WebDecision;
            cancel.Text = site != null ? "Dismiss" : "Cancel rule";
            answer.Text = site != null ? "Review site" : "Add input";
            change.Enabled = pause.Enabled = cancel.Enabled = row != null;
            answer.Enabled = row != null && row.Kind == ReviewKind.WorkingNotes;
            if (site != null) cancel.Enabled = answer.Enabled = true;
            pause.Text = row != null && row.Paused ? "Resume" : "Pause";
            detail.Text = site != null ? site.Description : row == null ? list.SelectedItem as string ?? "" : row.Summary();
        }

        private void Reload(Responsibility focus)
        {
            list.Items.Clear();
            if (page.SelectedIndex == 1) list.Items.AddRange(book.Journal.ToArray());
            else list.Items.AddRange(book.Rules.Where(r => page.SelectedIndex == 0 || r.Waiting).ToArray());
            if (page.SelectedIndex == 2 && pendingSites != null) list.Items.AddRange(pendingSites.ToArray());
            if (list.Items.Count > 0) list.SelectedIndex = focus == null ? 0 : Math.Max(0,list.Items.IndexOf(focus));
            SelectRule();
            if (list.Items.Count == 0) detail.Text = page.SelectedIndex == 0 ? "No active rules. Choose New rule." :
                page.SelectedIndex == 1 ? "No activity recorded yet." : "No decisions waiting.";
            notice.Text = "Checks run while " + RoninIdentity.Display + " is open. Missed checks run once on launch before the end date expires. The last 64 updates stay encrypted on this PC.";
        }

        private void RefreshDue()
        {
            try
            {
                long revision = book.Revision;
                MainWindow.CheckDueResponsibilities(store,book,DateTime.UtcNow);
                if (book.Revision != revision || list.Items.Count == 0) Reload(Selected);
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                refresh.Stop();
                notice.Text = "Checks paused. Reopen the manager to check your saved rules.";
                page.Enabled = list.Enabled = false;
                change.Enabled = answer.Enabled = cancel.Enabled = pause.Enabled = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) refresh.Dispose();
            base.Dispose(disposing);
        }

        private void Save(Action update, Responsibility focus)
        {
            try
            {
                update();
                store.SaveResponsibilities(book);
                if (focus != null && !focus.Waiting) page.SelectedIndex = 0;
                Reload(focus);
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                try { book = store.ReadResponsibilities(); Reload(null); }
                catch (Exception readError) { if (!Program.IsStorageError(readError)) throw; Close(); return; }
                notice.Text = "The change could not be saved. Review the rule and try again.";
            }
        }

        private void Edit(Responsibility old)
        {
            using (var form = new Form())
            {
                form.SuspendLayout();
                PlannerStyle.Window(form,"Schedule a local review",new Size(635,530),new Size(570,536));
                var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 11, Padding = new Padding(14) };
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,145));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                int n = 0;
                Action<string,Control> field = (title,control) => {
                    panel.RowStyles.Add(new RowStyle(SizeType.Absolute,37));
                    control.Dock = DockStyle.Top;
                    control.AccessibleName = title;
                    panel.Controls.Add(PlannerStyle.Text(title),0,n);
                    panel.Controls.Add(control,1,n++);
                };
                var name = new TextBox { MaxLength = 60, Text = old == null ? "" : old.Name };
                var kind = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList };
                kind.Items.AddRange(new object[] { "Calendar conflicts", "Evening briefing", "Review working notes" });
                kind.SelectedIndex = old == null ? 0 : (int)old.Kind;
                var task = new TextBox { MaxLength = 48, Text = old == null ? "" : old.TaskName };
                var zone = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList };
                var zones = TimeZoneInfo.GetSystemTimeZones().ToList();
                zone.Items.AddRange(zones.ToArray());
                zone.SelectedIndex = zones.FindIndex(z => z.Id == (old == null ? TimeZoneInfo.Local.Id : old.Zone));
                var first = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "ddd dd MMM yyyy HH:mm",
                    Value = old == null ? DateTime.Now.AddMinutes(5) : new DateTime(old.FirstLocal) };
                var repeat = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList };
                repeat.Items.AddRange(new object[] { "Once", "Every N days", "When a matching working note is saved" });
                repeat.SelectedIndex = old == null ? 1 : old.OnChange ? 2 : old.EveryDays == 0 ? 0 : 1;
                var interval = new NumericUpDown { Minimum = 1, Maximum = 365, Value = old == null ? 1 : Math.Max(1,old.EveryDays) };
                var end = new DateTimePicker { Value = old == null ? DateTime.Today.AddMonths(1) : new DateTime(old.EndLocal) };
                var notify = new HermesCheckBox { SwitchFace = true, RightSwitch = true, Text = "Also show a PC notice when a result changes", Checked = old != null && old.Notify };
                Action refresh = () => { interval.Enabled = repeat.SelectedIndex == 1; task.Enabled = kind.SelectedIndex == 2; };
                kind.SelectedIndexChanged += delegate { refresh(); };
                repeat.SelectedIndexChanged += delegate { refresh(); };
                refresh();
                foreach (var picker in new[] { kind, zone, repeat }) HermesTheme.StyleChoice(picker);
                PlannerStyle.Field(name);
                PlannerStyle.Field(task);
                PlannerStyle.Field(interval);
                SettingsSheet.Detail(interval);
                field("Rule name",name); field("Review",kind); field("Working task",task); field("Time zone",zone);
                field("First local time",first); field("Repeat",repeat); field("Days",interval); field("End date",end);
                field("Activity timeline",notify);
                var status = new Label { Dock = DockStyle.Fill, Text = "Working note triggers use the exact task name. No files or messages are sent." };
                panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                panel.Controls.Add(status,0,9);
                panel.SetColumnSpan(status,2);
                var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
                var save = PlannerStyle.Button("Save", () => {
                    var rule = old == null ? new Responsibility() : old.Copy();
                    rule.Name = name.Text.Trim();
                    rule.Kind = (ReviewKind)kind.SelectedIndex;
                    rule.TaskName = task.Enabled ? task.Text.Trim() : "";
                    if (zone.SelectedIndex < 0) { status.Text = "Choose an available time zone."; return; }
                    rule.Zone = zones[zone.SelectedIndex].Id;
                    rule.FirstLocal = first.Value.Date.AddHours(first.Value.Hour).AddMinutes(first.Value.Minute).Ticks;
                    rule.EndLocal = end.Value.Date.Ticks;
                    rule.EveryDays = repeat.SelectedIndex == 2 ? -1 : repeat.SelectedIndex == 0 ? 0 : (int)interval.Value;
                    rule.Notify = notify.Checked;
                    try
                    {
                        var pending = new ResponsibilityBook {
                            Rules = book.Rules.ToList(), Journal = book.Journal.ToList(), Completed = book.Completed.ToList(),
                            Notice = book.Notice, Revision = book.Revision
                        };
                        pending.Put(old,rule,DateTime.UtcNow);
                        store.SaveResponsibilities(pending);
                        book = pending;
                        page.SelectedIndex = 0;
                        Reload(rule);
                        form.DialogResult = DialogResult.OK;
                    }
                    catch (Exception error)
                    {
                        if (!Program.IsStorageError(error)) throw;
                        status.Text = error is InvalidDataException ? error.Message : "Could not save the schedule. Reopen the manager.";
                    }
                });
                var back = PlannerStyle.Button("Back", form.Close);
                form.CancelButton = back;
                actions.Controls.AddRange(new Control[] { save,back });
                panel.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
                panel.Controls.Add(actions,1,10);
                form.Controls.Add(panel);
                form.ResumeLayout(true);
                form.ShowDialog(this);
            }
        }
    }
}
