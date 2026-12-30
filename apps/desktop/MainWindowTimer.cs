using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private static readonly string[] TimerUnits = { "seconds", "minutes", "hours", "days" };
        private static readonly int[] TimerUnitSeconds = { 1, 60, 3600, 86400 };

        private Bitmap timerFace;
        private readonly FocusCountdown focusCountdown = new FocusCountdown();
        private Timer countdownUpdates;
        private string lastCountdownCaption;
        private bool siteNoticeHeld;

        private bool FocusQuiet { get { return focusCountdown.Kind == CountdownKind.Focus; } }
        private string FocusCaption { get { return focusCountdown.Caption; } }

        private string FocusCommand(string phrase)
        {
            CheckCountdownExpiry(null, EventArgs.Empty);
            bool wasQuiet = FocusQuiet;
            string reply;
            // Offline transcription can render sentence-ending punctuation as a comma.
            if (!focusCountdown.Handle(phrase.TrimEnd(',', ' '), out reply)) return null;
            if (wasQuiet && !FocusQuiet) ReleaseFocusNotices();
            if (focusCountdown.Kind != CountdownKind.None && !focusCountdown.Paused)
            {
                if (countdownUpdates == null)
                {
                    countdownUpdates = new Timer { Interval = 250 };
                    countdownUpdates.Tick += CheckCountdownExpiry;
                    Disposed += delegate { countdownUpdates.Dispose(); };
                }
                countdownUpdates.Start();
            }
            else if (countdownUpdates != null)
                countdownUpdates.Stop();
            RefreshCountdownCaption();
            return reply;
        }

        private void CheckCountdownExpiry(object sender, EventArgs args)
        {
            if (closing || IsDisposed) return;
            var completed = focusCountdown.TakeExpired();
            if (completed != CountdownKind.None)
            {
                if (countdownUpdates != null) countdownUpdates.Stop();
                bool didFocus = completed == CountdownKind.Focus;
                string message = didFocus ? "Focus session complete." : "Break time is up.";
                Append(HermesTheme.AssistantName, message, ink);
                if (!ContainsFocus && !QuietNotifications && tray != null)
                    tray.ShowBalloonTip(5000, RoninIdentity.Display, message, ToolTipIcon.Info);
                if (didFocus) ReleaseFocusNotices();
            }
            RefreshCountdownCaption();
        }

        private void RefreshCountdownCaption()
        {
            string caption = FocusCaption;
            if (caption == lastCountdownCaption) return;
            lastCountdownCaption = caption;
            RefreshActivityLabel();
            UpdateCoreActivity();
        }

        private void ReleaseFocusNotices()
        {
            if (closing || IsDisposed) return;
            RefreshSchedule(this, EventArgs.Empty);
            if (!siteNoticeHeld) return;
            siteNoticeHeld = false;
            Append(HermesTheme.AssistantName, "A watched page changed during focus. Check Website Watch for its latest status.", ink);
        }

        private void PaintTimerFace()
        {
            using (var g = Graphics.FromImage(timerFace))
            using (var pen = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : Paper.Ink, 3.2f))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.DrawEllipse(pen, 5, 5, 38, 38);
                g.DrawLine(pen, 24, 24, 24, 12);
                g.DrawLine(pen, 24, 24, 33, 29);
            }
        }

        private Button timerButton;

        private void AddTimerButton()
        {
            var button = timerButton = MakeButton("Timers", false);
            ((DesktopButton)button).ToolFace = true;
            button.Name = button.AccessibleName = "Timers";
            button.AccessibleDescription = "Start a timer or see your pending timers.";
            button.Margin = new Padding(3, 3, 0, 3);
            timerFace = new Bitmap(48, 48);
            PaintTimerFace();
            button.Image = timerFace;
            var menu = HermesTheme.Menu();
            button.ContextMenuStrip = menu;
            foreach (int minutes in new[] { 1, 5, 10, 25 })
            {
                string duration = minutes + (minutes == 1 ? " minute" : " minutes");
                menu.Items.Add(duration, null, delegate { Submit("Set a timer for " + duration); });
            }
            menu.Items.Add("Custom duration…", null, delegate { SetCustomTimer(); });
            menu.Items.Add("List timers", null, delegate { Submit("List timers"); });
            menu.Items.Add(new ToolStripSeparator());
            AddCountdownChoices(menu);
            var tip = new ToolTip();
            tip.SetToolTip(button, "Start or list timers");
            button.Click += delegate { PresentMenu(button, menu); };
            button.Disposed += delegate { tip.Dispose(); menu.Dispose(); timerFace.Dispose(); };
            footer.Controls.Add(button, 1, 0);
            footer.SetRowSpan(button, 2);
        }

        private void AddFocusMenu(ContextMenuStrip menu)
        {
            var choices = HermesTheme.Menu();
            menu.Items.Add(new ToolStripMenuItem("Break and focus timers") { DropDown = choices });
            AddCountdownChoices(choices);
        }

        private void AddCountdownChoices(ContextMenuStrip menu)
        {
            var startBreak = menu.Items.Add("Take a 5-minute break", null, delegate { Submit("Take a five-minute break"); });
            var startFocus = menu.Items.Add("Lock in for 45 minutes", null, delegate { Submit("Lock in for 45 minutes"); });
            var sessionStatus = menu.Items.Add("Session status");
            var pause = menu.Items.Add("Pause session", null, delegate { ControlCountdown("Pause"); });
            var resume = menu.Items.Add("Resume session", null, delegate { ControlCountdown("Resume"); });
            var cancelSession = menu.Items.Add("Cancel session", null, delegate { ControlCountdown("Cancel"); });
            sessionStatus.Enabled = false;
            menu.Opening += delegate {
                bool active = focusCountdown.Kind != CountdownKind.None;
                startBreak.Enabled = startFocus.Enabled = !active;
                sessionStatus.Visible = pause.Visible = resume.Visible = cancelSession.Visible = active;
                sessionStatus.Text = FocusCaption ?? "";
                pause.Enabled = !focusCountdown.Paused;
                resume.Enabled = focusCountdown.Paused;
            };
        }

        private void ControlCountdown(string action)
        {
            switch (focusCountdown.Kind)
            {
                case CountdownKind.Break: Submit(action + " break timer"); break;
                case CountdownKind.Focus: Submit(action + " focus timer"); break;
            }
        }

        private void SetCustomTimer()
        {
            if (closing || hasTurn || launchRequest != null) return;
            using (var dialog = new Form
            {
                Text = "Set a timer", ClientSize = new Size(338, 138), BackColor = BackColor, ForeColor = ink,
                FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = new Font("Segoe UI", 10F)
            })
            {
                WindowEntrance.Prepare(dialog);
                dialog.SuspendLayout();
                dialog.AutoScaleDimensions = new SizeF(96f,96f);
                dialog.AutoScaleMode = AutoScaleMode.Dpi;
                var fields = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 3 };
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                fields.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
                fields.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
                var label = new Label { Text = "Duration", AutoSize = true, ForeColor = ink };
                fields.Controls.Add(label, 0, 0);
                fields.SetColumnSpan(label, 2);
                var count = new NumericUpDown { Dock = DockStyle.Top, AccessibleName = "Timer duration",
                    Minimum = 1, Maximum = LocalTools.MaximumDuration / 60, Value = 5, BackColor = surface, ForeColor = ink };
                var units = new SettingsChoice { Dock = DockStyle.Top, AccessibleName = "Timer unit",
                    DropDownStyle = ComboBoxStyle.DropDownList, BackColor = surface, ForeColor = ink };
                SettingsSheet.Detail(count);
                HermesTheme.StyleChoice(units);
                units.Items.AddRange(TimerUnits);
                units.SelectedIndex = 1;
                units.SelectedIndexChanged += delegate { count.Maximum = LocalTools.MaximumDuration / TimerUnitSeconds[units.SelectedIndex]; };
                fields.Controls.Add(count, 0, 1);
                fields.Controls.Add(units, 1, 1);
                var cancel = MakeButton("Cancel", false);
                cancel.DialogResult = DialogResult.Cancel;
                var start = MakeButton("Start timer", true);
                start.DialogResult = DialogResult.OK;
                fields.Controls.Add(cancel, 0, 2);
                fields.Controls.Add(start, 1, 2);
                dialog.Controls.Add(fields);
                dialog.ResumeLayout(true);
                dialog.AcceptButton = start;
                dialog.CancelButton = cancel;
                dialog.ActiveControl = count;
                ApplyDarkFrame(dialog.Handle);
                DialogResult result;
                CancelVoice();
                if (voice != null) voice.SuspendWake(true);
                try { result = dialog.ShowDialog(this); }
                finally
                {
                    ApplyVoiceSettings();
                    if (voice != null) voice.SuspendWake(false);
                }
                if (result == DialogResult.OK)
                    Submit("Set a timer for " + count.Value.ToString(CultureInfo.InvariantCulture) + " " + TimerUnits[units.SelectedIndex]);
            }
        }
    }
}
