using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal static class DailyBriefing
    {
        private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");

        internal static string Day(DateTime local) { return local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        internal static bool Due(BriefingSettings prefs, DateTime local)
        {
            return prefs.Automatic && prefs.LastDay != Day(local);
        }

        internal static bool Matches(string text)
        {
            var phrase = IntentRouter.CommandText(text).ToLowerInvariant().Replace('’','\'').TrimEnd('.', '!', '?');
            if (phrase.StartsWith(RoninIdentity.Key + " ", StringComparison.Ordinal))
                phrase = IntentRouter.CommandText(phrase.Substring(RoninIdentity.Key.Length + 1));
            phrase = IntentRouter.WithoutClosingPlease(phrase);
            // Match whole requests. Mentioning a briefing in a reminder or
            // asking for a briefing about an unrelated topic is not consent.
            if (Regex.IsMatch(phrase,
                @"\A(?:(?:give me|read(?: me)?|show(?: me)?|start|run|let's hear|(?:can|could|may) i (?:have|get|hear)) )?" +
                @"(?:(?:my|the|a|today's) )?(?:(?:morning|daily) brief(?:ing)?|briefing)(?: for today| now)?\z")) return true;
            if (Regex.IsMatch(phrase,
                @"\A(?:talk me through|run me through|give me a (?:rundown|run down|summary) of|read(?: me)?|show me) " +
                @"(?:today|my day|the day|today's (?:agenda|schedule)|my (?:agenda|schedule)(?: for today| today)?)\z")) return true;
            switch (phrase)
            {
                case "what's on today": case "what is on today": case "what do i need to get done":
                case "what do i need to get done today": case "brief me on today": case "brief me for today":
                case "what's on the agenda today": case "what's on today's agenda": case "what's on my agenda":
                case "what's my day looking like": case "what does my day look like": case "what have i got on today":
                case "what's my plan for today": case "what's today looking like": case "what's my day like":
                case "what's on my agenda today": case "what's my morning briefing": case "what is my morning briefing":
                case "brief me": case "brief me now":
                case "morning, " + RoninIdentity.Key: case "morning " + RoninIdentity.Key: case "good morning, " + RoninIdentity.Key: case "good morning " + RoninIdentity.Key:
                    return true;
                default: return false;
            }
        }

        // Calendar previews share today's local snapshot with the spoken
        // briefing. They never mark it delivered, contact feeds or start speech.
        internal static string CalendarPreview(SettingsStore store, IEnumerable<ScheduledItem> scheduled,
            DateTime now, DialogueOptions style)
        {
            string local = Compose(store.ReadBriefing(), scheduled, store.InboxCount(), now.ToUniversalTime(), TimeZoneInfo.Local, style);
            return local.Replace(Environment.NewLine, Environment.NewLine + Environment.NewLine);
        }

        internal static string Compose(BriefingSettings prefs, IEnumerable<ScheduledItem> scheduled,
            int inboxCount, DateTime utcNow, TimeZoneInfo zone, DialogueOptions style = null)
        {
            // A local hour can repeat or disappear. Use local time for dates and labels only.
            var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
            var lines = new List<string>();
            var salutation = local.Hour < 12 ? "morning" : local.Hour < 18 ? "afternoon" : "evening";
            string greeting = "Good " + salutation + ", sir!";
            lines.Add((style == null ? greeting : style.AddressReply(greeting)) + " It's " + local.ToString("dddd d MMMM", British) + ".");
            var entries = scheduled.ToList();
            var reminders = entries.Where(s => !s.Timer).OrderBy(s => s.DueUtc)
                .Select(s => new { s.DueUtc, Time = TimeZoneInfo.ConvertTimeFromUtc(s.DueUtc, zone), Title = s.Message.Trim().TrimEnd('.') })
                .ToList();
            var overdue = reminders.Where(s => s.DueUtc < utcNow).ToList();
            var today = reminders.Where(s => s.DueUtc >= utcNow && s.Time.Date == local.Date).ToList();
            if (today.Count > 0)
            {
                for (int i = 0; i < today.Count; i += 2)
                {
                    string lead = i == 0 ? "On today's agenda, you have " :
                        (i + 2 >= today.Count ? "To finish, " : "After that, ");
                    var pair = today.Skip(i).Take(2).ToArray();
                    string join = pair.Length == 2 && pair[0].DueUtc == pair[1].DueUtc ? " and " : ", then ";
                    lines.Add(lead + String.Join(join,pair.Select(s => s.Title + " at " + s.Time.ToString("HH:mm", British))) + ".");
                }
                var soon = today[0].DueUtc - utcNow;
                if (soon.TotalMinutes < 60)
                {
                    int minutes = (int)Math.Ceiling(soon.TotalMinutes);
                    lines.Add(minutes == 0 ? "Your first reminder is due now." :
                        "Your first reminder is in " + minutes + (minutes == 1 ? " minute." : " minutes."));
                }
                bool simultaneous = false, close = false;
                for (int i = 1; i < today.Count; ++i)
                {
                    var gap = today[i].DueUtc - today[i-1].DueUtc;
                    if (gap.TotalMinutes >= 0 && gap.TotalMinutes < 1 && !simultaneous)
                    {
                        lines.Add("Two entries start at the same time, " + today[i].Time.ToString("HH:mm", British) + ".");
                        simultaneous = true;
                    }
                    else if (gap.TotalMinutes >= 1 && gap.TotalMinutes < 15 && !close)
                    {
                        int apart = (int)gap.TotalMinutes;
                        lines.Add("Mind the timing. " + today[i-1].Title + " and " + today[i].Title +
                            " start just " + apart + (apart == 1 ? " minute apart." : " minutes apart."));
                        close = true;
                    }
                }
            }
            else
            {
                lines.Add("The rest of today's calendar is clear.");
                var next = reminders.FirstOrDefault(s => s.Time.Date > local.Date);
                if (next != null) lines.Add("Next up, " + next.Title + " on " + next.Time.ToString("dddd d MMMM 'at' HH:mm", British) + ".");
            }
            if (overdue.Count > 0)
                lines.Add((overdue.Count == 1 ? "One overdue reminder" : overdue.Count + " overdue reminders") +
                    ", starting with " + overdue[0].Title + ".");
            string priority = prefs.PriorityOn(local);
            if (!String.IsNullOrWhiteSpace(priority))
                lines.Add("Your priority today is " + priority.Trim().TrimEnd('.') + ".");
            var tasks = (prefs.Tasks ?? "").Split('\r','\n').Select(t => t.Trim().TrimEnd('.')).Where(t => t.Length > 0).ToArray();
            if (tasks.Length > 0)
                lines.Add((tasks.Length == 1 ? "One task remains" : tasks.Length + " tasks remain") +
                    ", starting with " + String.Join(" and ",tasks.Take(2)) + ".");
            if (inboxCount > 0) lines.Add(inboxCount == 1 ? "One thought awaits review." : inboxCount + " thoughts await review.");
            bool weekday = local.DayOfWeek != DayOfWeek.Saturday && local.DayOfWeek != DayOfWeek.Sunday;
            if (prefs.FocusMinutes > 0 && (!prefs.FocusWeekdaysOnly || weekday) && local.Hour < 22 &&
                (tasks.Length > 0 || (!String.IsNullOrWhiteSpace(priority))) &&
                !zone.IsAmbiguousTime(local) && !zone.IsInvalidTime(local))
            {
                // Suggest a slot only. No note, title or time goes to external feeds.
                var gap = CalendarGaps.Describe(entries,"today",prefs.FocusMinutes,utcNow,zone);
                lines.Add("For " + prefs.FocusMinutes + " minutes of focus, here's what your calendar shows. " + gap);
            }
            return String.Join(Environment.NewLine, lines);
        }
    }

    internal sealed partial class MainWindow
    {
        private CancellationTokenSource briefingLifetime;
        private bool automaticBriefing;
        private bool BriefingPending { get { return briefingLifetime != null; } }

        private string NextDreamReminder()
        {
            if (settings == null || closing) return null;
            try
            {
                var utc = DateTime.UtcNow;
                var next = settings.ListScheduled().FirstOrDefault(r => !r.Timer && r.DueUtc >= utc);
                return next == null ? null : next.DueUtc.ToLocalTime().ToString("HH:mm · ddd d MMM", CultureInfo.GetCultureInfo("en-GB"))
                    + " · " + next.Message.Replace('\r', ' ').Replace('\n', ' ');
            }
            catch (Exception e) { if (!Program.IsStorageError(e)) throw; return null; }
        }

        private bool TryBriefing(string text, CommandSource source)
        {
            if (!DailyBriefing.Matches(text)) return false;
            Append("You", text, ink);
            workQuestion = null;
            RunBriefing(false, source);
            return true;
        }

        private LiveTrains railQuestion;
        private DateTime railUntil;
        private CommandSource railSource;

        // The weather, rail board and briefing are mutually exclusive. A new turn,
        // Stop, Escape or closing the window cancels either read.
        private async Task CheckPublicAnswer(string state, Func<CancellationToken,Task<string>> fetch, CommandSource source)
        {
            using (var active = new CancellationTokenSource())
            {
                briefingLifetime = active;
                try
                {
                    ShowState(state);
                    UpdateActions();
                    var result = (await fetch(active.Token)).Trim();
                    if (closing || IsDisposed || active.IsCancellationRequested || hasTurn) return;
                    ReportAttachment(result, ShouldReadAttachment(source));
                    if (source == CommandSource.Voice && assistant != null && voice != null &&
                        assistant.Preferences.HandsFree && !MicrophoneBlocked && !QuietSpeech)
                        voice.ListenAfterReply();
                }
                catch (OperationCanceledException) { }
                finally
                {
                    if (briefingLifetime == active)
                    {
                        briefingLifetime = null; automaticBriefing = false;
                        if (!closing && !IsDisposed) UpdateActions();
                    }
                }
            }
        }

        private void CancelBriefing()
        {
            var current = briefingLifetime;
            if (current == null) return;
            briefingLifetime = null; automaticBriefing = false;
            current.Cancel();
            if (!closing && !IsDisposed) { ShowState("Ready"); UpdateActions(); }
        }

        private void OfferAutomaticBriefing()
        {
            if (settings != null && !closing && voice != null && !hasTurn && !QuietSpeech && !FocusQuiet &&
                !BriefingPending && orbVolume.Level > 0 && !RoutineActive && !InboxActive && launchRequest == null)
                RunBriefing(true, CommandSource.Desktop);
        }

        private async void RunBriefing(bool automatic, CommandSource source)
        {
            CancelBriefing();
            if (settings == null) { ReportAttachment("Your local calendar is unavailable.", false); return; }
            using (var active = new CancellationTokenSource())
            {
                try
                {
                    var prefs = settings.ReadBriefing();
                    var day = DateTime.Now;
                    if (automatic && (!CanOfferNotice(day) || !DailyBriefing.Due(prefs, day))) return;
                    automaticBriefing = automatic;
                    briefingLifetime = active;
                    if (!automatic) ShowState("Preparing briefing");
                    UpdateActions();
                    if (automatic)
                    {
                        // Leave the recorded greeting intact, including its final syllable.
                        for (int i = 0; i < 200 && voice != null && voice.IsTurnActive; i++)
                            await Task.Delay(125, active.Token);
                    }
                    if (closing || IsDisposed || active.IsCancellationRequested || hasTurn || day.Date != DateTime.Today) return;
                    if (automatic && (!CanOfferNotice(DateTime.Now) || voice == null || voice.IsTurnActive || QuietSpeech || FocusQuiet || orbVolume.Level <= 0 ||
                        launchRequest != null || RoutineActive || InboxActive || checkpoint.Pending)) return;
                    // The greeting may have been playing while a task or priority was edited.
                    // Re-read before composing and marking the briefing delivered.
                    if (automatic && !DailyBriefing.Due(prefs = settings.ReadBriefing(), day)) return;
                    var message = DailyBriefing.Compose(prefs, settings.ListScheduled(), settings.InboxCount(),
                        DateTime.UtcNow, TimeZoneInfo.Local, assistant == null ? new DialogueOptions { Address = "" } : assistant.Dialogue);
                    if (prefs.Song) message += " " + BriefingTrack();
                    bool speak = automatic || ShouldReadAttachment(source);
                    if (automatic)
                    {
                        prefs.LastDay = DailyBriefing.Day(day);
                        settings.SaveBriefing(prefs);
                    }
                    // Begin local playback without waiting for either public feed.
                    // A new request or a mute cancels the outstanding supplement.
                    ReportAttachment(message, speak);
                    if (!automatic && source == CommandSource.Voice && assistant != null && voice != null &&
                        assistant.Preferences.HandsFree && !MicrophoneBlocked && !QuietSpeech)
                        voice.ListenAfterReply();
                    if (!prefs.Headlines && String.IsNullOrWhiteSpace(prefs.Town)) return;
                    string extras = (await BriefingSources.Extras(prefs, active.Token)).Trim();
                    if (extras.Length == 0 || closing || IsDisposed || hasTurn || day.Date != DateTime.Today ||
                        active.IsCancellationRequested || briefingLifetime != active || !Object.ReferenceEquals(lastReply, message)) return;
                    Append(HermesTheme.AssistantName, extras, ink);
                    lastReply = message + Environment.NewLine + extras;
                    // Never restart an interrupted answer or talk over a new capture.
                    if (speak && voice != null && voice.IsTurnActive && !voice.HasResume && !QuietSpeech && !FocusQuiet)
                        voice.EnqueueSpeech(extras);
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    if (!Program.IsStorageError(e)) throw;
                    if (!closing && !automatic && !active.IsCancellationRequested)
                        ReportAttachment("I couldn't read your briefing. Check your calendar and briefing settings.", false);
                }
                finally
                {
                    if (briefingLifetime == active)
                    {
                        briefingLifetime = null; automaticBriefing = false;
                        if (!closing && !IsDisposed) UpdateActions();
                    }
                }
            }
        }

        private void ShowBriefingSettings() { EditBriefingTasks(null,-2,false); }

        private void EditBriefingTasks(string preview, int row, bool complete)
        {
            CancelBriefing();
            if (settings == null) { ShowState("Local settings unavailable"); return; }
            if (voice != null) { CancelVoice(); voice.SuspendWake(true); }
            bool readNow = false;
            try
            {
                var prefs = settings.ReadBriefing();
                using (var dialog = UtilityWindow("Morning briefing", new Size(508, 570)))
                {
                    var tabs = SystemInformation.HighContrast ? new TabControl() : new AssistantSettingsDialog.SettingsTabs();
                    tabs.Dock = DockStyle.Fill;
                    dialog.Controls.Add(tabs);
                    var layout = AssistantSettingsDialog.Section(tabs,"Daily plan",dialog.BackColor,ink);
                    var extras = AssistantSettingsDialog.Section(tabs,"Music and news",dialog.BackColor,ink);
                    Func<string,Label> label = s => new Label { Text = s, AutoSize = true, MaximumSize = new Size(442,0),
                        ForeColor = subdued, Margin = new Padding(3,8,3,4) };
                    Func<string,bool,CheckBox> option = (s,on) => new HermesCheckBox { Text = s, Checked = on,
                        Dock=DockStyle.Top, SwitchFace=true, RightSwitch=true, AutoSize = true, Margin = new Padding(3,6,3,3) };
                    var automatic = option("Read once daily after the first sound unmute", prefs.Automatic);
                    var planningDay = DateTime.Today;
                    var daily = new TextBox { AccessibleName = "Today's priority", Dock = DockStyle.Top, MaxLength = 140,
                        BackColor = surface, ForeColor = ink, Text = prefs.PriorityOn(planningDay) };
                    var list = new TextBox { Multiline = true, Height = 85, AccessibleName = "Outstanding tasks", MaxLength = 600,
                        ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Top, BackColor = surface, ForeColor = ink, Text = prefs.Tasks };
                    PlannerStyle.Field(list);
                    var forecast = option("Include weather from Open-Meteo", !String.IsNullOrWhiteSpace(prefs.Town));
                    var town = new TextBox { AccessibleName = "Town and country", Dock = DockStyle.Top, MaxLength = 75,
                        BackColor = surface, ForeColor = ink, Text = prefs.Town, Enabled = forecast.Checked };
                    forecast.CheckedChanged += delegate { town.Enabled = forecast.Checked; };
                    var news = option("Include two headlines from BBC News", prefs.Headlines);
                    var song = option("Suggest a track from Personal Soundtrack", prefs.Song);
                    layout.Controls.Add(automatic);
                    layout.Controls.Add(label("Say “Brief me” for today’s agenda, priorities and tasks. Speech stays on this PC."));
                    layout.Controls.Add(label("Today's priority · also shown in Day planner"));
                    layout.Controls.Add(new SettingsField(daily));
                    layout.Controls.Add(label("Outstanding tasks · one per line, remove when done"));
                    layout.Controls.Add(new SettingsField(list));
                    if(row>=-1)
                    {
                        var lines=TaskLines(prefs.Tasks);
                        int selected=-1, next=0;
                        for(int n=0;n<lines.Length;n++)
                            if(!String.IsNullOrWhiteSpace(lines[n]) && next++==row) {selected=n;break;}
                        int from=list.TextLength, count=0;
                        if(row==-1)
                        {
                            if(list.TextLength>0 && !list.Text.EndsWith("\n") && list.TextLength+2<=list.MaxLength)
                                list.AppendText(Environment.NewLine);
                            from=list.TextLength;
                        }
                        else if(selected>=0 && preview==prefs.Tasks)
                        {
                            string value=lines[selected];
                            string heading=String.Join(Environment.NewLine,lines.Take(selected));
                            if(complete)
                            {
                                list.Text=String.Join(Environment.NewLine,lines.Where((line,i)=>i!=selected));
                                layout.Controls.Add(label("Save to mark this task done, or cancel to keep it on the list.  "+value));
                            }
                            else
                            {
                                list.Text=String.Join(Environment.NewLine,lines);
                                count=value.Length;
                            }
                            from=Math.Min(list.TextLength,heading.Length+(selected>0 ? Environment.NewLine.Length : 0));
                        }
                        else layout.Controls.Add(label("Your list changed. Check the current lines before editing."));
                        dialog.Shown+=delegate {list.Focus();list.Select(from,count);list.ScrollToCaret();};
                    }
                    var focus = new SettingsChoice { AccessibleName = "Focus time suggestion", Dock=DockStyle.Top,
                        DropDownStyle=ComboBoxStyle.DropDownList, BackColor=surface, ForeColor=ink };
                    HermesTheme.StyleChoice(focus);
                    foreach (int minutes in BriefingSettings.FocusOptions)
                        focus.Items.Add(minutes==0 ? "Off" : minutes+" minutes");
                    focus.SelectedIndex = Array.IndexOf(BriefingSettings.FocusOptions,prefs.FocusMinutes);
                    var weekdays = option("Weekdays only",prefs.FocusWeekdaysOnly);
                    weekdays.Enabled=focus.SelectedIndex>0;
                    focus.SelectedIndexChanged += delegate { weekdays.Enabled=focus.SelectedIndex>0; };
                    layout.Controls.Add(label("Suggest focus time for a priority or task · no booking"));
                    layout.Controls.Add(focus);
                    layout.Controls.Add(weekdays);
                    extras.Controls.Add(label("Optional additions to your daily plan"));
                    extras.Controls.Add(song);
                    extras.Controls.Add(news);
                    extras.Controls.Add(forecast);
                    extras.Controls.Add(label("Town, country · sent to Open-Meteo only when enabled"));
                    extras.Controls.Add(new SettingsField(town));
                    var actions = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Top, Height = 50, Margin = new Padding(0,15,0,0) };
                    foreach (var width in new[] { 40, 30, 30 }) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
                    var run = MakeButton("Save and brief", true);
                    var save = MakeButton("Save", false);
                    var cancel = MakeButton("Cancel", false);
                    cancel.DialogResult = DialogResult.Cancel;
                    dialog.CancelButton = cancel;
                    actions.Controls.Add(run); actions.Controls.Add(save); actions.Controls.Add(cancel);
                    actions.Dock = DockStyle.Bottom;
                    dialog.Controls.Add(actions);
                    tabs.BringToFront();
                    var prompt = label("Add your town or turn weather off to save.");
                    prompt.ForeColor = Paper.Ink;
                    extras.Controls.Add(prompt);
                    EventHandler validate = delegate {
                        bool valid = !forecast.Checked || town.Text.Trim().Length >= 2;
                        run.Enabled = save.Enabled = valid;
                        prompt.Visible = !valid;
                    };
                    town.TextChanged += validate;
                    forecast.CheckedChanged += validate;
                    validate(null, EventArgs.Empty);
                    EventHandler apply = (sender,args) => {
                        prefs.Automatic = automatic.Checked;
                        prefs.SetPriority(planningDay, daily.Text);
                        prefs.Tasks = list.Text.Trim();
                        prefs.FocusMinutes = BriefingSettings.FocusOptions[focus.SelectedIndex];
                        prefs.FocusWeekdaysOnly = weekdays.Checked;
                        prefs.Song = song.Checked;
                        prefs.Headlines = news.Checked;
                        prefs.Town = forecast.Checked ? town.Text.Trim() : "";
                        dialog.DialogResult = sender == run ? DialogResult.Yes : DialogResult.OK;
                    };
                    save.Click += apply;
                    run.Click += apply;
                    dialog.ResumeLayout(true);
                    var result = dialog.ShowDialog(this);
                    if (result != DialogResult.OK && result != DialogResult.Yes) return;
                    settings.SaveBriefing(prefs);
                    RefreshTasks();
                    readNow = result == DialogResult.Yes;
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                ShowState("Briefing settings unavailable");
            }
            finally { if (voice != null) voice.SuspendWake(false); }
            if (readNow) Submit("Give me my briefing");
        }
    }
}
