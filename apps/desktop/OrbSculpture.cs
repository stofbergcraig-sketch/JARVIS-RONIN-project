using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using Hermes.Storage;

namespace Hermes.Desktop
{
    // Project in the marble's 212-unit camera. Draw back layers before the
    // liquid glass and front layers afterwards, in every window including Dream.
    internal sealed class OrbSculpture
    {
        private const double Tau = Math.PI*2;
        private static float C(double a) { return (float)Math.Cos(a); }
        private static float S(double a) { return (float)Math.Sin(a); }
        private static readonly Vector3[] crystal = Crystal();
        private readonly PointF[] curve = new PointF[61], facet = new PointF[3];
        private readonly Vector3[] nodes = new Vector3[12];
        private readonly PointF[] aRail = new PointF[181], bRail = new PointF[181];
        private readonly float[] railDepth = new float[181];

        private static Vector3[] Crystal()
        {
            var vertices = new Vector3[12];
            vertices[0] = new Vector3(0,0,88);
            vertices[11] = -vertices[0];
            for (int i=0; i<10; i++)
            {
                double a = Tau*i/10;
                vertices[i+1] = new Vector3(78.7f*C(a),78.7f*S(a),i%2==0 ? 39.35f : -39.35f);
            }
            return vertices;
        }

        private static PointF Project(Vector3 v)
        {
            float scale = 1 + v.Z*.0014f;
            return new PointF(v.X*scale,v.Y*scale);
        }

        // Follow the projected path between samples. Snapping to a vertex
        // left slow glints stationary for several frames, then jumping.
        private PointF AlongCurve(double position)
        {
            int i = Math.Max(0,Math.Min(curve.Length-2,(int)position));
            var a=curve[i]; var b=curve[i+1];
            float t=(float)(position-i);
            return new PointF(a.X+(b.X-a.X)*t,a.Y+(b.Y-a.Y)*t);
        }

        private static void Spark(Graphics g, SolidBrush fill, Color colour, PointF p, float r)
        {
            fill.Color = Color.FromArgb(22,colour);
            g.FillEllipse(fill,p.X-r*4,p.Y-r*4,8*r,8*r);
            fill.Color = Color.FromArgb(77,colour);
            g.FillEllipse(fill,p.X-r*1.9f,p.Y-r*1.9f,3.8f*r,3.8f*r);
            fill.Color = Color.White;
            g.FillEllipse(fill,p.X-r,p.Y-r,2*r,2*r);
        }

        internal void Paint(Graphics g, Bitmap marble, float width, OrbDesign design, HermesTheme.Palette p,
            double time, Quaternion orientation, float energy, float assembly, bool small)
        {
            var rotation = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(Quaternion.Identity,orientation,.68f));
            var axis = Vector3.TransformNormal(Vector3.UnitZ,rotation);
            using (var fine = new Pen(p.Light,.66f))
            using (var glow = new Pen(Color.FromArgb(34,p.Accent),4.5f))
            using (var ink = new SolidBrush(p.Light))
            {
                fine.LineJoin = glow.LineJoin = LineJoin.Round;
                for (int side=0; side<2; side++)
                {
                    bool front = side == 1;
                    if (front) g.DrawImage(marble,-width/2,-width/2,width,width);
                    if (assembly < .015f) continue;
                    var state = g.Save();
                    float size = .38f + .62f*assembly;
                    g.ScaleTransform(size,size);
                    switch (design)
                    {
                        case OrbDesign.Eclipse: Eclipse(g,p,time,axis,energy,front,small,fine,glow,ink); break;
                        case OrbDesign.Prism: Prism(g,p,time,rotation,energy,front,fine,glow,ink); break;
                        case OrbDesign.Helix: Helix(g,p,time,rotation,energy,front,fine,glow,ink); break;
                        case OrbDesign.Pulsar: Pulsar(g,p,time,axis,energy,front,small,fine,glow,ink); break;
                        case OrbDesign.Stardust: Stardust(g,p,time,rotation,energy,front,small,fine,ink); break;
                    }
                    g.Restore(state);
                }
            }
        }

