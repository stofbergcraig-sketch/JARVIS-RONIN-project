using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private ScreenshotSelection guidePicker;
        private GuideHighlight guideHighlight;
        private GuideQuestion guideQuestion;

        private void EndScreenGuide()
        {
            if (guideQuestion != null && guideQuestion.Listening && voice != null) voice.Stop();
            if (guidePicker != null && !guidePicker.IsDisposed) guidePicker.Close();
            if (guideQuestion != null && !guideQuestion.IsDisposed) guideQuestion.Close();
            if (guideHighlight != null && !guideHighlight.IsDisposed) guideHighlight.Close();
            guidePicker = null;
            guideQuestion = null;
            guideHighlight = null;
        }

        private bool ShowGuideFor(string question, Hermes.Core.CommandSource source,bool fromComposer)
        {
            string words=Hermes.Core.IntentRouter.CommandText(question).TrimEnd('?', '.', '!').ToLowerInvariant();
            bool open=words=="point and ask" || words=="what am i pointing at" || words=="open screen guide";
            var mode=ScreenGuideTarget.Mode(words);
            if (!open && mode==GuideMode.Label) return false;
            if (mode==GuideMode.Explain && assistant!=null && assistant.Engine.Images.HasImage) return false;
            if (open && !controlOptions.GuideEnabled && words!="open screen guide") return false;
            if (fromComposer) command.Clear();
            if (!controlOptions.GuideEnabled)
            {
                if (mode==GuideMode.Explain)
                {
                    // Preserve the ordinary explicit image-question picker when
                    // the separate point-and-talk feature is switched off.
                    return TryVisualHelp("inspect a screen area",source,false);
                }
                ShowState("Enable Screen Guide in Controls / Functions to point at a window.");
                return true;
            }
            if (mode==GuideMode.Active)
            {
                EndScreenGuide();
                var active=ScreenGuideTarget.Foreground();
                if (active!=null)
                {
                    InspectGuideTarget(active,active.Scope,question);
                    return true;
                }
            }
            BeginGuidePicker(open?null:question);
            return true;
        }

        private void InspectGuideTarget(ScreenGuideTarget target, Rectangle area, string question)
        {
            if (closing || !controlOptions.GuideEnabled) return;
            var overlay=NewGuideHighlight();
            if (overlay.Present(area,"Checking the selected control…",false))
                overlay.LookUp(target,area,question);
            else ShowState("Screen Guide needs Escape. Another app already uses it.");
        }

        private void StartScreenGuide() { BeginGuidePicker(null); }

        private void BeginGuidePicker(string question)
        {
            if (closing || !controlOptions.GuideEnabled) return;
            EndScreenGuide();
            var screen = Screen.FromPoint(Cursor.Position);
            var picker = ScreenshotSelection.Guide(screen,area=>{
                if (question==null) AskGuideQuestion(area);
                else InspectGuideTarget(ScreenGuideTarget.FromArea(area),area,question);
            });
            guidePicker = picker;
            picker.FormClosed += delegate { if (guidePicker == picker) guidePicker = null; };
            picker.Show();
            picker.Bounds = screen.Bounds;
            if (!picker.GuideEscapeAvailable)
            {
                EndScreenGuide();
                ShowState("Screen Guide needs Escape. Another app already uses it.");
            }
        }

        private void AskGuideQuestion(Rectangle selection)
        {
            if (closing || !controlOptions.GuideEnabled) return;
            var target = ScreenGuideTarget.FromArea(selection);
            string question;
            bool suspend = voice != null && !voice.IsTurnActive && !hasTurn && hearingTest == null &&
                openVoiceDialog == null && launchRequest == null;
            if (suspend) voice.SuspendWake(true);
            try
            {
                using (var dialog = new GuideQuestion(selection,delegate(Action<AudioOutcome> completed) {
                    if (closing || !suspend || voice == null || voice.IsTurnActive || MicrophoneBlocked ||
                        !LocalSpeech.HasDictation || !controlOptions.GuideEnabled) return false;
                    return voice.ListenForDiagnostic(completed);
                }, !suspend ? "Voice busy or unavailable. Type your question." :
                    MicrophoneBlocked ? "Microphone muted or paused. Type your question." :
                    !LocalSpeech.HasDictation ? "Local dictation unavailable. Type your question." : null))
                {
                    guideQuestion = dialog;
                    // Only this explicit text prompt takes keyboard focus.
                    if (dialog.ShowDialog() != DialogResult.OK || guideQuestion != dialog) return;
                    question = dialog.Question;
                }
            }
            finally
            {
                if (suspend && !closing && voice != null)
                {
                    if (guideQuestion != null && guideQuestion.Listening) voice.Stop();
                    voice.SuspendWake(false);
                    UpdateActions();
                }
                guideQuestion = null;
            }
            if (closing || !controlOptions.GuideEnabled) return;
            InspectGuideTarget(target,selection,question);
        }

        private GuideHighlight NewGuideHighlight()
        {
            var overlay = new GuideHighlight(controlOptions.GuideSeconds);
            guideHighlight = overlay;
            overlay.FormClosed += delegate { if (guideHighlight == overlay) guideHighlight = null; };
            return overlay;
        }

        private void TestScreenGuide(Control item = null)
        {
            if (closing) return;
            EndScreenGuide();
            var active = Form.ActiveForm;
            if (item == null && active != null) item = active.ActiveControl;
            while (item is ContainerControl && ((ContainerControl)item).ActiveControl != null)
                item = ((ContainerControl)item).ActiveControl;
            var target = item == null || item.IsDisposed || !item.Visible ?
                new Rectangle(Cursor.Position.X-46,Cursor.Position.Y-18,92,36) :
                item.RectangleToScreen(item.ClientRectangle);
            if (!NewGuideHighlight().Present(target,"Screen Guide preview   ·   Esc to clear",true))
                ShowState("Screen Guide needs Escape. Another app already uses it.");
        }
    }

    internal sealed class GuideQuestion : Form
    {
        private readonly TextBox input;
        internal string Question { get { return input.Text.Trim(); } }
        internal bool Listening { get; private set; }

        internal GuideQuestion(Rectangle selection, Func<Action<AudioOutcome>,bool> listen, string unavailable)
        {
            Text = RoninIdentity.Display + "   ·   Screen Guide";
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            TopMost = true;
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96,96);
            Font = new Font("Segoe UI",10f);
            BackColor = SystemInformation.HighContrast ? SystemColors.Window : Paper.Ground;
            ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Paper.Ink;
            ClientSize = new Size(460,172);
            // A screen selection can be on a different monitor from RONIN.
            // Let Windows deliver its real per-monitor scale before centring.
            var screen = Screen.FromRectangle(selection).WorkingArea;
            var primary=Screen.PrimaryScreen;
            Location=primary==null?screen.Location:primary.WorkingArea.Location;
            Load+=delegate { Location=screen.Location; };
            WindowEntrance.Prepare(this);
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(12) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach (int h in new[] {28,34,38,48}) grid.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            var title = new Label { Text = "Which control are you looking for?", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            input = new TextBox { AccessibleName = "Question", MaxLength = 200, Dock = DockStyle.Fill,
                BackColor = SystemInformation.HighContrast ? SystemColors.Window : Paper.Control, ForeColor = ForeColor };
            var status = new Label { Text = unavailable ?? "No clicks. Select an error for local text reading.",
                Dock = DockStyle.Fill,TextAlign = ContentAlignment.MiddleLeft };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var ask = Action("Show me");
            var talk = Action("Speak");
            var cancel = Action("Cancel");
            ask.Enabled = false;
            ask.DialogResult = DialogResult.OK;
            input.TextChanged += delegate { ask.Enabled = !Listening && Question.Length != 0; };
            cancel.DialogResult = DialogResult.Cancel;
            talk.Enabled = unavailable == null;
            talk.Click += delegate {
                talk.Enabled = input.Enabled = ask.Enabled = false;
                Listening = true;
                status.Text = "Listening for a short question…";
                if (!listen(outcome => {
                    if (IsDisposed || !Listening) return;
                    Listening = false;
                    talk.Enabled = input.Enabled = true;
                    bool heard = outcome != null && !String.IsNullOrWhiteSpace(outcome.Transcript);
                    if (heard) input.Text = outcome.Transcript.Substring(0, Math.Min(input.MaxLength,outcome.Transcript.Length));
                    ask.Enabled = Question.Length != 0;
                    status.Text = heard ? "Review your question, then choose Show me." : "I didn’t catch that. Type or try again.";
                    input.Focus();
                }))
                {
                    Listening = false;
                    talk.Enabled = input.Enabled = true;
                    ask.Enabled = Question.Length != 0;
                    status.Text = "Microphone unavailable. Type your question.";
                }
            };
            buttons.Controls.AddRange(new Control[] {ask,talk,cancel});
            grid.Controls.Add(title,0,0);
            grid.Controls.Add(input,0,1);
            grid.Controls.Add(status,0,2);
            grid.Controls.Add(buttons,0,3);
            Controls.Add(grid);
            ResumeLayout(true);
            AcceptButton = ask;
            CancelButton = cancel;
            Shown += delegate {
                MainWindow.ApplyDarkFrame(Handle);
                Location = new Point(screen.Left+Math.Max(0,(screen.Width-Width)/2),screen.Top+Math.Max(0,(screen.Height-Height)/2));
                input.Focus();
            };
        }

        private Button Action(string text)
        {
            return new DesktopButton(SystemInformation.HighContrast ? SystemColors.Control : Paper.Control, ForeColor,Paper.Edge)
                { Text = text, Width = 105, Height = 36 };
        }
    }
}
