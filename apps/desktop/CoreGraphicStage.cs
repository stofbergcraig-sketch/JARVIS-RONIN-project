using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Hermes.Desktop
{
    internal sealed partial class CoreGraphic
    {
        internal bool GlassStage { get; set; }
        private Bitmap stageLight;
        private Color stageTint;

        private void ReleaseStage()
        {
            if (stageLight != null) stageLight.Dispose();
            stageLight = null;
        }

        private void PaintStage(Graphics g, float diameter, Color tint, float transition)
        {
            if (diameter < 60) return;
            if (stageLight == null || tint != stageTint)
            {
                ReleaseStage();
                stageTint = tint;
                // One bounded texture per visible dashboard, shared across size
                // changes. The marble and attached files keep their own motion.
                stageLight = new Bitmap(720,600,PixelFormat.Format32bppPArgb);
                using (var plane = Graphics.FromImage(stageLight))
                {
                    plane.Clear(Color.Black);
                    plane.SmoothingMode = SmoothingMode.AntiAlias;
                    plane.TranslateTransform(360,300);
                    var glow = Glass.Mix(tint,Color.White,88);
                    Mist(plane,new RectangleF(-350,-290,700,580),tint,38);
                    Mist(plane,new RectangleF(-304,-266,460,398),glow,19);
                    Mist(plane,new RectangleF(-222,-143,500,421),tint,25);
                    // Sparse navigation arcs live in the existing cached glass texture.
                    // Keep the marble clear, with longer strokes only at the four bearings.
                    using (var trace = new Pen(Color.FromArgb(84,glow),1.2f))
                    using (var pin = new SolidBrush(glow))
                    {
                        for(int quadrant=0;quadrant<4;quadrant++)
                        {
                            var before = plane.Save();
                            plane.RotateTransform(90*quadrant);
                            trace.Color = Color.FromArgb(62,tint);
                            plane.DrawArc(trace,-265,-265,530,530,-37,74);
                            plane.DrawArc(trace,-281,-281,562,562,-33,18);
                            trace.Color = Color.FromArgb(174,glow);
                            plane.DrawArc(trace,-269,-269,538,538,-11,6);
                            plane.DrawArc(trace,-269,-269,538,538,5,6);
                            plane.DrawLines(trace,new[]{new PointF(278,-5),new PointF(272,0),new PointF(278,5)});
                            for(int n=-18;n<=18;n++)
                            {
                                var tick=plane.Save();
                                plane.RotateTransform(n*2);
                                trace.Color=Color.FromArgb(n%5==0?140:65,glow);
                                plane.DrawLine(trace,255,0,n%5==0?264:259,0);
                                if (n==-14 || n==16) plane.FillEllipse(pin,263,-2,4,4);
                                plane.Restore(tick);
                            }
                            plane.Restore(before);
                        }
                        // Two fan-shaped bars lead the eye towards the centre.
                        for (int side=-1;side<=1;side+=2)
                        {
                            var before = plane.Save();
                            plane.ScaleTransform(side,1);
                            for(int n=-8;n<=8;n++)
                            {
                                trace.Color=Color.FromArgb(116-11*Math.Abs(n),glow);
                                plane.DrawLine(trace,290+Math.Abs(n),n*5,304+Math.Abs(n)-n*n*.18f,n*5);
                            }
                            Glass.Beam(plane,283,0,72,glow,198,1.5f);
                            Mist(plane,new RectangleF(257,-14,92,28),tint,76);
                            plane.Restore(before);
                        }
                    }
                    var random = new Random(4081);
                    using (var dust = new SolidBrush(Color.White))
                    {
                        for (int i=0;i<360;i++)
                        {
                            double angle = random.NextDouble()*Math.PI*2;
                            double radius = .45+.54*random.NextDouble();
                            float x = (float)(radius*335*Math.Cos(angle));
                            float y = (float)(radius*280*Math.Sin(angle));
                            float s = i%23==0 ? 2.8f : .7f+(float)random.NextDouble()*1.3f;
                            dust.Color = Color.FromArgb((int)(350*(1-radius)), i%4==0 ? Color.White : glow);
                            plane.FillEllipse(dust,x,y,s,s);
                            if (i%23==0) Mist(plane,new RectangleF(x-8,y-8,18,18),glow,48);
                        }
                    }
                    // Fine interrupted etching and a reflected point of light
                    // sit behind the live rings, clear of the attachment slots.
                    using (var pen = new Pen(Color.FromArgb(46,glow),1f))
                    {
                        foreach (var angle in new[] { -72, 108 })
                        {
                            plane.DrawArc(pen,-228,-228,456,456,angle,96);
                            plane.DrawArc(pen,-234,-234,468,468,angle+24,31);
                        }
                        var save = plane.Save();
                        pen.Color = Color.FromArgb(86,glow);
                        for (int i=0;i<120;i++)
                        {
                            if (i%30<12) plane.DrawLine(pen,238,0,i%5==0?245:241,0);
                            plane.RotateTransform(3);
                        }
                        plane.Restore(save);
                    }
                    // A sliver of light on a recessed elliptical plinth. The
                    // outer rails fade into OLED black before the texture edge.
                    using (var arc = new Pen(Color.FromArgb(85,glow),1.4f))
                    {
                        plane.DrawArc(arc,-173,219,346,44,5,170);
                        plane.DrawArc(arc,-173,219,346,44,210,120);
                        arc.Color = Color.FromArgb(46,tint);
                        plane.DrawEllipse(arc,-201,214,402,54);
                        arc.Color = Color.FromArgb(156,glow);
                        plane.DrawArc(arc,-150,222,300,38,40,99);
                    }
                    Mist(plane,new RectangleF(-166,214,332,54),tint,58);
                    Glass.Beam(plane,-154,241,308,glow,150,1.5f);
                }
            }
            float w = Math.Min(Width,diameter*1.56f);
            float h = Math.Min(Height,diameter*1.30f);
            // The backdrop and its orbiting lights travel with the marble when
            // switching modes. Fit once, then zoom the whole stage together.
            float factor = Math.Min(w/720f,h/600f) * transition;
            g.DrawImage(stageLight,(Width-720*factor)/2,(Height-600*factor)/2,720*factor,600*factor);
            if (diameter < 142 || HasAttachment || freezeOrb || reduceMotion || !CanAnimate()) return;
            var saved = g.Save();
            g.TranslateTransform(Width/2f,Height/2f);
            g.ScaleTransform(factor,factor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // The two arcs share the marble clock, so they still respect frame
            // throttling, freeze and reduced motion. No extra render loop.
            g.RotateTransform((float)(this.angle*180/Math.PI*.65));
            using (var edge = new Pen(tint,2f))
            using (var point = new SolidBrush(Glass.Mix(tint,Color.White,163)))
            {
                for (int side=0;side<2;side++)
                {
                    for(int i=0;i<10;i++)
                    {
                        edge.Color=Color.FromArgb(198-i*19,tint);
                        g.DrawArc(edge,-265,-265,530,530,-3*(i+1),3.2f);
                    }
                    g.FillEllipse(point,262,-3,6,6);
                    g.RotateTransform(180);
                }
            }
            g.Restore(saved);
        }

        private static void Mist(Graphics g, RectangleF bounds, Color color, int opacity)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(bounds);
                using (var gradient = new PathGradientBrush(path))
                {
                    gradient.CenterColor = Color.FromArgb(opacity,color);
                    gradient.SurroundColors = new[] {Color.FromArgb(0,color)};
                    g.FillPath(gradient,path);
                }
            }
        }
    }
}
