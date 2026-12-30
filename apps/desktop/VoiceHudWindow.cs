using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    // The same small, click-through native window serves all three app layouts.
    internal sealed partial class VoiceHudWindow : Control
    {
        private VoiceHudFrame shown;
        private Color accent;
        private string title, detail;
        private bool reduced;
        private float energy;
        private readonly float[] history = new float[10];
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        internal bool Presented { get { return IsHandleCreated && IsWindowVisible(Handle); } }

        internal VoiceHudWindow()
        {
            SetTopLevel(true);
            SetStyle(ControlStyles.Selectable,false);
            TabStop = false;
            Enabled = false;
            DoubleBuffered = true;
            AccessibleRole = AccessibleRole.StatusBar;
        }

        [DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr h, uint colour, byte opacity, uint flags);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetLayeredWindowAttributes(Handle,0,255,2);
        }
        protected override CreateParams CreateParams
        {
            get {
                var cp=base.CreateParams;
                cp.Style=unchecked((int)0x88000000); // WS_POPUP | WS_DISABLED. Never become the active form.
                cp.ExStyle=0x080800A0;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; }
            base.WndProc(ref m);
        }

        internal static Rectangle Place(Rectangle work, Rectangle window, string placement, int dpi)
        {
            int w = Math.Min(work.Width, 208 * dpi / 96), h = Math.Min(work.Height, 47 * dpi / 96);
            int gap = 14 * dpi / 96, x = work.Left + (work.Width - w) / 2;
            int y = placement == "Top" ? work.Top + gap : work.Bottom - gap - h;
            if (placement == "Window")
            {
                x = window.Left + (window.Width - w) / 2;
                y = window.Top - gap - h;
                if (y < work.Top) y = window.Bottom + gap + h <= work.Bottom ? window.Bottom + gap : window.Top + gap;
            }
            return new Rectangle(Math.Max(work.Left, Math.Min(x, work.Right - w)),
                Math.Max(work.Top, Math.Min(y, work.Bottom - h)), w, h);
        }

        internal void Present(Form owner, string placement, VoiceHudFrame frame, bool preview, bool reduce)
        {
            var target = Place(Screen.FromControl(owner).WorkingArea, owner.Bounds, placement, owner.DeviceDpi);
            if (Bounds != target) Bounds = target;
            bool changed = title == null || shown.Mode != frame.Mode || shown.Generation != frame.Generation ||
                reduced != reduce || accent != HermesTheme.Amber;
            if (changed)
            {
                Array.Clear(history, 0, history.Length);
                energy = 0;
            }
            string label = frame.Mode.ToString();
            if (frame.Mode == HudMode.Muted) label = "Mic muted";
            if (frame.Standby) label = "Wake ready";
            string note = null;
            if (preview) note = "Preview";
            else if (frame.Mode == HudMode.Unavailable) note = frame.OutputFailed ? "Voice output" : "Mic input";
            else if (frame.MicMuted && frame.Mode != HudMode.Muted) note = "Mic muted";
            else if (frame.Standby) note = "Local mic active";
            else if ((frame.Mode == HudMode.Listening || frame.Mode == HudMode.Speaking) && frame.Level < 0)
                note = "No level data";
            if (title != label || detail != note)
            {
                changed = true;
                title = label;
                detail = note;
                AccessibleName = "Voice HUD · " + label + (note == null ? "" : " · " + note);
            }
            accent = HermesTheme.Amber;
            reduced = reduce;
            if (!reduce && frame.Level >= 0)
            {
                float next = energy + (frame.Level - energy) * (frame.Level > energy ? .64f : .32f);
                energy = next < .01f ? 0 : next;
                for (int i = 0; i < history.Length - 1; i++)
                {
                    changed |= history[i] != history[i + 1];
                    history[i] = history[i + 1];
                }
                changed |= history[history.Length - 1] != energy;
                history[history.Length - 1] = energy;
            }
            else if (reduce && frame.Level >= 0)
                changed |= (int)(shown.Level * 10) != (int)(frame.Level * 10);
            shown = frame;
            if (changed) Invalidate();
            if (!Presented)
            {
                // Native SWP_NOACTIVATE + SWP_SHOWWINDOW avoids a WinForms
                // activation on first show or reopening whilst a dialog has focus.
                SetWindowPos(Handle, new IntPtr(-1), target.X, target.Y, target.Width, target.Height, 0x10 | 0x40);
            }
        }

        private static GraphicsPath Pill(float x, float y, float width, float height)
        {
            var path = new GraphicsPath();
            path.AddArc(x, y, height, height, 90, 180);
            path.AddArc(x + width - height, y, height, height, -90, 180);
            path.CloseFigure();
            return path;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width <= Height || Height <= 2) return;
            using (var path = captionWords==null?Pill(0,0,Width,Height):CaptionBox(Width,Height)) Region = new Region(path);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if(captionWords!=null){PaintCaption(e.Graphics);return;}
            if (title == null || ClientSize.Height < 4 || ClientSize.Width <= ClientSize.Height) return;
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = ClientSize.Height / 47f;
            bool contrast = SystemInformation.HighContrast;
            var highlight = contrast ? SystemColors.WindowText : accent;
            var text = contrast ? SystemColors.WindowText : Color.FromArgb(249,246,239);
            var muted = contrast ? text : Color.FromArgb(200,198,194);
            var bg = contrast ? SystemColors.Window : Color.FromArgb(15,16,19);
            g.Clear(bg);
            using (var path = Pill(.85f*s,.85f*s,Width-1.7f*s,Height-1.7f*s))
            using (var edge = new Pen(contrast ? text : Color.FromArgb(100,highlight), Math.Max(1f,s)))
                g.DrawPath(edge,path);

            var state = g.Save();
            g.ScaleTransform(s, s);
            using (var tint = new SolidBrush(Color.FromArgb(25,highlight))) g.FillEllipse(tint,8,7.5f,32,32);
            using (var pen = new Pen(highlight, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.TranslateTransform(24,23.5f);
                Symbol(g,pen,shown.Mode);
            }
            g.Restore(state);
            using (var font = new Font("Segoe UI", 13.2f*s, FontStyle.Bold, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,title,font,new Point((int)(49*s),(int)((detail == null ? 23.5f : 16.5f)*s-font.Height/2f)),text,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (detail != null)
                using (var font = new Font("Segoe UI", 11f*s, FontStyle.Regular, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,detail,font,new Point((int)(49*s),(int)(31.5f*s-font.Height/2f)),muted,
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (shown.Level < 0) return;
            if (reduced)
            {
                using (var font = new Font("Segoe UI",11f*s,FontStyle.Regular,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g, ((int)(shown.Level * 10) * 10) + "%", font,
                        new Rectangle((int)(148*s),0,(int)(42*s),Height), text,
                        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                return;
            }
            using (var pen = new Pen(highlight,2.3f*s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i=0;i<history.Length;i++)
                {
                    float x=(150 + i*4.3f)*s, h=(.5f + history[i]*10)*s;
                    pen.Color=Color.FromArgb(contrast ? 255 : 92 + i*18,highlight);
                    g.DrawLine(pen,x,Height/2f-h,x,Height/2f+h);
                }
            }
        }

        private static void Symbol(Graphics g, Pen p, HudMode mode)
        {
            switch (mode)
            {
                case HudMode.Listening:
                case HudMode.Muted:
                    g.DrawArc(p,-3,-9,6,6,180,180);
                    g.DrawLine(p,-3,-6,-3,-1); g.DrawLine(p,3,-6,3,-1);
                    g.DrawArc(p,-3,-4,6,6,0,180); g.DrawArc(p,-6,-7,12,12,0,180);
                    g.DrawLine(p,0,5,0,8); g.DrawLine(p,-3,8,3,8);
                    if (mode == HudMode.Muted) g.DrawLine(p,-8,-8,8,8);
                    break;
                case HudMode.Speaking:
                    g.DrawPolygon(p, new[] { new Point(-8,-3), new Point(-5,-3), new Point(-1,-7),
                        new Point(-1,7), new Point(-5,3), new Point(-8,3) });
                    g.DrawArc(p,-4,-4,8,8,-42,84); g.DrawArc(p,-8,-8,16,16,-42,84);
                    break;
                case HudMode.Paused:
                    g.DrawLine(p,-3,-6,-3,6); g.DrawLine(p,3,-6,3,6); break;
                case HudMode.Unavailable:
                    g.DrawEllipse(p,-8,-8,16,16); g.DrawLine(p,0,-4,0,1); g.DrawLine(p,0,4,0,4.2f); break;
                case HudMode.Processing:
                    g.DrawArc(p,-8,-8,16,16,75,240); g.DrawArc(p,-4,-4,8,8,255,240); break;
                default:
                    g.DrawEllipse(p,-7,-7,14,14); g.DrawEllipse(p,-1,-1,2,2); break;
            }
        }
    }
}
