using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private TableLayoutPanel chatTitle;
        private readonly Dictionary<int, Font> shellFonts = new Dictionary<int, Font>();
        private int shellTier = -1;
        private bool fitQueued, fittingShell, interactiveSize;

        private int ShellTier()
        {
            int width = ClientSize.Width * 96 / DeviceDpi;
            int height = ClientSize.Height * 96 / DeviceDpi;
            if (compact) return width < 570 || height < 455 ? 0 : 1;
            return width < 960 || height < 660 ? 0 : 1;
        }

        // The system DPI used to construct a Font can differ from the monitor
        // containing this HWND. Always start from the design size, never from
        // the previous monitor's scaled Font or the last window bounds.
        private Font ShellFont(int pixels, FontStyle style = FontStyle.Regular)
        {
            int height = ScalePixels(pixels);
            int key = height * 16 + (int)style;
            Font font;
            if (!shellFonts.TryGetValue(key, out font))
            {
                font = HermesTheme.ScreenFont("Segoe UI",height,style);
                shellFonts.Add(key, font);
            }
            return font;
        }

        private void ReleaseShellFonts()
        {
            foreach (var font in shellFonts.Values) font.Dispose();
            shellFonts.Clear();
        }

        private Padding Insets(int left, int top, int right, int bottom)
        {
            return new Padding(ScalePixels(left), ScalePixels(top), ScalePixels(right), ScalePixels(bottom));
        }

        private bool ShellNeedsFit
        {
            get
            {
                if(shellTier!=ShellTier())return true;
                if(compact)return false;
                // Native docking follows every drag message. Re-measuring every
                // glyph for every pixel stalls the resize loop. Refit at density
                // boundaries and always settle at exact scale on release.
                int change=Math.Abs(unit-DashboardScale());
                return change>=(interactiveSize?6:1) || narrowPins!=UseNarrowPins ||
                    shortGutters!=UseShortGutters || wideDashboard!=UseWideDashboard;
            }
        }

        private bool restoreDpiType;
        private void QueueShellFit(bool dpiChanged = false)
        {
            restoreDpiType |= dpiChanged;
            if (fitQueued || closing || !IsHandleCreated || IsDisposed || Disposing) return;
            fitQueued = true;
            BeginInvoke(new Action(delegate {
                fitQueued = false;
                if (closing || IsDisposed || Disposing) return;
                bool resetType = restoreDpiType;
                restoreDpiType = false;
                if (!orbActive && WindowState != FormWindowState.Minimized)
                {
                    MinimumSize = compact ? MiniPlayerMinimumSize : DashboardMinimumSize;
                    if (resetType || ShellNeedsFit) FitShell();
                    else RefreshShellCaptionRows();
                }
                if (resetType && conversation.IsHandleCreated) RestoreTranscriptTypography();
            }));
        }

        private int DashboardScale()
        {
            float scale=DeviceDpi/96f;
            float ratio=Math.Min(ClientSize.Width/1300f,ClientSize.Height/835f);
            return (int)Math.Round(100*Math.Max(.79f*scale,Math.Min(1.38f*scale,ratio)));
        }

        private void FitMiniType(bool small)
        {
            root.Padding=Insets(11,3,11,6);
            brand.Font=ShellFont(small?16:18,FontStyle.Bold);
            header.Padding=Insets(0,0,0,3);
            greeting.Font=ShellFont(small?11:12);
            status.Font=ShellFont(small?12:13,FontStyle.Bold);
            header.ColumnStyles[3].Width=0;
            header.ColumnStyles[4].Width=ScalePixels(70);
            header.ColumnStyles[5].Width=ScalePixels(66);
            header.ColumnStyles[6].Width=ScalePixels(35);
            foreach(Button button in new[]{compactToggle,miniPin,miniClose})
            {
                button.Dock=DockStyle.None;
                button.Anchor=AnchorStyles.Left|AnchorStyles.Right;
                button.Height=ScalePixels(small?30:32);
                button.Font=ShellFont(small?12:13);
                button.Margin=Insets(button==miniPin || button==miniClose?4:0,3,0,3);
            }
            body.ColumnStyles[0].Width=37;
            body.ColumnStyles[1].Width=ScalePixels(5);
            body.ColumnStyles[2].Width=63;
            compactCoreHost.Margin=Padding.Empty;
            chat.Padding=Insets(7,5,5,6);
            chatTitle.Font=ShellFont(12);
            minimalBox.Font=microphoneMute.Font=readReplies.Font=mute.Font=ShellFont(12);
            chatTitle.GetControlFromPosition(0,0).Font=ShellFont(small?14:16,FontStyle.Bold);
            chat.RowStyles[0].Height=undoColumn.Width==0?0:ScalePixels(40);
            // Keep the two tools centred under the 37% orb column. The
            // corresponding switches follow the transcript as the Mini grows.
            footer.ColumnStyles[0].Width=0;
            for(int i=1;i<5;i++)
            {
                footer.ColumnStyles[i].SizeType=SizeType.Percent;
                footer.ColumnStyles[i].Width=i<3?18.5f:31.5f;
            }
            int tool=ScalePixels(36);
            settingsButton.Dock=timerButton.Dock=DockStyle.None;
            settingsButton.Anchor=AnchorStyles.Left;
            timerButton.Anchor=AnchorStyles.Right;
            settingsButton.Size=timerButton.Size=new Size(tool,tool);
            settingsButton.Margin=Insets(3,0,0,0);
            timerButton.Margin=Insets(0,0,3,0);
            mode.Font=voiceStatus.Font=miniStatus.Font=ShellFont(small?11:12);
            footer.Padding=Padding.Empty;
        }

        private void FitShell()
        {
            if (fittingShell || closing || orbActive || IsDisposed) return;
            fittingShell = sizingShellCaptions = true;
            shellTier = ShellTier();
            bool small = shellTier == 0;
            // One top-down pass. Do not lay out the former dashboard or set
            // compact fonts first when only the centre column has changed size.
            Control[] parts = compact
                ? new Control[]{root, header, headerIdentity, body, console, chat, chatTitle, miniCommandHost, controls, footer}
                : new Control[]{root, header, dashboard, leftRail, rightRail, centre, console, dockLinks,
                    lowerPins, switchStack, orbStack, chat, chatTitle, commands, miniCommandHost, controls};
            foreach (var part in parts) part.SuspendLayout();
            foreach (var row in dockRows) row.SuspendLayout();
            try
            {
                root.Font = ShellFont(small ? 13 : 14);
                status.Padding=compact?Padding.Empty:Insets(4,0,8,0);
                status.Margin=Insets(0,5,5,5);
                mediaTitle.Font=ShellFont(11, FontStyle.Bold);
                mediaTime.Font=ShellFont(10);
                if (glassWelcome!=null)
                    foreach(Control suggestion in glassWelcome.Controls)suggestion.Font=ShellFont(13);
                if(compact)FitMiniType(small);
                else footer.Padding=Insets(3,4,0,0);
                FitDashboard();
                UpdateGreetingCaption();
                ArrangeComposer();
                LayoutVolumeRail();
            }
            finally
            {
                foreach (var part in parts) part.ResumeLayout(true);
                foreach (var row in dockRows) row.ResumeLayout(true);
                sizingShellCaptions = false;
                fittingShell = false;
            }
            RefreshShellCaptionRows();
            ((ThinkingComposer)command).RevealDraftAfterFit();
        }
    }
}
