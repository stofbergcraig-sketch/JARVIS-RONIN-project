using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // Render the glass in the window itself. No desktop capture, transparency
    // window, blur worker or extra animation timer is required.
    internal static class Glass
    {
        internal static readonly Color Smoke = Color.FromArgb(10, 12, 16);
        internal static readonly Color Silver = Color.FromArgb(182, 189, 201);

        internal static Color Mix(Color a, Color b, int amount)
        {
            return Color.FromArgb(a.R + (b.R-a.R)*amount/255, a.G + (b.G-a.G)*amount/255,
                a.B + (b.B-a.B)*amount/255);
        }

        internal static GraphicsPath Round(Rectangle box, int d)
        {
            d = Math.Min(d, Math.Min(box.Width, box.Height));
            var path = new GraphicsPath();
            path.AddArc(box.X,box.Y,d,d,180,90);
            path.AddArc(box.Right-d,box.Y,d,d,270,90);
            path.AddArc(box.Right-d,box.Bottom-d,d,d,0,90);
            path.AddArc(box.X,box.Bottom-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }

        internal static void Rim(Graphics g, GraphicsPath path, Rectangle box, Color light, int opacity, float width)
        {
            using (var brush = new LinearGradientBrush(box, Color.Transparent, Color.Transparent, 63f))
            {
                brush.InterpolationColors = new ColorBlend {
                    Positions = new[] { 0f, .19f, .6f, .9f, 1f },
                    Colors = new[] { Color.FromArgb(opacity, light), Color.FromArgb(opacity*2/3, Color.White),
                        Color.FromArgb(opacity/4, Silver), Color.FromArgb(opacity/3, light), Color.FromArgb(opacity/2, Color.White) }
                };
                using (var pen = new Pen(brush,width)) g.DrawPath(pen,path);
            }
        }

        internal static void Beam(Graphics g, float x, float y, float length, Color light, int alpha, float width)
        {
            if (length < 2) return;
            var clear = Color.FromArgb(0,light);
            using (var ink = new LinearGradientBrush(new PointF(x,y),new PointF(x+length,y),clear,clear))
            {
                ink.InterpolationColors = new ColorBlend {
                    Colors = new[] { clear, Color.FromArgb(alpha,light), clear },
                    Positions = new[] { 0f, .5f, 1f }
                };
                using (var pen = new Pen(ink,width)) g.DrawLine(pen,x,y,x+length,y);
            }
        }

        internal static void Lens(Graphics g, GraphicsPath face, Rectangle box, Color fill, Color accent,
            bool bright, bool selected, bool enabled, int dpi)
        {
            var top = bright ? Mix(fill,Color.White,65) : Mix(Smoke,selected ? accent : Color.White,selected ? 51 : enabled ? 18 : 6);
            var bottom = bright ? Mix(accent,Color.Black,15) : Mix(Smoke,selected ? accent : Silver,selected ? 24 : enabled ? 7 : 1);
            using (var lens = new LinearGradientBrush(box,top,bottom,90f))
            {
                lens.InterpolationColors = new ColorBlend {
                    Positions = new[] {0f,.13f,.65f,1f},
                    Colors = new[] {top, Mix(top,bottom,80), bottom, Mix(bottom,bright ? Color.White : accent,bright ? 28 : 6)}
                };
                g.FillPath(lens,face);
            }
            Rim(g,face,box,selected ? accent : Color.White, bright ? 155 : selected ? 131 : enabled ? 63 : 34, Math.Max(1f,dpi/150f));
        }

        internal static void Signal(object sender, PaintEventArgs e)
        {
            var status = (Label)sender;
            if (SystemInformation.HighContrast || String.IsNullOrEmpty(status.Text)) return;
            if(status.Padding.Left<=0)return;
            float r=Math.Max(2f,status.Padding.Left*.23f);
            var g=e.Graphics;
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var dot=new SolidBrush(Paper.Title))
                g.FillEllipse(dot,1,status.Height*.5f-r,2*r,2*r);
            g.Restore(state);
        }
    }

    internal sealed class ConversationGlass : TableLayoutPanel
    {
        internal ConversationGlass()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            ColumnCount = 1;
            RowCount = 5;
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Paper.Ground);
        }
    }

    // Only the empty transcript gets this illustration. Its native text and
    // selection remain available for accessibility, high contrast and Find.
    internal sealed class GlassWelcome : Control
    {
        internal void AddSuggestions(Func<string,string,DesktopButton> create)
        {
            var buttons = new[] {create("Briefing", "Mission briefing"), create("Systems", "Run a systems check"),
                create("Protocols", "List protocols")};
            foreach (var button in buttons)
            {
                button.Dock = DockStyle.None;
                button.Face = ButtonFace.Pill;
                button.ForeColor = Paper.Ink;
                button.TabStop = true;
                button.Cursor = Cursors.Hand;
                Controls.Add(button);
            }
            PerformLayout();
        }

        // Keep the welcome actions immediately above the composer, regardless of
        // the free transcript height. Leave room for both lines before showing chips.
        private bool CompactArt { get { return Width<385*DeviceDpi/96f || Height<200*DeviceDpi/96f; } }
        private int ButtonRow { get { return Height-(int)Math.Round(41*DeviceDpi/96f); } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if(Controls.Count!=3)return;
            float dpi=DeviceDpi/96f;
            int gap=(int)(8*dpi);
            int width=Math.Min((int)(111*dpi),(Width-gap*2)/3);
            int height=(int)(33*dpi);
            int total=width*3+gap*2;
            int top=ButtonRow;
            bool fit=width>=82*dpi && top>=(CompactArt?64:82)*dpi;
            for(int i=0;i<Controls.Count;i++)
            {
                var button=(DesktopButton)Controls[i];
                button.GlassIcon=width>=100*dpi;
                button.Visible=fit;
                if(fit)button.SetBounds((Width-total)/2+i*(width+gap),top,width,height);
            }
        }

        internal GlassWelcome()
        {
            SetStyle(ControlStyles.Selectable,false);
            DoubleBuffered = ResizeRedraw = true;
            Dock = DockStyle.Fill;
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "Voice wave";
            Cursor = Cursors.IBeam;
            BackColor = Paper.Ground;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float scale = DeviceDpi/96f;
            bool small = CompactArt;
            int line = (int)((small ? 25 : 34)*scale);
            bool shortcuts = Controls.Count > 0 && Controls[0].Visible;
            int y=Math.Max(0,(shortcuts?ButtonRow:Height)-2*line-(int)(8*scale));
            // The actual orbital renderer already lives above the conversation.
            // A quiet, finite trace signposts the three original starter actions.
            if(y>=56*scale)
            {
                var saved=g.Save();
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TranslateTransform(Width*.5f,y-28*scale);
                float width=Math.Min(Width*.50f,208*scale);
                using(var stroke=new Pen(Paper.Title,Math.Max(1.2f,1.45f*scale))
                    {StartCap=LineCap.Round,EndCap=LineCap.Round})
                {
                    for(int i=-20;i<=20;i++)
                    {
                        double a=i/20.0;
                        double weight=Math.Exp(-4.5*a*a);
                        float half=(float)(.6+weight*(2+10*Math.Pow(Math.Cos(i*.71),2)+4*Math.Sin(i*.24)))*scale;
                        stroke.Color=Glass.Mix(Paper.Shade(42),Paper.Title,50+(int)(156*weight));
                        float x=(float)(a*width*.5);
                        g.DrawLine(stroke,x,-half,x,half);
                    }
                }
                g.Restore(saved);
            }
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            using (var heading = HermesTheme.ScreenFont("Segoe UI Semibold",(small ? 16 : 24)*scale))
            using (var body = HermesTheme.ScreenFont("Segoe UI",(small ? 11 : 14)*scale))
            {
                TextRenderer.DrawText(g,"Ask " + RoninIdentity.Spoken,heading,new Rectangle(0,y,Width,line),HermesTheme.Ink,flags);
                TextRenderer.DrawText(g,small ? "Type or drop a file on the orb" : "Drop a file on the orb or press Ctrl+K for commands.",
                    body,new Rectangle(0,y+line,Width,line),Paper.Note,flags|TextFormatFlags.WordBreak);
            }
        }
    }
}
