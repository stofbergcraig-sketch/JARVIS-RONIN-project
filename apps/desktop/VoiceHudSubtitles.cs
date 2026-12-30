using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // The original Voice HUD's click-through, non-activating surface. Captions
    // have a separate text state and never replace an assistant speech cue.
    internal sealed partial class VoiceHudWindow
    {
        private string captionWords,captionLabel;
        private float captionScale;
        private static GraphicsPath CaptionBox(int width,int height)
        {
            int r=Math.Min(32,Math.Min(width-1,height-1));
            var path=new GraphicsPath();
            path.AddArc(0,0,r,r,180,90);path.AddArc(width-1-r,0,r,r,270,90);
            path.AddArc(width-1-r,height-1-r,r,r,0,90);path.AddArc(0,height-1-r,r,r,90,90);
            path.CloseFigure();return path;
        }
        internal void ShowCaption(Form owner,string label,string words)
        {
            if(IsDisposed)return;
            string current=String.IsNullOrEmpty(words)?"…":words;
            float scale=owner.DeviceDpi/96f;
            var area=Screen.FromControl(owner).WorkingArea;
            int w=Math.Min((int)(780*scale),area.Width-24);
            if(w<220)return;
            int h=(int)(100*scale);
            using(var body=CaptionFont(scale,current))
            {
                int height=TextRenderer.MeasureText(current,body,new Size(w-(int)(36*scale),int.MaxValue),
                    TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak).Height;
                h=Math.Min((int)(182*scale),Math.Max(h,height+(int)(46*scale)));
            }
            var target=new Rectangle(area.Left+(area.Width-w)/2,area.Bottom-h-(int)(24*scale),w,h);
            if(captionWords==current && captionLabel==label && Bounds==target && Presented)return;
            captionWords=current;captionLabel=label;captionScale=scale;
            AccessibleName=label+" · "+current;
            Bounds=target;
            Invalidate();
            if(!Presented)SetWindowPos(Handle,new IntPtr(-1),target.X,target.Y,w,h,0x10|0x40);
        }
        private static Font CaptionFont(float scale,string text)
        {
            return new Font("Segoe UI",scale*(text.Length>110?18:23),FontStyle.Regular,GraphicsUnit.Pixel);
        }
        private void PaintCaption(Graphics g)
        {
            bool mono=SystemInformation.HighContrast;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(mono?SystemColors.Window:Color.FromArgb(12,12,12));
            var trim=mono?SystemColors.WindowText:HermesTheme.Amber;
            int gap=(int)(18*captionScale);
            var box=new Rectangle(gap,gap/2,Width-gap*2,(int)(21*captionScale));
            var content=new Rectangle(gap,box.Bottom+1,Width-gap*2,Height-box.Bottom-gap/2);
            var align=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
            using(var path=CaptionBox(Width,Height))
            using(var border=new Pen(Color.FromArgb(180,trim),Math.Max(1,captionScale)))
            using(var marker=new Font("Segoe UI",13*captionScale,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var body=CaptionFont(captionScale,captionWords))
            {
                g.DrawPath(border,path);
                TextRenderer.DrawText(g,captionLabel,marker,box,trim,align|TextFormatFlags.SingleLine);
                TextRenderer.DrawText(g,captionWords,body,content,mono?SystemColors.WindowText:Color.White,align|TextFormatFlags.WordBreak);
            }
        }
    }
}
