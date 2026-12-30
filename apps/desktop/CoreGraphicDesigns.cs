using System;
using System.Drawing;
using System.Numerics;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class CoreGraphic
    {
        private Color DesignAccent
        {
            get
            {
                switch (Colour)
                {
                    case OrbDesign.Galaxy: return Color.FromArgb(182,112,255);
                    case OrbDesign.Jarvis: return Color.FromArgb(56,202,255);
                    case OrbDesign.Aurora: return Color.FromArgb(80,252,201);
                    case OrbDesign.Classic: return HermesTheme.ForColour(Colour).Accent;
                    default: return accent;
                }
            }
        }

        private static Color[] AtmosphereColours(OrbDesign design)
        {
            var edge = design == OrbDesign.Galaxy ? Color.FromArgb(134,41,235) :
                design == OrbDesign.Jarvis ? Color.FromArgb(0,125,255) : Color.FromArgb(3,201,167);
            var body = design == OrbDesign.Galaxy ? Color.FromArgb(32,8,82) :
                design == OrbDesign.Jarvis ? Color.FromArgb(0,35,71) : Color.FromArgb(0,41,51);
            return new[] { Color.FromArgb(0,edge), Color.FromArgb(19,edge), Color.FromArgb(148,edge),
                Color.FromArgb(104,edge), Color.FromArgb(183,body), Color.FromArgb(186,body),
                Color.FromArgb(204,edge), Color.FromArgb(241,edge), Color.White };
        }

        // GDI+ can report OutOfMemory while stroking a nearly zero arc
        // with a wide pen. Below one degree the chord differs from the
        // arc by less than .004 drawing units even on the outer dial.
        internal static void DrawRingArc(Graphics g, Pen pen, float radius, float start, float sweep, float cx=0, float cy=0)
        {
            if (sweep >= 1f)
            {
                g.DrawArc(pen, cx-radius, cy-radius, radius * 2, radius * 2, start, sweep);
                return;
            }
            if (sweep <= 0) return;
            double a = start * Math.PI / 180, b = a + sweep * Math.PI / 180;
            float x = cx+radius * (float)Math.Cos(a), y = cy+radius * (float)Math.Sin(a);
            float endX = cx+radius * (float)Math.Cos(b), endY = cy+radius * (float)Math.Sin(b);
            if (x != endX || y != endY) g.DrawLine(pen, x, y, endX, endY);
        }

        // A nested optical instrument. The outer dial follows the viewer's hand,
        // whilst the inner aperture and the star field turn in opposing directions.
        private void DrawIris(Graphics g, bool small, float degrees, float energy)
        {
            var axis = Vector3.Transform(Vector3.UnitZ, Orientation);
            var state = g.Save();
            g.TranslateTransform(5*axis.X,5*axis.Y);
            g.ScaleTransform(1-.065f*Math.Abs(axis.X),1-.065f*Math.Abs(axis.Y));
            var palette = HermesTheme.ForColour(Colour);
            bool blue = Colour == OrbDesign.Jarvis;
            using (var guide = new Pen(blue ? Color.FromArgb(145,31,135,247) : Color.FromArgb(145,palette.Press), .74f))
            using (var ice = new Pen(blue ? Color.FromArgb(211,195,251,255) : Color.FromArgb(211,palette.Glint), 1.2f))
            using (var lit = new Pen(blue ? Color.FromArgb(220,28,192,255) : Color.FromArgb(220,palette.Accent), 2.7f + energy))
            using (var glow = new Pen(blue ? Color.FromArgb(61,6,112,255) : Color.FromArgb(61,palette.Press), 7f))
            {
                float show = goldBands.Assembly;
                float start = degrees + 28 * axis.X;
                int count = small ? 48 : 120;
                for (int i=0; i < count*show; i++)
                {
                    double a = angle + i*Revolution/count;
                    float c=(float)Math.Cos(a), s=(float)Math.Sin(a);
                    float edge = i%10==0 ? 94 : i%5==0 ? 91 : 89;
                    g.DrawLine(i%5==0 ? ice : guide,85*c,85*s,edge*c,edge*s);
                }
                if (show <= 0) { g.Restore(state); return; }
                for (int i=0; i<6; i++)
                {
                    float phase = start + 60*i;
                    DrawRingArc(g, guide, 82, phase, 57 * show);
                    DrawRingArc(g, glow, 78, phase, 39 * show);
                    DrawRingArc(g, lit, 78, phase, 39 * show);
                    DrawRingArc(g, ice, 78, phase+42, 3 * show);
                    DrawRingArc(g, ice, 74, phase+21, 25 * show);
                }
                g.TranslateTransform(-8*axis.X,-8*axis.Y);
                for (int i=0; i<12; i++)
                {
                    float phase = -2*start+i*30;
                    DrawRingArc(g, lit, 47, phase, 21 * show);
                    DrawRingArc(g, ice, 43, phase-5, 13 * show);
                }
                Ring(g,guide,51);
                Ring(g,ice,36+energy*2);
            }
            g.Restore(state);
        }

        // Project two interwoven curtains of light. A single scratch polyline
        // serves every filament and all depths, including the compact player.
        private readonly PointF[] tideLine = new PointF[129];

        private void DrawAurora(Graphics g, bool small, float scale, float energy)
        {
            var lean = Quaternion.Slerp(Quaternion.Identity,Orientation,.58f);
            double time = angle + goldBands.Flow;
            var palette = HermesTheme.ForColour(Colour);
            int strands = small || scale < .75f ? 7 : 15;
            using (var light = new Pen(Color.White))
            using (var glow = new Pen(Color.FromArgb(22,palette.Accent), 5))
            {
                for (int band=0; band<2; band++)
                {
                    for (int strand=0; strand<strands; strand++)
                    {
                        double u = strand/(double)(strands-1);
                        double shift = band*Math.PI + 1.1*u;
                        for (int i=0; i<tideLine.Length; i++)
                        {
                            double a = Revolution*i/(tideLine.Length-1);
                            double wave = 3*a + time + shift;
                            double radius = 64 + 13*u + (12+5*energy)*Math.Cos(wave) + 6*Math.Sin(2*a-time*2);
                            double z = 32*Math.Sin(wave)+15*Math.Sin(2*a+shift);
                            var p = Vector3.Transform(new Vector3((float)(radius*Math.Cos(a-angle)),
                                (float)(radius*Math.Sin(a-angle)),(float)z),lean);
                            float m = (1+p.Z*.0018f) * (.48f + .52f*goldBands.Assembly);
                            tideLine[i] = new PointF(p.X*m,p.Y*m);
                        }
                        bool rim = strand == 0 || strand == strands-1;
                        int alpha = rim ? 226 : 62;
                        light.Width = rim ? 1.14f : .72f;
                        if (Colour == OrbDesign.Aurora)
                            light.Color = band == 0 ? Color.FromArgb(alpha,30+(int)(195*u),255,145+(int)(105*u)) :
                                Color.FromArgb(alpha,35+(int)(99*u),134+(int)(107*u),255);
                        else
                        {
                            var from = band == 0 ? palette.Accent : palette.Press;
                            var to = band == 0 ? palette.Glint : palette.Light;
                            light.Color = Color.FromArgb(alpha, (int)(from.R + u*(to.R-from.R)),
                                (int)(from.G + u*(to.G-from.G)), (int)(from.B + u*(to.B-from.B)));
                        }
                        if (rim) g.DrawLines(glow,tideLine);
                        g.DrawLines(light,tideLine);
                    }
                }
                light.Width = 1;
                light.Color = Color.FromArgb(169,goldBands.InnerLight);
                for (int k=0;k<3;k++) Ring(g,light,35+k*1.9f+energy*2);
            }
            goldBands.Paint(g,scale,angle,Orientation,energy);
        }
    }
}
