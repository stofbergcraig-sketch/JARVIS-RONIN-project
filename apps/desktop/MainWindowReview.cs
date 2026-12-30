using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private TableLayoutPanel root, header, headerIdentity, body, console, chat, controls;
        private Panel compactCoreHost, miniCommandHost;
        private Button compactToggle, miniPin, miniClose;
        private ToolStripMenuItem replay, copyReply;
        private Button undoButton;
        private ColumnStyle undoColumn;
        private bool undoMedia;

        private void SetMediaUndo(bool available)
        {
            session.ForgetUndo();
            undoMedia = available;
        }

        private void ClearActionUndo() { SetMediaUndo(false); }

        private Label brand, greeting;
        private ContextMenuStrip taskMenu;
        internal bool StartInMiniPlayer { private get; set; }
        private CheckBox readReplies;
        private bool compact, synchronisingPreferences, pinMini = true;
        private bool sizingShellCaptions;
        private Rectangle fullBounds, miniBounds;
        private string lastReply;

#if RONIN_TESTS
        // Isolated Windows tests must not write to the owner's clipboard.
        internal Action<string> CopyTextForTest;
#endif

        private void CopyReply()
        {
            if (string.IsNullOrWhiteSpace(lastReply))
                return;
            try
            {
#if RONIN_TESTS
                if(CopyTextForTest!=null)CopyTextForTest(lastReply);
                else
#endif
                    Clipboard.SetText(lastReply);
                ShowState("Reply copied");
            }
            catch (ExternalException)
            {
                ShowState("Clipboard busy");
            }
        }

        private void AddMiniPlayerControls()
        {
            miniPin = MakeButton("Unpin", false);
            miniPin.Margin = new Padding(4, 12, 0, 12);
            miniPin.AccessibleDescription = "Keep the mini-player above other windows.";
            miniPin.Click += delegate
            {
                pinMini = !pinMini;
                TopMost = orbActive || pinMini;
                miniPin.Text = miniPin.AccessibleName = pinMini ? "Unpin" : "Pin";
            };
            miniClose = MakeButton("×", false);
            miniClose.Margin = new Padding(4, 12, 0, 12);
            miniClose.AccessibleName = "Exit " + RoninIdentity.Spoken;
            miniClose.Click += delegate { Close(); };
            miniPin.Visible = miniClose.Visible = false;
            header.Controls.Add(miniPin, 5, 0);
            header.Controls.Add(miniClose, 6, 0);
        }

        private void DragMiniPlayer(object sender, MouseEventArgs e)
        {
            if (orbActive || e.Button != MouseButtons.Left)
                return;
            var screen = ((Control)sender).PointToScreen(e.Location);
            var position = new IntPtr(unchecked((screen.Y << 16) | (screen.X & 0xffff)));
            ReleaseCapture();
            SendFrameMessage(Handle, 0x00A1, new IntPtr(2), position);
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SendFrameMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        private void SetCompact(bool enabled)
        {
            if (!enabled && orbActive) minimalBox.Checked = false;
            if (enabled == compact || (enabled && launchRequest != null))
                return;
            DiscardDraft(false);
            var workArea = Screen.FromControl(this).WorkingArea;
            CloseSurface();
            bool atEnd=conversation.SelectionLength==0 && conversation.IsFollowingLatest;
            conversation.FinishAnimation();
            if (finder != null) finder.Close();
            float previousDiameter = core.Diameter;
            Control[] layouts = { root, header, body, chat, footer, console, compactCoreHost,
                centre, dashboard, headerIdentity, switchStack, miniCommandHost, controls };
            SuspendLayout();
            foreach (var layout in layouts) layout.SuspendLayout();
            try
            {
                compact = enabled;
                Text = enabled ? RoninIdentity.Display + " · Mini-player" : RoninIdentity.Display;
                if (enabled)
                {
                    fullBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                    WindowState = FormWindowState.Normal;
                    MaximizeBox = false;
                    FormBorderStyle = FormBorderStyle.Sizable;
                    SizeGripStyle = SizeGripStyle.Show;
                    TopMost = orbActive || pinMini;
                    if (miniBounds.IsEmpty && workShortcut != null)
                    {
                        try { miniBounds = workShortcut.LoadWindow(false); }
                        catch (Exception error) { if (!Program.IsStorageError(error)) throw; }
                    }
                    // Folding at a monitor seam must not jump back to the
                    // previous screen or carry its physical pixel size.
                    var targetArea = workArea;
                    if (!miniBounds.IsEmpty && Screen.FromRectangle(miniBounds).WorkingArea != targetArea)
                        miniBounds = Rectangle.Empty;
                    MinimumSize = MiniPlayerGeometry.Minimum(targetArea, DeviceDpi, true);
                    Bounds = MiniPlayerGeometry.CompactBounds(miniBounds, targetArea, DeviceDpi);

                }
                else
                {
                    miniBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                    WindowState = FormWindowState.Normal;
                    SaveMiniPlacement(miniBounds);
                    TopMost = false;
                    FormBorderStyle = FormBorderStyle.Sizable;
                    MaximizeBox = true;
                    SizeGripStyle = SizeGripStyle.Auto;
                    MinimumSize = DashboardMinimumSize;
                    Bounds = MiniPlayerGeometry.DashboardBounds(fullBounds, workArea, DeviceDpi);

                }

                MountDashboard(enabled);
                compactCoreHost.BackColor = BackColor;
                FitShell();
                compactToggle.Text = enabled ? "Expand" : "Mini-player";
                compactToggle.AccessibleName = compactToggle.Text;
                UpdateActions();
                UpdateCoreActivity();
            }
            finally
            {
                ResumeLayout(true);
                // Lay each parent out while its descendants still hold their pending layout.
                foreach (var layout in layouts) layout.ResumeLayout(true);
            }
            if (shellTier != ShellTier()) QueueShellFit();
            core.TransitionFrom(previousDiameter);
            command.Focus();
            if(atEnd)conversation.FollowEnd();
            if(Visible && !orbActive)WindowEntrance.Play(this);
        }

        private int ScalePixels(int pixels)
        {
            return (int)Math.Round(pixels * DeviceDpi / 96d);
        }

        private void ApplyShellCaptionPalette()
        {
            if (orbActive || !IsHandleCreated || SystemInformation.HighContrast) return;
            // Leave the frame and its corner rounding with DWM. A window region also clips the native caption.
            const int dwmCaptionColor = 35;
            const int dwmTextColor = 36;
            int caption = ColorTranslator.ToWin32(HermesTheme.Canvas);
            int text = ColorTranslator.ToWin32(HermesTheme.Ink);
            SetWindowAttribute(Handle, dwmCaptionColor, ref caption, sizeof(int));
            SetWindowAttribute(Handle, dwmTextColor, ref text, sizeof(int));
        }

        private int CaptionHeight(Control caption)
        {
            int preferred = caption.GetPreferredSize(new Size(32767, 0)).Height;
            return Math.Max(preferred, (int)Math.Ceiling(caption.Font.GetHeight(DeviceDpi)))
                + caption.Margin.Vertical + ScalePixels(2);
        }

        private void UpdateGreetingCaption()
        {
            string full = compact ? "Mini-player     ·     F8  Talk     ·     Ctrl+M  Mute" : GreetingForHour(DateTime.Now.Hour);
            string shorter = compact ? "Mini-player" : full.Substring(0, Math.Max(0, full.IndexOf('.')+1));
            if (TextRenderer.MeasureText(full, greeting.Font).Width + ScalePixels(6) > greeting.Width && shorter.Length != 0)
                full = shorter;
            if (greeting.Text == full) return;
            greeting.Text = full;
            headerIdentity.PerformLayout();
        }

        private int HeaderBaseHeight
        {
            get
            {
                if (!compact && headline>0) return headline;
                int captions = CaptionHeight(brand) + (int)Math.Ceiling(headerIdentity.RowStyles[1].Height) + header.Padding.Vertical;
                return Math.Max(ScalePixels(compact ? (shellTier == 0 ? 48 : 53) : (shellTier == 0 ? 64 : 74)), captions);
            }
        }

        private void RefreshShellCaptionRows()
        {
            // A queued DPI fit updates all fonts together and measures captions once.
            if (fitQueued || sizingShellCaptions || closing || IsDisposed || Disposing) return;
            sizingShellCaptions = true;
            try
            {
                SetCaptionRowHeight(headerIdentity.RowStyles[1], Math.Max(ScalePixels(20), CaptionHeight(greeting)));
                if(!compact && centre!=null && unit>0)
                {
                    SetCaptionRowHeight(centre.RowStyles[0],Math.Max(U(32),CaptionHeight(brand)+2));
                    SetCaptionRowHeight(centre.RowStyles[2],Math.Max(U(27),CaptionHeight(greeting)));
                    headline=Math.Max(Math.Max(U(55),ScalePixels(41)),Math.Max(CaptionHeight(status),CaptionHeight(voiceStatus))+4);
                }
                SetCaptionRowHeight(header.RowStyles[1], 0);
                UpdateMediaPillLayout();
                if (!compact)
                {
                    SetCaptionRowHeight(root.RowStyles[3],0);
                    ArrangeStatus();
                    return;
                }
                int row = Math.Max(CaptionHeight(microphoneMute), CaptionHeight(readReplies));
                row = Math.Max(row, Math.Max(CaptionHeight(minimalBox), CaptionHeight(mute)));
                int activity = Math.Max(ScalePixels(20), CaptionHeight(miniStatus));
                SetCaptionRowHeight(footer.RowStyles[2], activity);
                SetCaptionRowHeight(root.RowStyles[3], Math.Max(ScalePixels(64), row * 2 + activity));
            }
            finally { sizingShellCaptions = false; }
        }

        private static void SetCaptionRowHeight(RowStyle row, int height)
        {
            if (row.Height != height) row.Height = height;
        }

        private Size MiniPlayerMinimumSize
        {
            get { return MiniPlayerGeometry.Minimum(Screen.FromControl(this).WorkingArea, DeviceDpi, true); }
        }

        private Size DashboardMinimumSize
        {
            get { return MiniPlayerGeometry.Minimum(Screen.FromControl(this).WorkingArea, DeviceDpi, false); }
        }

        private void SaveMiniPlacement(Rectangle? placement = null)
        {
            if (orbActive || workShortcut == null || WindowState != FormWindowState.Normal) return;
            try { workShortcut.SaveWindow(false, placement ?? Bounds); }
            catch (Exception error) { if (!Program.IsStorageError(error)) throw; }
        }

        protected override void OnResizeBegin(EventArgs e)
        {
            base.OnResizeBegin(e);
            interactiveSize=!orbActive;
            if (interactiveSize) core.SetWindowSizing(true);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            interactiveSize=false;
            if (core != null) core.SetWindowSizing(false);
            base.OnResizeEnd(e);
            if(!orbActive && !closing && ShellNeedsFit)QueueShellFit();
            if (compact && Visible && !orbActive)
            {
                var area = Screen.FromControl(this).WorkingArea;
                MinimumSize = MiniPlayerGeometry.Minimum(area, DeviceDpi, true);
                Bounds = MiniPlayerGeometry.CompactBounds(Bounds, area, DeviceDpi);
                miniBounds = Bounds;
                SaveMiniPlacement();
            }
        }

        internal static Rectangle FitWindow(Rectangle bounds, Rectangle workArea)
        {
            int width = Math.Min(bounds.Width, workArea.Width);
            int height = Math.Min(bounds.Height, workArea.Height);
            return new Rectangle(Math.Max(workArea.Left, Math.Min(bounds.Left, workArea.Right - width)),
                Math.Max(workArea.Top, Math.Min(bounds.Top, workArea.Bottom - height)), width, height);
        }

        private void SyncWorkshopActivity()
        {
            if(closing||IsDisposed)return;
            var packJob=packWork;
            core.ReportJob(missions.Busy || ResearchPending || planWork!=null,
                packJob==null || !packJob.Active?0:packJob.Total,packJob==null ? 0:packJob.Completed);
            UpdateCoreActivity();
        }

        private void UpdateCoreActivity()
        {
            CoreActivity next = CoreActivity.Idle;
            var voiceState = voiceStatus.Text;
            if (wakeAcknowledged && !MicrophoneBlocked)
                next = CoreActivity.Acknowledged;
            else if (voiceState.StartsWith("Speaking", StringComparison.Ordinal))
                next = CoreActivity.Speaking;
            else if (!MicrophoneBlocked && voiceState.StartsWith("Recording ·", StringComparison.Ordinal))
                next = CoreActivity.Recording;
            else if (!MicrophoneBlocked && IsVoiceListening(voiceState))
                next = CoreActivity.Listening;
            else if (voiceState.StartsWith("Transcribing", StringComparison.Ordinal) ||
                voiceState.StartsWith("Preparing speech", StringComparison.Ordinal) || status.Text == "Thinking" ||
                (attachmentWork != null && !attachmentWork.IsCancellationRequested))
                next = CoreActivity.Thinking;
            else if (status.Text == "Checking request" || status.Text == "Running local command")
                next = CoreActivity.Working;
            else if (launchRequest != null || status.Text == "Approval needed")
                next = CoreActivity.Review;
            else if(core.ToolActive)next=CoreActivity.Working;
            else if (!MicrophoneBlocked && (voiceState.StartsWith("Wake listening", StringComparison.Ordinal) ||
                voiceState.StartsWith("Local standby", StringComparison.Ordinal)))
                next = CoreActivity.Wake;
            else if (mute.Checked || MicrophoneBlocked)
                next = CoreActivity.Muted;
            if (compact)
            {
                bool activeVoice = next == CoreActivity.Acknowledged || next == CoreActivity.Listening ||
                    next == CoreActivity.Recording || next == CoreActivity.Speaking;
                string compactStatus = activeVoice || status.Text == "Ready" ? voiceState : status.Text;
                if (!activeVoice && (status.Text == "Ready" || status.Text == "Attachment ready") && FocusCaption != null)
                    compactStatus = FocusCaption;
                if (watch.Running && !activeVoice) compactStatus = watch.Cancelling ? watch.Status : watch.Status + "   ·   Tasks to cancel";
                if (miniStatus.Text != compactStatus) miniStatus.Text = compactStatus;
            }
            core.SetActivity(next, dream != null || WindowState == FormWindowState.Minimized ||
                (assistant != null && assistant.Preferences.ReduceMotion));
            UpdateOrbStatus(next);
        }

        private void SyncReadReplies()
        {
            synchronisingPreferences = true;
            try { readReplies.Checked = assistant != null && assistant.Preferences.ReadTypedReplies; }
            finally { synchronisingPreferences = false; }
        }

        private void SaveReadReplies()
        {
            if (synchronisingPreferences || assistant == null)
                return;
            try
            {
                var next = assistant.EditPreferences();
                next.ReadTypedReplies = readReplies.Checked;
                assistant.Apply(next);
                if (!readReplies.Checked && speakTurn)
                    CancelVoice();
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                SyncReadReplies();
                voiceStatus.Text = "Could not save the spoken reply setting.";
            }
        }
    }
}
