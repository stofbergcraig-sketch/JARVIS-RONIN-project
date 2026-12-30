using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    // One lightweight native label. Keep the accessible name, system high
    // contrast, caption hit testing and the established miniature drag target.
    internal sealed class HermesWordmark : Label
    {
        internal bool Centred {get; set;}

        protected override void OnPaint(PaintEventArgs e)
        {
            if ((SystemInformation.HighContrast && !Centred) || Width < 46 || Height < 12)
            {
                base.OnPaint(e);
                return;
            }
            var g=e.Graphics;
            if(Centred)
            {
                string name=String.Join(".",RoninIdentity.Display.ToCharArray());
                Paper.Heading(g,name,Font,ClientRectangle,Paper.Title,Font.Height*.33f,true);
                return;
            }
            var saved=g.Save();
            try
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                var palette=HermesTheme.Current;
                float h=Math.Min(Height-2,Math.Min(Width/4.5f,Font.SizeInPoints*DeviceDpi/72f*1.48f));
                float w=h*RoninEmblem.Wings.Width/RoninEmblem.Wings.Height;
                g.DrawImage(RoninEmblem.Wings,0,(Height-h)/2,w,h);
                float x=w+Math.Max(4,h*.14f);
                using (var word=new GraphicsPath())
                {
                    float cursor=0;
                    foreach(char letter in RoninIdentity.Display)
                    {
                        if (cursor>0)
                        {
                            word.AddRectangle(new RectangleF(cursor,-2.95f,2.95f,2.95f));
                            cursor+=6.45f;
                        }
                        using (var glyph=new GraphicsPath())
                        using (var transform=new Matrix())
                        {
                            glyph.AddString(letter.ToString(),Font.FontFamily,(int)FontStyle.Bold,24,PointF.Empty,StringFormat.GenericTypographic);
                            var frame=glyph.GetBounds();
                            transform.Translate(cursor-frame.Left,-frame.Bottom);
                            glyph.Transform(transform);
                            word.AddPath(glyph,false);
                            cursor+=frame.Width+3.5f;
                        }
                    }
                    var bounds=word.GetBounds();
                    float factor=Math.Min((Width-x-1)/bounds.Width, h*(h<32?.49f:.425f)/bounds.Height);
                    if (factor<=0) return;
                    g.TranslateTransform(x,Height/2f+bounds.Height*factor*.51f);
                    g.ScaleTransform(factor,factor);
                    bool brass=HermesTheme.Colour==Hermes.Storage.OrbDesign.Gold;
                    var light=brass?Color.FromArgb(255,224,160):palette.Glint;
                    var mid=brass?Color.FromArgb(234,184,97):palette.Light;
                    var shadow=brass?Color.FromArgb(176,119,44):palette.Accent;
                    using (var ink=new LinearGradientBrush(new PointF(0,bounds.Top-1),new PointF(0,1),light,shadow))
                    {
                        ink.InterpolationColors=new ColorBlend {
                            Positions=new[]{0f,.37f,.6f,1f},
                            Colors=new[]{mid,light,mid,h<25 ? mid : shadow} };
                        g.FillPath(ink,word);
                    }
                }
            }
            finally { g.Restore(saved); }
        }
    }
}
