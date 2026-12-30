using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal static class GuideEscape
    {
        private const int Id = 0x4a90;
        internal static bool Bind(IntPtr handle) { return MainWindow.RegisterHotKey(handle,Id,0x4000,(uint)Keys.Escape); }
        internal static void Release(IntPtr handle) { MainWindow.UnregisterHotKey(handle,Id); }
        internal static bool Pressed(Message m) { return m.Msg == 0x312 && m.WParam.ToInt64() == Id; }
    }

    // This is only a visual cue. The Windows hit test passes straight through
    // the ring, its label and the transparent space in between.
    internal sealed class GuideHighlight : Form
    {
        private readonly System.Windows.Forms.Timer deadline = new System.Windows.Forms.Timer();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private static int reading;
        private Rectangle ring, caption;
        internal Rectangle RingBounds { get { return RectangleToScreen(ring); } }
        private string hint;
        private Rectangle priorArea;
        private bool escape;
        private readonly int duration;
        private float scale;
        private uint nativeDpi;

        internal GuideHighlight(int seconds)
        {
            duration = Math.Max(1,Math.Min(120,seconds)) * 1000;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = TransparencyKey = Color.FromArgb(1,2,3);
            deadline.Tick += (s,e) => Close();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT
                p.ExStyle |= 0x080800A0;
                return p;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (GuideEscape.Pressed(m)) { Close(); return; }
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            escape = GuideEscape.Bind(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (escape) GuideEscape.Release(Handle);
            escape = false;
            base.OnHandleDestroyed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !lifetime.IsCancellationRequested)
            {
                lifetime.Cancel();
                deadline.Dispose();
                lifetime.Dispose();
            }
            base.Dispose(disposing);
        }

        private void SetTimeout(int milliseconds)
        {
            deadline.Stop();
            deadline.Interval = milliseconds;
            deadline.Start();
        }

        internal bool Present(Rectangle area, string text, bool outline)
        {
            DrawAt(area,text,outline);
            Show();
            if (!escape) { Close(); return false; }
            SetTimeout(duration);
            return true;
        }

        internal async void LookUp(ScreenGuideTarget target, Rectangle area, string question)
        {
            if (target == null || Interlocked.CompareExchange(ref reading,1,0) != 0)
            {
                DrawAt(area, target == null ? "Select one visible control in a single window." : "Still checking a control. Try again shortly.", false);
                return;
            }
            nativeDpi=target.WindowDpi;
            var token = lifetime.Token;
            SetTimeout(ScreenGuideTarget.Mode(question)==GuideMode.Error ? 6500 : 4200);
            try
            {
                // Keep UI Automation off the UI thread, including rechecks.
                // The cap also bounds outstanding work if a provider hangs.
                await Task.Run(async () => {
                    try
                    {
                        if (!target.Find(question,token))
                        {
                            if (ScreenGuideTarget.Mode(question)==GuideMode.Error && !target.Ambiguous)
                            {
                                var message=await ScreenText.ReadError(target,token).ConfigureAwait(false);
                                if (message!=null)
                                {
                                    Post(token,()=>{ DrawAt(area,message,false); SetTimeout(duration); });
                                    return;
                                }
                            }
                            Post(token,() => Uncertain(area));
                            return;
                        }
                        bool first = true;
                        while (!token.IsCancellationRequested)
                        {
                            Rectangle bounds;
                            string line;
                            if (!target.Verify(out bounds,out line))
                            {
                                if (first) Post(token,() => Uncertain(area));
                                else Post(token,Close);
                                return;
                            }
                            uint dpi=target.WindowDpi;
                            bool initial = first;
                            Post(token,() => {
                                nativeDpi=dpi;
                                if (initial) SetTimeout(duration);
                                DrawAt(bounds,line,true);
                            });
                            first = false;
                            if (token.WaitHandle.WaitOne(130)) return;
                        }
                    }
                    finally { Interlocked.Exchange(ref reading,0); }
                });
            }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is OperationCanceledException ||
                    error is System.Windows.Automation.ElementNotAvailableException || error is ArgumentException ||
                    error is ExternalException || error is UnauthorizedAccessException || error is System.TimeoutException ||
                    error is System.IO.IOException || error is System.NotSupportedException)) throw;
                if (!token.IsCancellationRequested)
                {
                    if (ring.IsEmpty) Uncertain(area);
                    else Close();
                }
            }
        }

        private void Post(CancellationToken token, Action action)
        {
            if (token.IsCancellationRequested) return;
            try { BeginInvoke(new Action(() => { if (!token.IsCancellationRequested) action(); })); }
            catch (InvalidOperationException) { }
        }

        private void Uncertain(Rectangle area)
        {
            DrawAt(area,"I can’t confirm a single control. Select it more closely.",false);
            SetTimeout(duration);
        }

        private void DrawAt(Rectangle area, string text, bool outline)
        {
            if (area == priorArea && text == hint && outline == !ring.IsEmpty) return;
            priorArea = area;
            var screen = Screen.FromRectangle(area);
            var visible = screen.Bounds;
            scale = Math.Max(1,(nativeDpi!=0 ? nativeDpi : GetDpiForTarget(area)) / 96f);
            int pad = (int)Math.Round(7 * scale);
            var box = outline ? Rectangle.Inflate(area,pad,pad) : Rectangle.Empty;
            Rectangle label;
            using (var font = new Font("Segoe UI",13*scale,FontStyle.Regular,GraphicsUnit.Pixel))
                label = CaptionBounds(area,visible,scale,TextRenderer.MeasureText(text,font).Width);
            var host = outline ? Rectangle.Inflate(Rectangle.Union(box,label),pad,pad) : label;
            if (outline) box.Offset(-host.X,-host.Y);
            label.Offset(-host.X,-host.Y);
            ring = box;
            caption = label;
            hint = text;
            AccessibleName = text;
            Bounds = host;
            Invalidate();
        }

        internal static Rectangle CaptionBounds(Rectangle area, Rectangle visible, float scale, int measuredWidth)
        {
            int pad = (int)Math.Round(7 * scale);
            int width = Math.Min(visible.Width - pad*2, measuredWidth + 4*pad);
            int height = (int)(34*scale);
            int x = Math.Min(visible.Right-width-pad,Math.Max(visible.Left+pad,area.Left+(area.Width-width)/2));
            int y = area.Bottom+pad*2;
            if (y + height + pad > visible.Bottom) y = Math.Max(visible.Top+pad,area.Top-pad*2-height);
            return new Rectangle(x,y,width,height);
        }

        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr handle);
        private static uint GetDpiForTarget(Rectangle area)
        {
            return GetDpiForWindow(WindowFromPoint(new Point(area.Left + area.Width/2, area.Top + area.Height/2)));
        }

        private static GraphicsPath Round(Rectangle r, int diameter)
        {
            int d = Math.Min(diameter,Math.Min(r.Width,r.Height));
            var path = new GraphicsPath();
            path.AddArc(r.Left,r.Top,d,d,180,90);
            path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (caption.IsEmpty) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var dark = Color.FromArgb(30,29,28);
            var brass = Color.FromArgb(228,192,129);
            if (!ring.IsEmpty)
            using (var path = Round(ring,(int)(19*scale)))
            using (var edge = new Pen(dark,5*scale))
            using (var light = new Pen(brass,2.5f*scale))
            {
                g.DrawPath(edge,path);
                g.DrawPath(light,path);
            }
            using (var path = Round(caption,(int)(17*scale)))
            using (var fill = new SolidBrush(dark))
            using (var font = new Font("Segoe UI",13*scale,FontStyle.Regular,GraphicsUnit.Pixel))
            {
                g.FillPath(fill,path);
                TextRenderer.DrawText(g,hint,font,Rectangle.Inflate(caption,-(int)(8*scale),0),
                    Color.FromArgb(253,249,241),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|
                    TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            }
        }
    }
}
