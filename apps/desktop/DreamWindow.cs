using RoninIdentity = Hermes.Core.RoninIdentity;

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal enum DreamStyle { Celestial, DeepSpace, Minimalist }

    // Local presentation only. Does not change Windows lock, sleep or screensaver settings.
    internal sealed partial class DreamWindow : Form
    {
        private readonly GoldBands bands = new GoldBands();
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Timer frames = new Timer();
        private readonly DreamStyle style;
        private readonly bool still;
        private readonly Func<string> reminder;
        private readonly Font hour, date;
        private readonly CultureInfo british = CultureInfo.GetCultureInfo("en-GB");
        private string next, time, calendar;
        private long lastMinute = -1;
        private float beat;
        private double peakTime;
        // Sample in screen coordinates so crossing to a second display is still
        // motion. A few noisy pixels or two separate nudges should never wake us.
        internal sealed class WakeMotion
        {
            private Point previous, origin;
            private long start = -1, lastMove;
            private bool travelled;

            internal WakeMotion(Point position) { previous = position; }

            internal bool Observe(Point position, long now)
            {
                if (position == previous) return false;
                if (start < 0 || now - lastMove > 250 || now < lastMove)
                {
                    start = now;
                    origin = previous;
                    travelled = false;
                }
                lastMove = now;
                previous = position;
                double dx = position.X - origin.X, dy = position.Y - origin.Y;
                travelled |= dx*dx + dy*dy > 225;
                return travelled && now - start > 2000;
            }
        }

        private WakeMotion movement;

        private void CheckPointer()
        {
            if (movement != null && !Disposing && !IsDisposed &&
                movement.Observe(Cursor.Position, clock.ElapsedMilliseconds)) Close();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input { internal uint Size, Tick; }
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref Input input);
        private static uint LastInput()
        {
            var info = new Input { Size = (uint)Marshal.SizeOf(typeof(Input)) };
            return GetLastInputInfo(ref info) ? info.Tick : unchecked((uint)Environment.TickCount);
        }
        internal static bool Idle()
        {
            return IdleAt(unchecked((uint)Environment.TickCount), LastInput());
        }

        internal static bool IdleAt(uint now, uint last)
        {
            uint age = unchecked(now - last);
            return age >= 300000 && age < int.MaxValue;
        }

        internal DreamWindow(Rectangle area, DreamStyle style, bool still, Func<string> reminder)
        {
            this.style = style;
            this.still = still;
            this.reminder = reminder;
            bands.SetMaterial(HermesTheme.Design,0,0,0,colour: HermesTheme.Colour);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            Text = RoninIdentity.Display + " · Dream";
            DoubleBuffered = true;
            BackColor = Color.Black;
            Bounds = area;
            KeyPreview = true;
            float unit = Math.Min(area.Width, area.Height);
            hour = new Font("Segoe UI Light", Math.Max(26, unit*.073f), FontStyle.Regular, GraphicsUnit.Pixel);
            date = new Font("Segoe UI", Math.Max(13, unit*.019f), FontStyle.Regular, GraphicsUnit.Pixel);
            frames.Interval = still ? 100 : 42;
            frames.Tick += delegate {
                CheckPointer();
                if (IsDisposed || Disposing) return;
                if (still && lastMinute == DateTime.Now.Ticks / TimeSpan.TicksPerMinute) return;
                if (!still && frames.Interval < 60 && clock.Elapsed.TotalSeconds >= 15) frames.Interval = 60;
                Invalidate();
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            movement = new WakeMotion(Cursor.Position);
            clock.Start();
            frames.Start();
        }

        internal void Peak(float value)
        {
            beat = Math.Max(0,Math.Min(1,value));
            peakTime = clock.Elapsed.TotalSeconds;
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && !Disposing && !IsDisposed) BeginInvoke(new Action(() => { if (!IsDisposed) Close(); })); }
        protected override void OnKeyDown(KeyEventArgs e) { e.SuppressKeyPress = true; Close(); }
        protected override void OnMouseDown(MouseEventArgs e) { Close(); }
        protected override void OnMouseMove(MouseEventArgs e) { CheckPointer(); }
        protected override void OnPaint(PaintEventArgs e) { Render(e.Graphics, clock.Elapsed.TotalSeconds, DateTime.Now); }

        internal void Render(Graphics g, double elapsed, DateTime now)
        {
            long minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (lastMinute != minute)
            {
                time = now.ToString("HH:mm",british);
                calendar = now.ToString("dddd   d MMMM",british).ToUpperInvariant();
                next = reminder();
                lastMinute = minute;
            }
            g.Clear(Color.Black);
            if (!still && elapsed <= 0) return;
            var saved = g.Save();
            double t = still ? minute * 3.0 : elapsed;
            float pulse = still ? 0 : beat*(float)Math.Exp(-4*Math.Max(0,t-peakTime));
            float unit = Math.Min(ClientSize.Width,ClientSize.Height);
            float x = ClientSize.Width*.5f + unit*.063f*(float)Math.Sin(t*.033);
            float y = ClientSize.Height*.395f + unit*.038f*(float)Math.Sin(t*.051);
            float size = unit * (style == DreamStyle.Minimalist ? .233f : style == DreamStyle.DeepSpace ? .347f : .466f);
            size *= (still ? 1 : .4f + .6f * CoreGraphic.Ease(elapsed / 2.3)) * (1 + .034f*pulse);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(x,y);
            g.ScaleTransform(size/212,size/212);
            if (style != DreamStyle.Minimalist)
            {
                Stars(g,t,pulse);
                Streamers(g,t,pulse,style == DreamStyle.DeepSpace);
            }
            if (style == DreamStyle.Celestial) Orrery(g,t,pulse,false);
            if (style == DreamStyle.DeepSpace) Accretion(g,t,pulse,false);
            if (style == DreamStyle.Minimalist) Dial(g,still ? 0 : now.TimeOfDay.TotalSeconds,pulse);
            if (HermesTheme.Design == Hermes.Storage.OrbDesign.Jarvis ||
                HermesTheme.Design == Hermes.Storage.OrbDesign.Aurora)
                Corona(g,t,pulse,HermesTheme.Design == Hermes.Storage.OrbDesign.Jarvis);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(-97,-97,194,194);
                using (var bloom = new PathGradientBrush(path))
                {
                    bloom.CenterColor = Color.FromArgb(81,HermesTheme.Amber);
                    bloom.SurroundColors = new[] { Color.Transparent };
                    g.FillPath(bloom,path);
                }
            }
            bands.Flow = t*.27;
            var turn = Quaternion.CreateFromYawPitchRoll(.22f,(float)Math.Sin(t*.13)*.54f,.09f);
            if (HermesTheme.PinnedColour == Hermes.Storage.OrbDesign.Classic)
            {
                var inset = g.Save();
                g.TranslateTransform(0, TriangleFrame.Offset);
                g.ScaleTransform(TriangleFrame.Inset, TriangleFrame.Inset);
                bands.Paint(g,size/212*TriangleFrame.Inset,t*.162,turn,.17f+.7f*pulse);
                g.Restore(inset);
                TriangleFrame.Paint(g,t*.162,turn,pulse,false,SystemInformation.HighContrast,HermesTheme.Amber);
            }
            else bands.Paint(g,size/212,t*.162,turn,.17f+.7f*pulse);
            if (style == DreamStyle.Celestial) Orrery(g,t,pulse,true);
            if (style == DreamStyle.DeepSpace) Accretion(g,t,pulse,true);
            g.Restore(saved);
            if (style != DreamStyle.Minimalist && ClientSize.Width >= 1.2f*unit)
            {
                var sky = g.Save();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Horizon(g,ClientSize.Width,ClientSize.Height,unit,t,style == DreamStyle.DeepSpace,pulse);
                g.Restore(sky);
            }
            float line = y + unit * (style == DreamStyle.Minimalist ? .174f : .282f);
            line = Math.Min(line, ClientSize.Height-hour.Height-date.Height*2.65f-14);
            float width = ClientSize.Width*.82f;
            ClockEdges(g,x,line+hour.Height*.53f,unit);
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
            using (var ivory = new SolidBrush(HermesTheme.Ink))
            using (var amber = new SolidBrush(HermesTheme.Apricot))
            {
                g.DrawString(time,hour,ivory,new RectangleF(x-width/2,line,width,hour.Height+5),fmt);
                line += hour.Height+4;
                g.DrawString(calendar,date,amber,new RectangleF(x-width/2,line,width,date.Height+4),fmt);
                if (next != null) g.DrawString("Next    " + next,date,ivory,new RectangleF(x-width/2,line+date.Height*1.65f,width,date.Height+4),fmt);
            }
            double fade = still ? 1 : CoreGraphic.Ease(t / 1.4);
            double light = (1 - .43*CoreGraphic.Ease((elapsed-15)/35)) * fade;
            if (light < 1)
                using (var dim = new SolidBrush(Color.FromArgb((int)(255*(1-light)),Color.Black)))
                    g.FillRectangle(dim,ClientRectangle);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { frames.Dispose(); bands.Dispose(); hour.Dispose(); date.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
