using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed class ScreenshotSelection : Form
    {
        private Point start;
        private Rectangle selection;
        private bool pressed;
        private Action<Rectangle> guide;
        private bool escapeRegistered;

        private readonly string display;

        private ScreenshotSelection(Rectangle bounds, string display)
        {
            this.display = display;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            ForeColor = Color.White;
            Opacity = .46;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            AccessibleName = "Select a region of " + display + " or press Escape";
            Cursor = Cursors.Cross;
        }

        private Rectangle CapturedRegion
        {
            get { return new Rectangle(PointToScreen(selection.Location), selection.Size); }
        }

        // Guide mode uses only physical coordinates. It never copies pixels or
        // creates an attachment. A single click selects the pointed control.
        internal static ScreenshotSelection Guide(Screen screen, Action<Rectangle> selected)
        {
            return new ScreenshotSelection(screen.Bounds, screen.DeviceName.Replace(@"\\.\DISPLAY","screen ")) {
                guide = selected, AccessibleName = "Screen Guide. Point or drag. Escape cancels."
            };
        }

        protected override bool ShowWithoutActivation { get { return guide != null; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                if (guide != null) p.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                return p;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (guide != null) escapeRegistered = GuideEscape.Bind(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (escapeRegistered) GuideEscape.Release(Handle);
            escapeRegistered = false;
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message message)
        {
            if (guide != null)
            {
                if (GuideEscape.Pressed(message)) { Close(); return; }
                if (message.Msg == 0x21) { message.Result = (IntPtr)3; return; } // MA_NOACTIVATE
                if (message.Msg == 0x205) { Close(); return; } // right mouse up
            }
            base.WndProc(ref message);
        }

        internal bool GuideEscapeAvailable { get { return escapeRegistered; } }

        internal static ScreenGuideTarget ChooseConversation(IWin32Window owner,Screen screen)
        {
            if(VoicePolicy.PrivateReview || screen==null)return null;
            Rectangle area;
            using(var picker=new ScreenshotSelection(screen.Bounds,screen.DeviceName.Replace(@"\\.\DISPLAY","screen ")))
            {
                if(picker.ShowDialog(owner)!=DialogResult.OK)return null;
                area=Rectangle.Intersect(screen.Bounds,picker.CapturedRegion);
            }
            if(area.Width<30 || area.Height<30 || (long)area.Width*area.Height>VisionImage.MaximumSourcePixels)return null;
            DwmFlush();
            var target=ScreenGuideTarget.FromArea(area);
            return target!=null && target.ExternalWindow && target.SameVisibleArea()?target:null;
        }

        internal static async Task<Bitmap> CaptureRegion(IWin32Window owner, Screen screen, CancellationToken token)
        {
            if (screen == null) throw new InvalidOperationException("Select an available display.");
            Rectangle area;
            using (var chooser = new ScreenshotSelection(screen.Bounds, screen.DeviceName.Replace(@"\\.\DISPLAY", "screen ")))
            {
                if (chooser.ShowDialog(owner) != DialogResult.OK) return null;
                area = Rectangle.Intersect(screen.Bounds, chooser.CapturedRegion);
            }
            if (area.Width < 12 || area.Height < 12)
                throw new InvalidOperationException("Choose a larger section of the screen.");
            if ((long)area.Width * area.Height > VisionImage.MaximumSourcePixels)
                throw new InvalidOperationException("Choose a smaller part of the screen.");
            token.ThrowIfCancellationRequested();
            DwmFlush();
            var target=ScreenGuideTarget.FromArea(area);
            if (target==null) throw new InvalidOperationException();
            using (var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(6000);
                var cancellation=timeout.Token;
                var read=Task.Run(()=>ReadCheckedArea(target,cancellation),cancellation);
                // Even a hung third-party UIA bridge must not hold the UI open.
                if (await Task.WhenAny(read,Task.Delay(-1,cancellation))!=read)
                {
                    var cleanup=read.ContinueWith(task=>{
                        if (task.Status==TaskStatus.RanToCompletion && task.Result!=null) task.Result.Dispose();
                        if (task.IsFaulted) GC.KeepAlive(task.Exception);
                    },TaskScheduler.Default);
                    GC.KeepAlive(cleanup);
                    token.ThrowIfCancellationRequested();
                    throw new InvalidOperationException();
                }
                var result=await read;
                if (result==null) throw new InvalidOperationException();
                return result;
            }
        }

        internal static Bitmap ReadCheckedArea(ScreenGuideTarget target,CancellationToken token)
        {
            var area=target.Scope;
            if (VoicePolicy.Isolated || (long)area.Width*area.Height>VisionImage.MaximumSourcePixels ||
                !target.AllowsPixels(token)) return null;
            token.ThrowIfCancellationRequested();
            var capture = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
            try
            {
                using (var graphics = Graphics.FromImage(capture))
                    graphics.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
                token.ThrowIfCancellationRequested();
                if (!target.SameVisibleArea()) { capture.Dispose(); return null; }
                return capture;
            }
            catch { capture.Dispose(); throw; }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            start = e.Location;
            selection = Rectangle.Empty;
            pressed = true;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!pressed) return;
            selection = DragBox(start, e.Location, ClientRectangle);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!pressed || e.Button != MouseButtons.Left) return;
            pressed = false;
            Capture = false;
            selection = DragBox(start, e.Location, ClientRectangle);
            if (guide != null)
            {
                if (selection.Width < 5 && selection.Height < 5)
                    selection = new Rectangle(start, new Size(1,1));
                else if (selection.Width < 12 || selection.Height < 12) { Invalidate(); return; }
                Rectangle area = CapturedRegion;
                Hide();
                Close();
                guide(area);
                return;
            }
            if (selection.Width >= 12 && selection.Height >= 12)
                DialogResult = DialogResult.OK;
            else
                Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var textBounds = new Rectangle(24, 20, Math.Max(1, ClientSize.Width - 48), 50);
            TextRenderer.DrawText(e.Graphics, guide == null ?
                "Drag around the relevant area on " + display + ". Exclude private fields. Esc cancels." :
                "Screen Guide   ·   Click a control or drag around an area. Esc cancels.",
                Font, textBounds, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (!selection.IsEmpty)
                using (var border = new Pen(HermesTheme.Amber, 3)) e.Graphics.DrawRectangle(border, selection);
        }

        internal static Rectangle DragBox(Point first, Point last, Rectangle limit)
        {
            return Rectangle.Intersect(limit, Rectangle.FromLTRB(Math.Min(first.X, last.X), Math.Min(first.Y, last.Y),
                Math.Max(first.X, last.X), Math.Max(first.Y, last.Y)));
        }

        [DllImport("dwmapi.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int DwmFlush();
    }
}
