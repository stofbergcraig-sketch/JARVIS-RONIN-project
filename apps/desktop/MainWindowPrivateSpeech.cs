using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // Local inference is not sufficient if its answer is then forwarded to
        // online speech. Keep the sensitivity with the reply through retries,
        // display changes and expiry, without retaining another copy of it.
        private enum ReplySource { Ordinary, File, Screen, History }
        private ReplySource restrictedSource;
        private WeakReference<string> restrictedReply;
        private bool attachmentSpeech, imageSpeech;
        private bool OnlineSpeech { get { return voice != null && voice.OnlineSpeech; } }

        private ReplySource ReplyOrigin
        {
            get
            {
                string answer;
                return lastReply != null && restrictedReply != null &&
                    restrictedReply.TryGetTarget(out answer) && ReferenceEquals(answer,lastReply)
                    ? restrictedSource : ReplySource.Ordinary;
            }
        }

        private void MarkLocalReply(string text, ReplySource kind)
        {
            DismissReplyCaption();
            lastReply = text;
            restrictedReply = new WeakReference<string>(text);
            restrictedSource = kind;
        }

        private void ReportFileText(string message, bool speak, ReplySource kind = ReplySource.File)
        {
            AppendCore(HermesTheme.AssistantName, message, ink, false);
            MarkLocalReply(message,kind);
            ShowState(OrbFileCount > 0 ? "Attachment ready" : "Ready");
            if (speak && voice != null && !QuietSpeech)
            {
                if (!OnlineSpeech && !ScreenInUse) voice.ReadAnswer(message);
                else if (OnlineSpeech) ExplainPrivateSpeech(kind);
            }
            UpdateActions();
        }

        private void ExplainPrivateSpeech(ReplySource kind)
        {
            voiceStatus.Text = kind == ReplySource.Screen
                ? "Screen text stays here. Choose a local voice to read it."
                : "Kept on this PC. Use Read aloud to review speech sharing.";
        }

        private void ReadDisplayedReply()
        {
            if (voice == null || closing || hasTurn || QuietSpeech || String.IsNullOrWhiteSpace(lastReply)) return;
            string selected = lastReply;
            var kind = ReplyOrigin;
            if (OnlineSpeech && kind != ReplySource.Ordinary)
            {
                if (kind == ReplySource.Screen || ScreenInUse)
                {
                    ExplainPrivateSpeech(ReplySource.Screen);
                    return;
                }
                if (!ConfirmSpeechText(selected) || closing || hasTurn || QuietSpeech ||
                    !ReferenceEquals(selected,lastReply) || kind != ReplyOrigin || ScreenInUse) return;
            }
            voice.ReadAnswer(kind == ReplySource.Ordinary && selected == localDisplay ? localSpeech : selected);
        }

        // Only an explicit Read aloud click reaches this prompt. A spoken
        // "repeat", a page turn, or text inside the document cannot grant it.
        private bool ConfirmSpeechText(string selected)
        {
            // Do not show a truncated/spoofed review if the source contains
            // control characters the Windows edit control cannot display.
            if (selected.Any(c => (Char.IsControl(c) && "\r\n\t\f".IndexOf(c) < 0) ||
                (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069')))
            {
                voiceStatus.Text = "Hidden control characters. Use a local voice for this reply.";
                return false;
            }
            using (var dialog = UtilityWindow(RoninIdentity.Display + " · Review speech sharing", new Size(555,335)))
            {
                var preview = new TextBox {
                    Text = selected.Replace("\r\n","\n").Replace('\r','\n').Replace("\f","\n\n").Replace("\n",Environment.NewLine),
                    ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
                    AccessibleName = "Reply text for speech", Dock = DockStyle.Fill,
                    BackColor = surface, ForeColor = ink
                };
                var hint = new Label { Text = "Check this reply before reading it aloud. HERMES speech stays on this PC.",
                    Height = 63, Padding = new Padding(0,4,0,4), Dock = DockStyle.Top, ForeColor = ink };
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0,9,0,0) };
                var cancel = PlannerStyle.Button("Keep local", () => dialog.DialogResult = DialogResult.Cancel);
                var allow = PlannerStyle.Button("Read once", () => dialog.DialogResult = DialogResult.OK);
                bar.Controls.AddRange(new Control[] { cancel, allow });
                dialog.CancelButton = cancel;
                dialog.Controls.Add(preview);
                dialog.Controls.Add(hint);
                dialog.Controls.Add(bar);
                dialog.ActiveControl = cancel;
                dialog.Shown += delegate { preview.SelectionLength = 0; cancel.Focus(); };
                dialog.ResumeLayout(true);
                return dialog.ShowDialog(this) == DialogResult.OK;
            }
        }
    }
}