        // The back of the disc arches over the core like light bent by a lens.
        private void Eclipse(Graphics g, HermesTheme.Palette p, double t, Vector3 axis, float energy,
            bool front, bool small, Pen line, Pen glow, SolidBrush ink)
        {
            g.RotateTransform(-19+8*S(t)+26*axis.X);
            float slope = .23f+.08f*C(t)+.12f*axis.Y;
            if (!front)
            {
                for (int k=0;k<9;k++)
                {
                    float r=40+k*1.65f+energy*2;
                    line.Color = Color.FromArgb(k==1 ? 255 : 94-10*k,k==1 ? p.Glint : p.Accent);
                    line.Width = k==1 ? 1.55f : 1;
                    if (k<3) g.DrawEllipse(glow,-r,-r,r*2,r*2);
                    g.DrawEllipse(line,-r,-r,r*2,r*2);
                }
            }
            int lanes=small?12:22;
            for (int k=0;k<=lanes;k++)
            {
                float u=(float)k/lanes, r=53+45*u;
                bool rim = k==0 || k==lanes/2 || k==lanes;
                for (int i=0;i<curve.Length;i++)
                {
                    double a = Math.PI*i/(curve.Length-1);
                    float x=C(a)*r;
                    float bend = front ? 0 : 37*(1-u)*Math.Max(0,1-x*x/3200);
                    curve[i]=new PointF(x,(front?1:-1)*S(a)*(r*slope+bend+2*S(3*a+2*t+u*3)));
                }
                line.Width = rim ? 1.1f : .67f;
                line.Color = Color.FromArgb(rim ? 226 : 74+(int)(53*C(6*u+t*3)),rim?p.Glint:p.Accent);
                if (rim) g.DrawLines(glow,curve);
                g.DrawLines(line,curve);
                double phase = (t*(k%3+1)+k*2.4)%Tau;
                if (front != (phase<Math.PI)) continue;
                double position=(1-Math.Abs(Math.PI-phase)/Math.PI)*(curve.Length-1);
                int j=(int)Math.Round(position);
                if (rim) Spark(g,ink,p.Accent,AlongCurve(position),1.4f+energy);
                line.Color=Color.FromArgb(180,p.Glint);
                for(int i=Math.Max(1,front?j-4:j+1);i<=Math.Min(60,front?j:j+5);i++)
                    g.DrawLine(line,curve[i-1],curve[i]);
            }
        }

        // A rotating icosahedron cut into sixty shallow triangular facets.
        private static Color CrystalTint(Color shadow, Color light, float weight)
        {
            float f = Math.Max(0, Math.Min(1,weight));
            return Color.FromArgb((int)(shadow.R+(light.R-shadow.R)*f),
                (int)(shadow.G+(light.G-shadow.G)*f),(int)(shadow.B+(light.B-shadow.B)*f));
        }

