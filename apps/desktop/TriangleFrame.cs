using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;

namespace Hermes.Desktop
{
    // Three bevelled rails float around the existing, separately animated marble.
    internal static class TriangleFrame
    {
        internal const float Offset = 17, Inset = .44f;

        // Concentric corner arcs meet the sides tangentially. Each third starts
        // at one rounded corner and ends at the start of the following corner.
        private sealed class Rail
        {
            private const int Steps = 16;
            private const double Turn = 2 * Math.PI / 3;
            private const double Centre = 74;
            internal readonly PointF[] Outline = new PointF[3 * (Steps + 1)];
            private readonly double arcFraction;

            internal Rail(double radius)
            {
                double arc = radius * Turn;
                arcFraction = arc / (arc + Centre * Math.Sqrt(3));
                for (int side = 0; side < 3; side++)
                {
                    double direction = side * Turn - Math.PI / 2;
                    for (int i = 0; i <= Steps; i++)
                    {
                        double angle = direction + Turn * ((double)i / Steps - .5);
                        Outline[side * (Steps + 1) + i] = new PointF(
                            (float)(Centre * Math.Cos(direction) + radius * Math.Cos(angle)),
                            (float)(Centre * Math.Sin(direction) + radius * Math.Sin(angle)));
                    }
                }
            }

            // Follow the outline by distance so the light keeps its speed and
            // its tail wraps around the corners instead of blinking out.
            internal PointF At(double position)
            {
                position -= 3 * Math.Floor(position / 3);
                int side = (int)position;
                double t = position - side;
                double step = t < arcFraction ? Steps * t / arcFraction :
                    Steps + (t - arcFraction) / (1 - arcFraction);
                int index = side * (Steps + 1) + (int)step;
                var a = Outline[index % Outline.Length];
                var b = Outline[(index + 1) % Outline.Length];
                float u = (float)(step - (int)step);
                return new PointF(a.X + u * (b.X - a.X), a.Y + u * (b.Y - a.Y));
            }
        }

        private static readonly Rail[] Rails = { new Rail(14), new Rail(11), new Rail(8) };

        internal static void PaintSwatch(Graphics g, Brush swatch, float size, float middle)
        {
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(1.35f * size, middle + .1f * size);
                g.ScaleTransform(size / 150, size / 150);
                g.FillPolygon(swatch, Rails[0].Outline);
            }
            finally { g.Restore(state); }
        }

        internal static void Paint(Graphics g, double phase, Quaternion tilt, float pulse, bool small, bool contrast, Color accent)
        {
            var state = g.Save();
            try
            {
                g.TranslateTransform(0, Offset);
                var normal = Vector3.Transform(Vector3.UnitZ, tilt);
                g.RotateTransform(6 * normal.X + (float)Math.Sin(phase * .55) * 2);
                g.ScaleTransform(1 - .08f * Math.Abs(normal.X), 1 - .10f * Math.Abs(normal.Y));
                using (var pen = new Pen(accent) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var light = new SolidBrush(Color.White))
                {
                    for (int j=0; j<3; j++)
                    {
                        var rail = Rails[j];
                        var vertices = rail.Outline;
                        if (!contrast && j==0)
                        {
                            pen.Width=12; pen.Color=Color.FromArgb(16,accent); g.DrawPolygon(pen,vertices);
                            pen.Width=6; pen.Color=Color.FromArgb(45,accent); g.DrawPolygon(pen,vertices);
                        }
                        pen.Width = j==0 ? 2.1f : j==1 ? .65f : .95f;
                        pen.Color=contrast ? accent : Color.FromArgb(j==0?235:j==1?100:165,accent);
                        g.DrawPolygon(pen,vertices);
                        if (j==0 && !contrast)
                        {
                            pen.Width=.72f; pen.Color=Color.FromArgb(188,255,238,191);
                            g.DrawPolygon(pen,vertices);
                        }
                        if (j==1 || contrast) continue;
                        double travel = phase * (j == 0 ? .32 : -.21) + .35 + j * .1;
                        for (int k = 0; k < 3; k++)
                        {
                            for (int n = small ? 5 : 11; n >= 0; n--)
                            {
                                PointF point = rail.At(k + travel - n * .011);
                                float radius = (1 - n * .065f) * (1.45f + pulse);
                                light.Color = n == 0 ? Color.White : Color.FromArgb(185 - 15 * n, accent);
                                g.FillEllipse(light, point.X - radius, point.Y - radius, 2 * radius, 2 * radius);
                            }
                        }
                    }
                }
            }
            finally { g.Restore(state); }
        }
    }
}
