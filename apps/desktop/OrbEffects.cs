using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class CoreGraphic
    {
        private readonly Stopwatch pickClock = new Stopwatch();
        private int pickCount, pickIndex;
        internal bool Picking { get { return pickClock.IsRunning; } }

        internal void ShowPick(int count, int index)
        {
            if (!CanAnimate()) return;
            pickCount = count;
            pickIndex = index;
            pickClock.Restart();
            // The marker still works on the stationary muted orb.
            Spin(index % 2 == 0 ? 1 : -1);
            UpdateAnimation();
            Invalidate();
        }

        private void DrawPick(Graphics g, Color accent)
        {
            // One marker per option. A short comet settles on the chosen one.
            double time = pickClock.Elapsed.TotalSeconds;
            double t = Math.Min(1, time / .85);
            double fade = Math.Max(0, Math.Min(1, (1.30 - time) / .32));
            double step = Math.PI * 2 / pickCount;
            double end = pickIndex * step - Math.PI / 2;
            double direction = pickIndex % 2 == 0 ? 1 : -1;
            using (var brush = new SolidBrush(accent))
            {
                for (int i = 0; i < pickCount; i++)
                {
                    double a = step * i - Math.PI / 2;
                    brush.Color = Color.FromArgb((int)(180 * fade), accent);
                    g.FillEllipse(brush, (float)Math.Cos(a)*97 - 2, (float)Math.Sin(a)*97 - 2, 4, 4);
                }
                for (int i = 18; i >= 0; i--)
                {
                    double offset = 1 - Math.Max(0, t - i * .006);
                    double a = end - direction * 3 * Math.PI * offset * offset;
                    float radius = 3.5f - i * .14f;
                    brush.Color = Color.FromArgb((int)((245 - 12*i) * fade), i == 0 ? Color.White : accent);
                    g.FillEllipse(brush, (float)Math.Cos(a)*97 - radius, (float)Math.Sin(a)*97 - radius, 2*radius, 2*radius);
                }
            }
        }

        private const double CelebrationDuration = 8.5;
        private readonly Stopwatch celebration = new Stopwatch();
        internal bool Celebrating { get { return celebration.IsRunning; } }

        internal void Celebrate(bool enabled)
        {
            if (enabled && CanAnimate()) celebration.Restart();
            else celebration.Reset();
            UpdateAnimation();
            Invalidate();
        }

        private static readonly Color[] FireworkColours = {
            Color.FromArgb(255,159,48), Color.FromArgb(255,93,156), Color.FromArgb(92,222,255),
            Color.FromArgb(176,132,255), Color.FromArgb(86,255,192), Color.FromArgb(255,219,108)
        };

        private void DrawCelebration(Graphics g, float diameter, Color accent)
        {
            // Everything is sampled from elapsed time. No particle timers or
            // retained frame buffers, even on a repeated celebration.
            double time = celebration.Elapsed.TotalSeconds;
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(Width / 2f, Height / 2f);
            float scale = diameter / 212f;
            g.ScaleTransform(scale, scale);
            float width = Math.Min(216, Width / (2 * scale) - 10);
            float height = Math.Min(175, Height / (2 * scale) - 10);
            bool compact = diameter < 245;
            float release = (float)Math.Min(1, Math.Max(0, CelebrationDuration - time));
            using (var brush = new SolidBrush(accent))
            using (var pen = new Pen(accent) { StartCap=LineCap.Round, EndCap=LineCap.Round })
            {
                // Rising comets fan out to either side of the marble. A pair of
                // synchronised crowns follows the smaller individual explosions.
                for (int b=0;b<17;b++)
                {
                    double launch = b<12 ? b*.43 : 5.35 + (b%2)*.24;
                    double age = time-launch;
                    if(age<0 || age>2.83) continue;
                    float x = (b%2==0 ? 1 : -1)*width*(.39f+.35f*((b*7)%11)/10f);
                    float y = -height*(.69f-.87f*((b*3)%10)/9f);
                    if(b==16){ x=0; y=-height*.57f; }
                    var colour = b%4==0 ? accent : FireworkColours[(b*5)%6];
                    if (age<.63)
                    {
                        for(int i=0;i<13;i++)
                        {
                            float z=(float)(age/.63)-i*.021f;
                            if(z<0) break;
                            float px=x*z, py=height*.64f*(1-z)+y*z-27*z*(1-z);
                            float r=2.1f-.12f*i;
                            brush.Color=Color.FromArgb(250-18*i, i==0 ? Color.White : colour);
                            g.FillEllipse(brush,px-r,py-r,r*2,r*2);
                        }
                        continue;
                    }
                    double t = age-.63;
                    double reach = (b>=12?1.4:1)*(1-Math.Exp(-2.25*t));
                    float fade = release*(float)Math.Min(1,Math.Max(0,(2.2-t)*.81));
                    float ring=(float)(reach*50);
                    if (t<.58)
                    {
                        pen.Width=1.5f;
                        pen.Color=Color.FromArgb((int)(200*(1-t/.58)),colour);
                        g.DrawEllipse(pen,x-ring,y-ring,2*ring,2*ring);
                    }
                    int rays=compact?24:42;
                    for(int i=0;i<rays;i++)
                    {
                        double a=2*Math.PI*i/rays+b*.93;
                        double velocity=(i%2==0 ? 40 : 68)+i*17%13;
                        double dx=velocity*Math.Cos(a), dy=velocity*Math.Sin(a);
                        float px=x+(float)(dx*reach), py=y+(float)(dy*reach+25*t*t);
                        double tail=Math.Max(0,t-.115);
                        double trail=(b>=12?1.4:1)*(1-Math.Exp(-2.25*tail));
                        float tx=x+(float)(dx*trail), ty=y+(float)(dy*trail+25*tail*tail);
                        int alpha=(int)(fade*(193+60*Math.Sin(i*17+t*10)));
                        pen.Color=Color.FromArgb(alpha/2,colour);
                        pen.Width=compact?1.35f:.95f;
                        g.DrawLine(pen,tx,ty,px,py);
                        brush.Color=Color.FromArgb(alpha, i%4==0 ? Color.White : colour);
                        float r=i%5==0 ? 1.45f : .87f;
                        g.FillEllipse(brush,px-r,py-r,2*r,2*r);
                    }
                }
                // Thin rotating foil strips drift down, including through the finale.
                for(int i=0;i<(compact?45:105);i++)
                {
                    double a=i*2.39996;
                    double t=(time-.42-i*.033)/(2.9+(i%8)*.24);
                    if(t<0) continue;
                    t-=Math.Floor(t);
                    float px=(float)(width*Math.Sin(a)+11*Math.Cos(8*t+a));
                    float py=(float)(height*(2.3*t-1.14));
                    int opacity=(int)(release*218*Math.Sin(Math.PI*t));
                    pen.Color=Color.FromArgb(opacity, FireworkColours[i%6]);
                    pen.Width=(float)(.5+1.8*Math.Abs(Math.Cos(a+time*5)));
                    g.DrawLine(pen,px,py,px+(float)Math.Sin(a+11*t)*4,py+(float)Math.Cos(a+15*t)*5);
                }
            }
            g.Restore(state);
        }
    }

    // The opening in the wave is a real hole: the new, live marble and
    // controls are visible through it. Only the outgoing RONIN surface is
    // painted into memory. Nothing from the desktop is captured or saved.
    internal sealed class PaletteWave : Control
    {
        private System.Threading.Timer timer;
        private int posted;
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Control surface;
        private readonly Point origin;
        private readonly Bitmap picture, light;
        private readonly BufferedGraphics frame;
        private Rectangle previousLight;
        private readonly double reach;
        private readonly Color accent, glint;
        private float radius, phase;

        internal PaletteWave(Control panel, Control orb, HermesTheme.Palette target)
        {
            surface = panel;
            Bounds = panel.Bounds;
            origin = panel.PointToClient(orb.PointToScreen(new Point(orb.Width/2,orb.Height/2)));
            double dx = Math.Max(origin.X, Width-origin.X), dy = Math.Max(origin.Y, Height-origin.Y);
            reach = Math.Sqrt(dx*dx+dy*dy)+4;
            accent = target.Accent;
            glint = target.Glint;
            picture = new Bitmap(Width,Height,PixelFormat.Format32bppRgb);
            try
            {
                panel.DrawToBitmap(picture,ClientRectangle);
                // Keep the diffused light cheaper than the sharp rim. The
                // travelling arcs and sparks are drawn at native resolution.
                light = Corona(target, Width>1700 ? 1152 : Width>840 ? 832 : 512);
                // WinForms' shared double buffer can be much smaller than a
                // desktop. Allocate once for this short transition, then give
                // it back. No change to other windows' buffers or frame rates.
                using(var display=panel.CreateGraphics())
                    frame=BufferedGraphicsManager.Current.Allocate(display,ClientRectangle);
                frame.Graphics.DrawImageUnscaled(picture,0,0);
            }
            catch
            {
                picture.Dispose();
                if(light!=null)light.Dispose();
                if(frame!=null)frame.Dispose();
                throw;
            }
            SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            SetStyle(ControlStyles.Selectable,false);
            TabStop = false;
        }

        // Build one scanline of premultiplied colour from the dark horizon to
        // the bright rim and back. Mirroring a quadrant avoids evaluating a
        // full-size PathGradientBrush at every style change.
        private static Bitmap Corona(HermesTheme.Palette p,int side)
        {
            var ramp = new int[4096];
            const PixelFormat format = PixelFormat.Format32bppPArgb;
            using (var strip = new Bitmap(ramp.Length,1,format))
            {
                using (var g = Graphics.FromImage(strip))
                using (var brush = new LinearGradientBrush(Point.Empty,new Point(ramp.Length,0),p.Edge,p.Glint))
                {
                    brush.InterpolationColors = new ColorBlend {
                        Positions = new[] {0f,.04f,.15f,.23f,.29f,.32f,.34f,.347f,.356f,.38f,.415f,.46f,.50f,1f},
                        Colors = new[] {
                            Color.FromArgb(0,p.Edge),Color.FromArgb(4,p.Edge),
                            Color.FromArgb(61,p.Edge),Color.FromArgb(78,p.Press),
                            Color.FromArgb(102,p.Accent),Color.FromArgb(131,p.Hover),
                            Color.FromArgb(158,p.Light),Color.FromArgb(184,p.Glint),
                            Color.FromArgb(135,p.Light),Color.FromArgb(82,p.Accent),
                            Color.FromArgb(51,p.Press),Color.FromArgb(19,p.Edge),
                            Color.FromArgb(0,p.Edge),Color.FromArgb(0,p.Edge)
                        }
                    };
                    g.FillRectangle(brush,0,0,ramp.Length,1);
                }
                var pixels=strip.LockBits(new Rectangle(0,0,ramp.Length,1),ImageLockMode.ReadOnly,format);
                try { Marshal.Copy(pixels.Scan0,ramp,0,ramp.Length); }
                finally { strip.UnlockBits(pixels); }
            }
            var light = new Bitmap(side,side,format);
            try
            {
                var bits=light.LockBits(new Rectangle(0,0,side,side),ImageLockMode.WriteOnly,format);
                try
                {
                    int half=side/2;
                    double centre=half-.5, scale=(ramp.Length-1)/(double)half;
                    var row=new int[side];
                    for(int y=0;y<half;y++)
                    {
                        double dy2=(centre-y)*(centre-y);
                        for(int x=0;x<half;x++)
                        {
                            double d=Math.Sqrt((centre-x)*(centre-x)+dy2);
                            row[x]=row[side-1-x]=ramp[(int)Math.Max(0,(half-d)*scale)];
                        }
                        Marshal.Copy(row,0,IntPtr.Add(bits.Scan0,y*bits.Stride),side);
                        Marshal.Copy(row,0,IntPtr.Add(bits.Scan0,(side-1-y)*bits.Stride),side);
                    }
                }
                finally { light.UnlockBits(bits); }
                return light;
            }
            catch { light.Dispose(); throw; }
        }

        internal void Begin(Control owner)
        {
            owner.Controls.Add(this);
            BringToFront();
            Reveal(0);
            clock.Start();
            // A UI timer can starve behind full-window paints. Never queue more
            // than one update. Only the window thread touches GDI or the controls.
            timer = new System.Threading.Timer(PostFrame,null,1,15);
        }

        private void PostFrame(object unused)
        {
            if (System.Threading.Interlocked.Exchange(ref posted,1)!=0) return;
            try { BeginInvoke(new Action(Step)); }
            catch (InvalidOperationException) { System.Threading.Interlocked.Exchange(ref posted,0); }
        }

        private void Step()
        {
            if (IsDisposed || Disposing) return;
            double t = clock.Elapsed.TotalMilliseconds / (Width<320 ? 470 : 720);
            if (t >= 1 || Parent == null || !Visible || !surface.Visible || surface.Parent!=Parent ||
                surface.Bounds!=Bounds || !DesktopButton.SurfaceMotionEnabled)
            {
                Dispose();
                return;
            }
            Reveal(t);
            // Make the new region visible before another callback can replace
            // it, including when the monitor takes longer than one frame.
            Update();
            System.Threading.Interlocked.Exchange(ref posted,0);
        }

        private void Reveal(double t)
        {
            phase = (float)t;
            radius = (float)Math.Max(3,reach*(1-.953*Math.Pow(1-t,1.35)));
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(origin.X-radius,origin.Y-radius,2*radius,2*radius);
                var outside = new Region(ClientRectangle);
                outside.Exclude(path);
                Region = outside;
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = frame.Graphics;
            // Only pixels touched by the previous corona need restoring.
            // Present the full backing buffer to honour partial repaints.
            g.SmoothingMode = SmoothingMode.None;
            if(!previousLight.IsEmpty)
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(picture,previousLight,previousLight,GraphicsUnit.Pixel);
            }
            g.CompositingMode = CompositingMode.SourceOver;
            float outer = radius*2, crest = outer*.653f;
            // Clip the source before stretching. Late in a sweep the light
            // disc is several times the monitor size. GDI+ can otherwise
            // scale tens of millions of invisible pixels for a corner.
            var area = Rectangle.Intersect(ClientRectangle,Rectangle.Ceiling(
                new RectangleF(origin.X-outer,origin.Y-outer,2*outer,2*outer)));
            if (area.IsEmpty || area.Width<1 || area.Height<1) { frame.Render(e.Graphics); return; }
            previousLight=area;
            float ratio = light.Width/(2*outer);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(light,area,(area.X-origin.X+outer)*ratio,(area.Y-origin.Y+outer)*ratio,
                area.Width*ratio,area.Height*ratio,GraphicsUnit.Pixel);
            // Two fine travelling arcs and a few sparks break up the rim.
            // Their positions depend on elapsed time, never on repaint count.
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = Math.Max(.6f,Math.Min(2.25f,Width/1250f));
            float fade = Math.Min(1f,phase*10)*Math.Min(1f,(1-phase)*4);
            using (var pen = new Pen(Color.FromArgb((int)(116*fade),glint),scale))
            {
                g.DrawEllipse(pen,origin.X-crest,origin.Y-crest,2*crest,2*crest);
                for (int i=0;i<2;i++)
                {
                    float r = crest*(i==0 ? 1.045f : .925f);
                    pen.Color = Color.FromArgb((int)(100*fade),i==0 ? glint : accent);
                    g.DrawArc(pen,origin.X-r,origin.Y-r,2*r,2*r,i==0 ? 235+145*phase : 80-115*phase,81);
                }
                int count = Width<320 ? 13 : Width<720 ? 35 : 82;
                for (int i=0;i<count;i++)
                {
                    double a = i*2.399963+phase*.19;
                    float r = crest*(.86f+(i*23%53)*.009f);
                    float x = (float)Math.Cos(a), y = (float)Math.Sin(a);
                    float len = Math.Min(r*.085f,scale*(2+(i*17%11)));
                    pen.Color = Color.FromArgb((int)(fade*(63+(i*13%102))),i%4==0 ? glint : accent);
                    pen.Width = scale*(i%7==0 ? 1.5f : .8f);
                    g.DrawLine(pen,origin.X+x*r,origin.Y+y*r,origin.X+x*(r+len),origin.Y+y*(r+len));
                }
            }
            frame.Render(e.Graphics);
            base.OnPaint(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                if (timer != null) timer.Dispose();
                clock.Stop();
                frame.Dispose();
                picture.Dispose();
                light.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