        private void Prism(Graphics g, HermesTheme.Palette p, double t, Matrix4x4 view, float energy,
            bool front, Pen edge, Pen glow, SolidBrush ink)
        {
            if (!front)
            {
                var m=Matrix4x4.CreateRotationY((float)t)*Matrix4x4.CreateRotationX(.38f+.22f*S(2*t))*view;
                for(int i=0;i<nodes.Length;i++) nodes[i]=Vector3.TransformNormal(crystal[i],m);
            }
            for(int i=0;i<10;i++)
            {
                var a=nodes[i+1]; var b=nodes[(i+2)%10+1];
                for(int half=0;half<2;half++)
                {
                    var c=half==0 ? nodes[(i+1)%10+1] : nodes[i%2==0 ? 0:11];
                    Vector3 centre=(a+b+c)/3;
                    var tip=Vector3.Normalize(centre)*(78+energy*7+3*S(t*3+i));
                    for(int j=0;j<3;j++)
                    {
                        var u=j==0?a:j==1?b:c; var v=j==0?b:j==1?c:a;
                        var n=Vector3.Normalize(Vector3.Cross(v-u,tip-u));
                        if(Vector3.Dot(centre,n)<0) n=-n;
                        if(front!=(n.Z>0)) continue;
                        // Blend instead of switching the facet colour and bloom on a
                        // single frame. Make front and rear lighting meet at grazing angles.
                        float facing=Math.Min(1,Math.Max(0,n.Z*4));
                        facing=facing*facing*(3-2*facing);
                        float diffuse=Math.Max(0,n.Z*.75f-n.Y*.57f-n.X*.32f);
                        float spec=diffuse*diffuse; spec*=spec;
                        facet[0]=Project(u); facet[1]=Project(v); facet[2]=Project(tip);
                        ink.Color=Color.FromArgb(7+(int)(facing*(6+12*diffuse+68*spec)),
                            CrystalTint(p.Press,p.Glint,spec*spec));
                        g.FillPolygon(ink,facet);
                        edge.Width=.56f;
                        edge.Color=Color.FromArgb(37+(int)(59*facing),p.Light);
                        g.DrawPolygon(edge,facet);
                        if(!front) continue;
                        edge.Color=Color.FromArgb((int)(facing*(142+spec*110)),CrystalTint(p.Accent,p.Glint,spec*1.5f));
                        edge.Width=1.1f;
                        int bloom=(int)(facing*42*spec);
                        if(bloom>0) {
                            glow.Color=Color.FromArgb(bloom,p.Accent);
                            g.DrawLine(glow,facet[0],facet[1]);
                        }
                        g.DrawLine(edge,facet[0],facet[1]);
                        // A bevel just inside each cut catches the moving key light.
                        g.DrawLine(edge,Project(u*.87f+tip*.13f),Project(v*.87f+tip*.13f));
                    }
                }
            }
            foreach(var vertex in nodes)
                if(front==(vertex.Z>0)) Spark(g,ink,p.Accent,Project(vertex),1.2f+.008f*vertex.Z);
        }

        private void Helix(Graphics g, HermesTheme.Palette p, double t, Matrix4x4 view, float energy,
            bool front, Pen pen, Pen glow, SolidBrush ink)
        {
            if(!front)
            {
                var m=Matrix4x4.CreateRotationX(.43f+.18f*S(t))*Matrix4x4.CreateRotationZ(-.49f)*view;
                for(int i=0;i<aRail.Length;i++)
                {
                    double a=Tau*i/(aRail.Length-1);
                    float x=C(a),y=S(a), radius=69+11*C(3*a-t);
                    var spine=new Vector3(x*radius,y*radius,24*S(3*a-t));
                    float split=14+3*energy, offset=split*C(6*a+t*2);
                    var cross=new Vector3(x*offset,y*offset,split*S(6*a+t*2));
                    aRail[i]=Project(Vector3.TransformNormal(spine+cross,m));
                    bRail[i]=Project(Vector3.TransformNormal(spine-cross,m));
                    railDepth[i]=Vector3.TransformNormal(spine,m).Z;
                }
            }
            for(int i=1;i<aRail.Length;i++)
            {
                if(front!=(railDepth[i]>0)) continue;
                if(i%3==0)
                {
                    pen.Color=Color.FromArgb(front?154:61,p.Light); pen.Width=.65f;
                    g.DrawLine(pen,aRail[i],bRail[i]);
                }
                for(int j=0;j<2;j++)
                {
                    var rail=j==0?aRail:bRail;
                    var a=rail[i-1]; var b=rail[i];
                    float flare=C(i*Tau/45-t*3+j*Math.PI);
                    g.DrawLine(glow,a,b);
                    pen.Width=front?2.55f:1.7f;
                    pen.Color=Color.FromArgb(front?232:143,j==0?p.Press:p.Accent);
                    g.DrawLine(pen,a,b);
                    pen.Width=front?1.05f:.7f;
                    pen.Color=Color.FromArgb((front?185:119)+(int)(flare*65),p.Glint);
                    g.DrawLine(pen,a,b);
                    if(i%9==0 && flare>.4f) Spark(g,ink,p.Light,b,1.1f+flare*.5f);
                }
            }
        }

