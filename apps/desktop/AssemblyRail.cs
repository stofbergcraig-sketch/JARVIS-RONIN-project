using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // Keep the system slider's value, keys, drag capture and accessibility.
    // Only the paint surface changes. Contrast users keep the native control.
    internal sealed class AssemblyRail : TrackBar
    {
        private readonly HoverBlend hover;
        internal AssemblyRail()
        {
            Cursor=Cursors.Hand;
            hover=new HoverBlend(this,true);
            RefreshStyle();
        }
        private void RefreshStyle()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,!SystemInformation.HighContrast);
            Invalidate();
        }
        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            RefreshStyle();
        }
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);Invalidate();}
        protected override void OnValueChanged(EventArgs e){base.OnValueChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            if(SystemInformation.HighContrast){base.OnPaint(e);return;}
            float dpi=DeviceDpi/96f, start=10*dpi, span=Math.Max(1,Width-2*start);
            float x=start+span*(Value-Minimum)/Math.Max(1,Maximum-Minimum), y=Height*.5f;
            float amount=DesktopButton.SurfaceMotionEnabled?hover.Amount:0;
            float radius=dpi*(5.5f+amount*1.5f);
            var g=e.Graphics;
            g.Clear(Parent==null?BackColor:Parent.BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var rail=new Pen(Paper.Shade(62),3*dpi){StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var fill=new SolidBrush(Enabled?Paper.Title:Paper.Note))
            {
                g.DrawLine(rail,start,y,start+span,y);
                rail.Color=fill.Color;
                if(Value>Minimum)g.DrawLine(rail,start,y,x,y);
                if(Enabled && amount>0)
                {
                    float r=radius+3*dpi;
                    using(var halo=new SolidBrush(Color.FromArgb((int)(76*amount),Paper.Title)))
                        g.FillEllipse(halo,x-r,y-r,2*r,2*r);
                }
                g.FillEllipse(fill,x-radius,y-radius,2*radius,2*radius);
            }
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle,ForeColor,BackColor);
        }
    }
}
