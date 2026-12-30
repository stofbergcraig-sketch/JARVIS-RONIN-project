using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal enum ButtonFace { Normal, Pill, Start, End, Circle, History, Settings, Clock, Shortcut, GridPin }

    internal sealed partial class DesktopButton
    {
        internal ButtonFace Face { get; set; }

        // A separate paint surface. Don't tint the real core or palette previews.
        private static readonly HermesTheme.Palette Neutral = new HermesTheme.Palette(
            0x121212,0x272727,0xAAAAAA,0xDFDFDF,0xF2F2F2,0x111111,0x383838,0x1F1F1F,0xC6C6C6,0xFFFFFF,0xFFFFFF);

        private bool FitsLine(Graphics g,string text,int width)
        {
            return TextRenderer.MeasureText(g,text,Font,Size.Empty,
                TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding).Width<=width;
        }

        // Reserve the whole hit target. At compact sizes use two short,
        // centred lines so "Open Work" cannot look like another "Open…".
        private bool DrawPair(Graphics g,Rectangle box,Color ink,TextFormatFlags flags)
        {
            int row=TextRenderer.MeasureText(g,"Ag",Font,Size.Empty,
                TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding).Height;
            if(2*row>box.Height-3)return false;
            for(int i=Text.IndexOf(' '); i>0 && i<Text.Length-1; i=Text.IndexOf(' ',i+1))
            {
                string a=Text.Substring(0,i), b=Text.Substring(i+1);
                if(!FitsLine(g,a,box.Width) || !FitsLine(g,b,box.Width))continue;
                box.Y+=(box.Height-row*2)/2;
                box.Height=row;
                TextRenderer.DrawText(g,a,Font,box,ink,flags);
                box.Y+=row;
                TextRenderer.DrawText(g,b,Font,box,ink,flags);
                return true;
            }
            return false;
        }

        private int FaceDiameter(Rectangle box)
        {
            if(Face==ButtonFace.Shortcut)return Math.Max(6,box.Height*2/5);
            if(Face==ButtonFace.Start || Face==ButtonFace.End)return 12;
            // Keep long second lines clear of the curved ends of compact pins.
            if(Face==ButtonFace.GridPin)return Math.Max(6,Math.Min(box.Height,box.Width*2/5));
            return box.Height;
        }

        private void PaintFace(Graphics g)
        {
            var state=g.Save();
            try
            {
                g.Clear(Parent is CommandField ? Paper.Control : Parent==null ? Paper.Ground : Parent.BackColor);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                float size=Font.Height/17f;
                bool contrast=SystemInformation.HighContrast;
                bool link=Face==ButtonFace.Start || Face==ButtonFace.End;
                bool hot=Enabled && highlighted;
                bool pressedNow=Enabled && pressed;
                bool focus=Enabled && Focused && ShowFocusCues;
                bool small=Face==ButtonFace.Circle;
                bool key=Face==ButtonFace.Shortcut;
                int y=(int)Math.Round(Math.Min(2f,size)*(PressDepth-Lift));
                var box=new Rectangle(1,Math.Max(0,1+y),Width-3,Height-3);
                if(!contrast)Depress(ref box);
                if(small)
                {
                    int side=Math.Min(Math.Min(box.Width,box.Height),(int)(14*size*(1+.08f*Lift-.12f*PressDepth)));
                    box=new Rectangle((Width-side)/2,(Height-side)/2+y,side,side);
                }
                bool accent=GradientFill && !link && !small;
                var ink=!Enabled ? Paper.Shade(142) : accent ? Paper.Ground : (link || key) && !hot ? ForeColor : Paper.Ink;
                // Native AutoSize text over a stock icon can clip in the small
                // dashboard slots. Keep the same single vector or wrapped label
                // and use the system palette for the complete contrast face.
                if(contrast)
                {
                    bool select=Enabled && (pressedNow || hot);
                    var face=select?SystemColors.Highlight:SystemColors.Window;
                    ink=!Enabled?SystemColors.GrayText:select?SystemColors.HighlightText:SystemColors.WindowText;
                    using(var field=new SolidBrush(face))g.FillRectangle(field,ClientRectangle);
                    using(var outline=new Pen(ink,Math.Max(1,(focus?2:1)*DeviceDpi/96f)))
                    {
                        if(small)g.DrawEllipse(outline,box);
                        else if(!link || focus || hot)g.DrawRectangle(outline,box);
                    }
                    if(focus)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),ink,face);
                }
                else using(var shape=Glass.Round(box,FaceDiameter(box)))
                {
                    if(!link)
                    {
                        var fill=accent && Enabled ? Paper.Shade(pressedNow?196:hot?255:232) :
                            Paper.Shade(pressedNow?47:hot?31:key?24:small?13:18);
                        using(var brush=new SolidBrush(fill)) g.FillPath(brush,shape);
                    }
                    if(HoverEffectVisible && !link) PaintHover(g,shape,box,hoverOrigin,Neutral,accent);
                    DrawClick(g,shape,Neutral,accent,1f);
                    if(focus || !link)
                    {
                        using(var pen=new Pen(focus ? Paper.Ink : Paper.Shade(hot?87:small?79:key?54:38),
                            focus ? Math.Max(2,2*size) : Math.Max(1,size*.9f))) g.DrawPath(pen,shape);
                        if(focus && accent)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(box,-6,-6),Color.Black,Color.White);
                    }
                }
                if(small)return;
                if(Face==ButtonFace.History || Face==ButtonFace.Settings || Face==ButtonFace.Clock)
                {
                    g.TranslateTransform(box.X+box.Width*.5f,box.Y+box.Height*.5f);
                    float k=Math.Min(box.Width,box.Height)/34f;
                    g.ScaleTransform(k,k);
                    using(var pen=new Pen(contrast || hot ? ink : Neutral.Muted,contrast?1.8f:1.4f){StartCap=LineCap.Round,EndCap=LineCap.Round})
                    {
                        if(Face==ButtonFace.Settings)
                        {
                            g.DrawEllipse(pen,-3.2f,-3.2f,6.4f,6.4f);
                            for(int i=0;i<8;++i){g.DrawLine(pen,0,-5.7f,0,-7.6f);g.RotateTransform(45);}
                        }
                        else
                        {
                            if(Face==ButtonFace.History)
                            {
                                g.DrawArc(pen,-6.5f,-6.5f,13,13,180,316);
                                g.DrawLines(pen,new[]{new PointF(-9,-3),new PointF(-6.5f,0),new PointF(-3.5f,-2.6f)});
                            }
                            else g.DrawEllipse(pen,-6.5f,-6.5f,13,13);
                            g.DrawLines(pen,new[]{new Point(0,-4),new Point(0,0),new Point(3,2)});
                        }
                    }
                    return;
                }
                int pad=link?0:Math.Max(2,(int)(3*size));
                var rect=new Rectangle(link?0:pad,y,Width-2*pad,Height);
                if(!contrast && GlassIcon && (Face==ButtonFace.End || (Face==ButtonFace.Pill && Parent is GlassWelcome)))
                {
                    rect=DrawActionMark(g,Text,ink,Face==ButtonFace.End,y);
                    rect.Y=y;
                }
                var flags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|
                    TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|
                    (Face==ButtonFace.Start?TextFormatFlags.Left:Face==ButtonFace.End?TextFormatFlags.Right:TextFormatFlags.HorizontalCenter);
                if(!link && Text.IndexOf(' ')>0 && !FitsLine(g,Text,rect.Width) && DrawPair(g,rect,ink,flags))return;
                TextRenderer.DrawText(g,Text,Font,rect,ink,flags);
            }
            finally {g.Restore(state);}
        }
    }
}