        // Magnetic arcs emerge from the poles, wrapping around the line of sight.
        private void Pulsar(Graphics g, HermesTheme.Palette p, double t, Vector3 axis, float energy,
            bool front, bool small, Pen line, Pen glow, SolidBrush ink)
        {
            g.RotateTransform(22+9*S(t)+30*axis.X);
            int count=small?16:32;
            for(int k=0;k<count;k++)
            {
                double longitude=k*Tau/count+t;
                float depth=S(longitude);
                if(front!=(depth>0)) continue;
                float reach=74+14*C(longitude*4+t)+7*energy;
                for(int i=0;i<curve.Length;i++)
                {
                    double a=i*Math.PI/(curve.Length-1);
                    float dist=S(a)*reach;
                    float y=C(a)*(31+74*S(a)) + depth*dist*(axis.Y*.38f+.13f);
                    curve[i]=new PointF(dist*C(longitude),y);
                }
                bool bright=k%4==0;
                line.Color=Color.FromArgb((int)((bright?170:85)+depth*35),bright?p.Glint:p.Accent);
                line.Width=bright?1.04f:.62f;
                if(bright) g.DrawLines(glow,curve);
                g.DrawLines(line,curve);
                if(bright)
                {
                    double point=(2*t/Tau+k*.382)%1*(curve.Length-1);
                    Spark(g,ink,p.Light,AlongCurve(point),1.25f);
                }
            }
            if (!front) return;
            for(int sign=-1;sign<=1;sign+=2)
            {
                for(int j=-4;j<=4;j++)
                {
                    line.Color=Color.FromArgb(210-40*Math.Abs(j),p.Glint);
                    line.Width=1.25f;
                    g.DrawLine(line,j*1.9f,sign*34,0,sign*(99-5*Math.Abs(j)));
                }
                for(int k=0;k<5;k++)
                {
                    float phase=(float)((t/Tau*3+k*.2)%1), r=15*(1-phase)+2;
                    line.Color=Color.FromArgb((int)(228*(1-phase)),p.Light);
                    line.Width=.9f;
                    g.DrawEllipse(line,-r,sign*(42+48*phase)-r*.27f,2*r,r*.54f);
                }
                Spark(g,ink,p.Accent,new PointF(0,sign*39),2.6f+energy);
            }
        }

        // Stable stars along five spiral arms. Vary the inclination of each
        // stream so the outer dust separates into sheets as the camera turns.
        private void Stardust(Graphics g, HermesTheme.Palette p, double t, Matrix4x4 view, float energy,
            bool front, bool small, Pen line, SolidBrush ink)
        {
            var m=Matrix4x4.CreateRotationX(.61f+.23f*S(t))*Matrix4x4.CreateRotationZ(-.58f)*view;
            int steps = small?78:156;
            for(int arm=0;arm<5;arm++)
            {
                for(int i=0;i<steps;i++)
                {
                    float u=(float)i/steps;
                    double angle=t+arm*Tau/5+u*3.3+.18*S(t*2+4*u);
                    float r=36+u*61, wave=S(u*6.6+arm*2+t);
                    float x=C(angle), y=S(angle);
                    for(int j=0;j<3;j++)
                    {
                        int seed=(i*739+arm*211+j*67);
                        float width=(j==0?1.3f:9f)*S(seed*27.31);
                        var v=Vector3.TransformNormal(new Vector3((r+width)*x,(r+width)*y,
                            17*wave+width*1.7f),m);
                        if(front!=(v.Z>0)) continue;
                        var q=Project(v);
                        float opacity=(.55f+.4f*S(t*4+seed))*(1-u*u*.83f);
                        float radius=(j==0?.82f:.52f)+.24f*energy+.004f*v.Z;
                        if(j==0 && i%23==4)
                        {
                            Spark(g,ink,p.Light,q,radius*1.75f);
                            line.Color=Color.FromArgb((int)(220*opacity),p.Glint);
                            g.DrawLine(line,q.X-4,q.Y,q.X+4,q.Y);
                            g.DrawLine(line,q.X,q.Y-5,q.X,q.Y+5);
                            continue;
                        }
                        ink.Color=Color.FromArgb((front?55:23)+(int)(193*opacity),j==0?p.Glint:p.Accent);
                        g.FillEllipse(ink,q.X-radius,q.Y-radius,2*radius,2*radius);
                    }
                }
            }
        }
    }
}
