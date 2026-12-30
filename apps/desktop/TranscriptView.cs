using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class TranscriptView : RichTextBox
    {
        private const int GetScrollPosition = 0x04dd, SetScrollPosition = 0x04de;
        private readonly Func<bool> reduceMotion;
        private readonly Timer animation;
        private readonly Stopwatch elapsed = new Stopwatch();
        private int origin, destination;

        internal TranscriptView(Func<bool> reduceMotion)
        {
            this.reduceMotion = reduceMotion;
            animation = new Timer { Interval = 15 };
            animation.Tick += (_, __) => AdvanceScroll();
            appear.Tick+=AnimateLatest;
        }

        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            // Find toggles HideSelection, which recreates this handle. RichEdit
            // already restores the reader's zoom then. Set the initial scale only.
            if(!RecreatingHandle && Math.Abs(requestedScale-1)>.006f)ZoomFactor=requestedScale;
            // Windows can ignore the optional Explorer styling. Retain native scrolling and contrast.
            Paper.ApplyNativeDetail(Handle);
        }

        internal Point ScrollPosition
        {
            get
            {
                var point = Point.Empty;
                if (IsHandleCreated) SendMessage(Handle, GetScrollPosition, IntPtr.Zero, ref point);
                return point;
            }
            set
            {
                if (IsHandleCreated) SendMessage(Handle, SetScrollPosition, IntPtr.Zero, ref value);
            }
        }

        internal bool IsFollowingLatest
        {
            get
            {
                ScrollInfo info;
                return !Visible || !ReadScrollInfo(out info) || info.Page == 0 ||
                    (animation.Enabled ? destination : info.Position) >= LastPosition(info) - Font.Height;
            }
        }

        internal void StopScroll()
        {
            animation.Stop();
            elapsed.Reset();
        }

        protected override void WndProc(ref Message message)
        {
            if(PaintPage(ref message))return;
            const int wheel = 0x020a, keyDown = 0x0100, verticalScroll = 0x0115, leftDown = 0x0201;
            if (animation != null && message.Msg == wheel &&
                ScrollWheel(unchecked((short)(message.WParam.ToInt64() >> 16))))
                return;
            if (animation != null && (message.Msg == keyDown || message.Msg == verticalScroll || message.Msg == leftDown))
                StopScroll();
            base.WndProc(ref message);
        }

        private bool ScrollWheel(int delta)
        {
            ScrollInfo info;
            // Rich Edit reports virtual scroll coordinates with 16-bit precision.
            if (reduceMotion() || !SurfaceMotion.Allowed ||
                !ReadScrollInfo(out info) || info.Maximum > 65000 || info.Page == 0)
            {
                StopScroll();
                return false;
            }

            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines == 0 || delta == 0) return false;
            int lineHeight = TextRenderer.MeasureText("Ag", Font, Size.Empty, TextFormatFlags.NoPadding).Height;
            int distance = lines < 0 ? Math.Max(1, ClientSize.Height - lineHeight) : lines * lineHeight;
            origin = ScrollPosition.Y;
            int from = animation.Enabled ? destination : origin;
            int shift = (int)Math.Round((double)distance * delta / 120);
            destination = Math.Max(info.Minimum, Math.Min(LastPosition(info), from - shift));
            if (destination == origin)
                StopScroll();
            else
            {
                // Paint the first step on receipt, even when the UI timer is delayed by a resize.
                elapsed.Restart();
                animation.Start();
                AdvanceScroll();
            }
            return true;
        }

        private void AdvanceScroll()
        {
            double progress = Math.Min(1, (8 + elapsed.Elapsed.TotalMilliseconds) / 168);
            if (reduceMotion() || !Visible) progress = 1;
            double remaining = 1 - progress;
            ScrollPosition = new Point(ScrollPosition.X,
                origin + (int)Math.Round((destination - origin) * (1 - remaining * remaining * remaining)));
            if (progress >= 1) StopScroll();
        }

        protected override void OnVisibleChanged(EventArgs args)
        {
            if (!Visible && animation != null) { StopScroll(); FinishAnimation(); ReleasePage(); }
            base.OnVisibleChanged(args);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && animation != null) { animation.Dispose(); appear.Dispose(); ReleasePage(); }
            base.Dispose(disposing);
        }

        private bool ReadScrollInfo(out ScrollInfo info)
        {
            info = new ScrollInfo { Size = Marshal.SizeOf(typeof(ScrollInfo)), Mask = 7 };
            return IsHandleCreated && GetScrollInfo(Handle, 1, ref info);
        }

        private static int LastPosition(ScrollInfo info)
        {
            return Math.Max(info.Minimum, info.Maximum - Math.Max(0, (int)info.Page - 1));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ScrollInfo
        {
            internal int Size, Mask, Minimum, Maximum;
            internal uint Page;
            internal int Position, TrackingPosition;
        }

        [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr unused, ref Point point);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool GetScrollInfo(IntPtr handle, int scrollbar, ref ScrollInfo info);
    }
}
