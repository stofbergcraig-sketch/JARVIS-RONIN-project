using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private HearingTest hearingTest;

        private void OpenHearingTest(bool interruptions = false)
        {
            if (closing || hearingTest != null) return;
            string unavailable = MicrophoneBlocked ? "Unmute the microphone to test your ears." :
                voice == null ? "The microphone test is unavailable." :
                !LocalSpeech.HasDictation ? "Test your ears needs the local Whisper speech pack." : null;
            if (unavailable != null)
            {
                Append(HermesTheme.AssistantName, unavailable, ink);
                voiceStatus.Text = unavailable;
                ShowState(unavailable);
                return;
            }

            if (orbActive) minimalBox.Checked = false;
            CancelVoice();
            voice.SuspendWake(true);
            try
            {
                using (var dialog = new HearingTest(voice.ListenForDiagnostic, voice.RehearseInterruption, interruptions, () => voice.PlaybackPulse))
                {
                    hearingTest = dialog;
                    dialog.ShowDialog(this);
                }
            }
            finally
            {
                hearingTest = null;
                if (!closing)
                {
                    voice.Stop();
                    ApplyVoiceSettings();
                    voice.SuspendWake(false);
                    UpdateActions();
                }
            }
        }
    }

    internal sealed class HearingTest : Form
    {
        private static readonly string[] Phrases = {
            "How much RAM am I using?", "Open Brave browser.", "Set a timer for five minutes."
        };
        private static readonly string[] Cues = { "Stop", "Hang on", "Oi" };
        private readonly Func<Action<AudioOutcome>, bool> listen;
        private readonly Func<Action<AudioOutcome>, string> rehearse;
        private readonly Label step, prompt, feedback, instructions;
        private readonly DesktopButton action, retry, dictationTab, cueTab, freeTab;
        private readonly float[] levels = new float[42];
        private readonly Timer sampler = new Timer { Interval=40 };
        private bool free;
        private readonly RichTextBox report;
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Font bodyFont;
        private int index, attempt;
        private bool recording, answered, interruptions;
        private string[] Samples { get { return interruptions ? Cues : Phrases; } }

        internal HearingTest(Func<Action<AudioOutcome>, bool> listen, Func<Action<AudioOutcome>, string> rehearse,
            bool interruptions = false, Func<float> playback = null)
        {
            SuspendLayout();
            this.listen = listen;
            this.rehearse = rehearse;
            Text = RoninIdentity.Spoken + " · Voice check";
            Name = "HearingTest";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            WindowEntrance.Prepare(this);
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            bodyFont = new Font("Segoe UI", 9.5f);
            Font = bodyFont;
            MaximizeBox = MinimizeBox = false;
            bool contrast = SystemInformation.HighContrast;
            BackColor = contrast ? SystemColors.Window : Paper.Ground;
            ForeColor = contrast ? SystemColors.WindowText : Paper.Ink;
            var surface = contrast ? SystemColors.Window : Paper.Control;
            var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 7, Dock = DockStyle.Fill, Padding = new Padding(16) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach (int height in new[] { 44, 34, 42, 54 })
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            var tabs = Row(3);
            dictationTab = CreateButton("Dictation", "DictationTab", false);
            cueTab = CreateButton("Interruptions", "InterruptionsTab", false);
            freeTab = CreateButton("Your phrase", "FreeTab", false);
            freeTab.Click += (_, __) => Choose(false, true);
            dictationTab.Click += (_, __) => Choose(false);
            cueTab.Click += (_, __) => Choose(true);
            tabs.Controls.Add(dictationTab, 0, 0);
            tabs.Controls.Add(cueTab, 1, 0);
            tabs.Controls.Add(freeTab, 2, 0);
            step = CreateLabel("Test progress");
            step.Paint += (_, e) => {
                int span = step.Width / 10, gap = Math.Max(3,step.Height/10), thickness = Math.Max(3,step.Height/12);
                if (free || span <= gap || TextRenderer.MeasureText(step.Text,step.Font).Width + 3*span >= step.Width) return;
                for (int i = 0; i < Samples.Length; i++)
                    using (var brush = new SolidBrush(i<=index ? step.ForeColor : contrast ? SystemColors.GrayText : Paper.Edge))
                        e.Graphics.FillRectangle(brush,step.Width-(Samples.Length-i)*span,(step.Height-thickness)/2,span-gap,thickness);
            };
            step.ForeColor = contrast ? SystemColors.WindowText : Paper.Ink;
            prompt = CreateLabel("Phrase to repeat");
            Paper.DialogLabel(this,prompt,15f/9.5f,FontStyle.Bold);
            prompt.Paint += DrawLevels;
            sampler.Tick += (_, __) => {
                if (!recording || IsDisposed) return;
                if (playback != null) AddLevel(playback());
            };
            feedback = CreateLabel("Microphone test status");
            instructions = CreateLabel("Instructions");
            instructions.ForeColor = contrast ? SystemColors.WindowText : Paper.Note;
            report = new RichTextBox {
                Name = "HearingTestResults", AccessibleName = "Microphone test results", Dock = DockStyle.Fill,
                ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None, BackColor = surface, ForeColor = ForeColor
            };
            var buttons = Row(3);
            var close = CreateButton("Close", "CloseCheck", false);
            close.DialogResult = DialogResult.Cancel;
            action = CreateButton("Listen", "RunCheck", true);
            retry = CreateButton("Try again", "RetryCheck", false);
            action.Click += (_, __) => {
                if (recording) return;
                if (!answered) BeginCheck();
                else if (free || index + 1 == Samples.Length) Close();
                else { index++; ShowPhrase(); }
            };
            retry.Click += (_, __) => BeginCheck();
            buttons.Controls.Add(close, 0, 0);
            buttons.Controls.Add(retry, 1, 0);
            buttons.Controls.Add(action, 2, 0);
            layout.Controls.Add(tabs, 0, 0);
            layout.Controls.Add(step, 0, 1);
            layout.Controls.Add(prompt, 0, 2);
            layout.Controls.Add(instructions, 0, 3);
            var panel = new Panel { Dock=DockStyle.Fill, BackColor=surface };
            panel.Controls.Add(report);
            layout.Controls.Add(panel, 0, 4);
            layout.Controls.Add(feedback, 0, 5);
            layout.Controls.Add(buttons, 0, 6);
            Controls.Add(layout);
            AcceptButton = action;
            CancelButton = close;
            Choose(interruptions);
            ResumeLayout(false);
            Shown += (_, __) => {
                if (Owner != null) Icon=Owner.Icon;
                ScaleCheck(layout,panel,true);
            };
            DpiChanged += (_, __) => BeginInvoke((Action)(() => {
                if (!IsDisposed) ScaleCheck(layout,panel,false);
            }));
        }

        private void ScaleCheck(TableLayoutPanel layout,Panel panel,bool initial)
        {
            var area = Screen.FromControl(Owner ?? this).WorkingArea;
            float unit = Math.Max(1f,DeviceDpi/96f);
            Func<int,int> px = n => (int)Math.Round(n*unit);
            layout.SuspendLayout();
            layout.Padding = new Padding(px(16));
            panel.Padding = new Padding(px(12),px(9),px(12),px(6));
            var rows = new[]{44,34,42,54,0,42,44};
            for (int i=0; i<rows.Length; i++)
                if (rows[i] > 0) layout.RowStyles[i].Height = px(rows[i]);
            MinimumSize = new Size(Math.Min(area.Width,px(466)),Math.Min(area.Height,px(404)));
            if (initial)
            {
                Size = new Size(Math.Min(area.Width,px(528)), Math.Min(area.Height,px(462)));
                var centre=Owner == null ? area : Owner.Bounds;
                Location=new Point(Math.Max(area.Left,Math.Min(area.Right-Width,centre.Left+(centre.Width-Width)/2)),
                    Math.Max(area.Top,Math.Min(area.Bottom-Height,centre.Top+(centre.Height-Height)/2)));
            }
            layout.ResumeLayout(true);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { sampler.Dispose(); bodyFont.Dispose(); }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MainWindow.ApplyDarkFrame(Handle);
        }

        internal void UpdateCaptureStatus(string message)
        {
            if (recording) feedback.Text = message;
        }

        // A short amplitude history from the existing input or playback meters.
        // Store levels only while the check is open. Never retain audio samples.
        internal void MeasureInput(int level)
        {
            if (recording && !interruptions) AddLevel(level/100f);
        }

        private void AddLevel(float level)
        {
            Array.Copy(levels,1,levels,0,levels.Length-1);
            levels[levels.Length-1]=Math.Min(1f, Math.Max(0f,level));
            if (DesktopButton.MotionAllowed) prompt.Invalidate();
        }

        private void DrawLevels(object sender, PaintEventArgs e)
        {
            int width = Math.Min(prompt.Width*2/5, prompt.Width - TextRenderer.MeasureText(prompt.Text,prompt.Font).Width - 16);
            if (width < levels.Length*2) return;
            float stride = (float)width/levels.Length, mid = prompt.Height*.5f;
            using (var bar = new Pen(step.ForeColor, Math.Max(1, stride*.55f)))
            {
                bar.StartCap = bar.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                for (int i=0; i<levels.Length; i++)
                {
                    float x=prompt.Width-width+(i+.5f)*stride;
                    float amp=mid*.78f*(float)Math.Sqrt(levels[i]);
                    bar.Color = SystemInformation.HighContrast ? SystemColors.WindowText :
                        Color.FromArgb(levels[i]>0 ? 110+i*145/levels.Length : 64,step.ForeColor);
                    e.Graphics.DrawLine(bar,x,mid-amp,x,mid+amp+.5f);
                }
            }
        }

        private static TableLayoutPanel Row(int columns)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = columns, Margin = Padding.Empty };
            for (int n = 0; n < columns; n++) row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
            return row;
        }

        private static Label CreateLabel(string name)
        {
            return new Label { AccessibleName = name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        }

        private static DesktopButton CreateButton(string text, string name, bool primary)
        {
            var button = new DesktopButton { Name = name, Text = text, Dock = DockStyle.Fill };
            Mark(button, primary);
            return button;
        }

        private static void Mark(DesktopButton button, bool active)
        {
            bool contrast = SystemInformation.HighContrast;
            button.GradientFill = active && !contrast;
            button.BackColor = contrast ? (active ? SystemColors.Highlight : SystemColors.Control) :
                active ? Paper.Ink : Paper.Control;
            button.ForeColor = contrast ? (active ? SystemColors.HighlightText : SystemColors.ControlText) :
                active ? Paper.Ground : Paper.Ink;
            button.Invalidate();
        }

        private void Choose(bool cues, bool own = false)
        {
            if (recording || (interruptions == cues && free == own && step.Text.Length != 0)) return;
            interruptions = cues;
            free = own;
            Mark(freeTab, own);
            Mark(dictationTab, !cues && !free);
            Mark(cueTab, cues);
            instructions.Text = free ? "Try a name or a command in your own words. No commands run during this check." : cues ? "Say the phrase once while I speak. This check never runs a command." :
                "Press Listen and repeat the phrase. Nothing you say here runs a command.";
            index = 0;
            report.Text = cues ? "Your microphone and HERMES sample stay on this PC." :
                "Compare the words I hear with the command I understand. Results disappear when you close this window.";
            ShowPhrase();
        }

        private void ShowPhrase()
        {
            Array.Clear(levels,0,levels.Length);
            prompt.Invalidate();
            step.Text = free ? "DICTATION    /    CUSTOM" : (interruptions ? "INTERRUPTIONS" : "DICTATION") + "    " + (index+1) + " / " + Samples.Length;
            prompt.Text = free ? "Say anything" : Samples[index];
            feedback.Text = "Ready";
            action.Text = interruptions ? "Play sample" : "Listen";
            retry.Enabled = answered = false;
        }

        private void BeginCheck()
        {
            if (recording || IsDisposed) return;
            int ticket = ++attempt;
            recording = true;
            action.Enabled = retry.Enabled = dictationTab.Enabled = cueTab.Enabled = freeTab.Enabled = false;
            Array.Clear(levels,0,levels.Length);
            prompt.Invalidate();
            if (interruptions && DesktopButton.MotionAllowed) sampler.Start();
            feedback.Text = interruptions ? "Preparing the sample…" : "Opening the microphone…";
            clock.Restart();
            Action<AudioOutcome> done = outcome => {
                if (!IsDisposed && ticket == attempt && recording) CaptureCompleted(outcome);
            };
            string error = interruptions ? rehearse(done) : listen(done) ? null : "The microphone is busy or muted.";
            if (error == null) return;
            sampler.Stop();
            recording = false;
            clock.Stop();
            action.Enabled = dictationTab.Enabled = cueTab.Enabled = freeTab.Enabled = true;
            retry.Enabled = answered;
            feedback.Text = error;
        }

        private void CaptureCompleted(AudioOutcome outcome)
        {
            sampler.Stop();
            clock.Stop();
            recording = false;
            string expected = Samples[index];
            string heard = outcome == null ? null : outcome.Transcript;
            bool recognised = !string.IsNullOrWhiteSpace(heard);
            string result;
            if (interruptions)
            {
                bool stopped = outcome != null && outcome.InterruptedReply;
                bool match = stopped && recognised && ReplyInterruption.CanonicalCue(heard) == ReplyInterruption.CanonicalCue(expected);
                result = match ? "Matched. Playback stopped." : stopped ? "Playback stopped on a different cue." :
                    outcome == null ? "Sample cancelled." : outcome.Status == "Voice ready." ? "Sample ended without an interruption." :
                    outcome.Status ?? "No result. Try again.";
                feedback.Text = match ? "Matched" : "No match · try again or skip";
                if(stopped && outcome.Timing!=null && outcome.Timing.CancelToEnd>=0)
                {
                    if(outcome.Timing.CueToEnd>=0)
                        result+="\r\nLast strong input to player stop ≈ "+outcome.Timing.CueToEnd+" ms.";
                    result+="\r\nAccepted cue to player stop    "+outcome.Timing.CancelToEnd+" ms.";
                }
                recognised &= stopped;
            }
            else
            {
                string repaired = recognised ? SpokenAddress.ForCommand(heard) : null;
                if (free)
                    result = !recognised ? "No clear speech. Try again." :
                        repaired == heard ? "No automatic changes." : "Corrected    " + repaired;
                else
                {
                    bool words = recognised && MatchesWords(expected, heard);
                    bool route = recognised && MatchesAction(expected, repaired);
                    result = (words ? "Words matched" : "Words differed") + "    ·    " + (route ? "Command matched" : "No command match");
                }
                feedback.Text = "Time including speech    " + clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " s";
            }
            if (report.TextLength > 3000 || (index == 0 && !answered)) report.Clear();
            if (report.TextLength>0) report.AppendText(Environment.NewLine + Environment.NewLine);
            report.SelectionColor = step.ForeColor;
            report.AppendText("Heard    " + (recognised ? heard : "No clear phrase") + Environment.NewLine);
            report.SelectionColor = ForeColor;
            report.AppendText(result);
            report.ScrollToCaret();
            prompt.Invalidate();
            answered = true;
            action.Text = free || index == Samples.Length - 1 ? "Done" : "Next phrase";
            action.Enabled = retry.Enabled = dictationTab.Enabled = cueTab.Enabled = freeTab.Enabled = true;
            action.Focus();
        }

        internal static bool MatchesWords(string expected, string heard)
        {
            return string.Equals(Words(expected), Words(heard), StringComparison.Ordinal);
        }

        private static string Words(string text)
        {
            string clean = Regex.Replace((text ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
            return Regex.Replace(clean, @"\bfive\b", "5");
        }

        internal static bool MatchesAction(string expected, string heard)
        {
            if (string.IsNullOrWhiteSpace(heard)) return false;
            var locale = CultureInfo.GetCultureInfo("en-GB");
            // Compare deterministic proposals only. There is no session, consent or execution path here.
            var requested = IntentRouter.Route(new CommandRequest(Guid.NewGuid(), CommandSource.Voice, CommandScope.LocalSystem, expected, locale));
            var recognised = IntentRouter.Route(new CommandRequest(Guid.NewGuid(), CommandSource.Voice, CommandScope.LocalSystem, heard, locale));
            return requested != null && recognised != null && requested.ToolId == recognised.ToolId &&
                requested.Arguments.Count == recognised.Arguments.Count &&
                requested.Arguments.All(pair => recognised.Arguments.ContainsKey(pair.Key) &&
                    Equals(pair.Value, recognised.Arguments[pair.Key]));
        }
    }
}
