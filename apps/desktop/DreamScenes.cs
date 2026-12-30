using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Hermes.Desktop
{
    internal sealed partial class DreamWindow
    {
        // A shared path buffer serves the light trails in every scene.
        private readonly PointF[] trail = new PointF[73];
        private const double Tau = 2 * Math.PI;

        private static void ClockEdges(Graphics g, float x, float y, float unit)
        {
            using (var line = new Pen(Color.FromArgb(95,HermesTheme.Amber),Math.Max(1,unit*.001f)))
            using (var dot = new SolidBrush(HermesTheme.Apricot))
            {
                float size = unit*.004f;
                for (int dir=-1; dir<=1; dir+=2)
                {
                    float start = x+dir*.118f*unit, end = x+dir*.20f*unit;
                    g.DrawLine(line,start,y,end,y);
                    g.FillEllipse(dot,start-size/2,y-size/2,size,size);
                }
            }
        }

        private static void Flare(Graphics g, SolidBrush spot, float x, float y, float r)
        {
            spot.Color = Color.FromArgb(19,HermesTheme.Amber);
            for(int k=4;k>1;k--) g.FillEllipse(spot,x-k*r,y-k*r,2*k*r,2*k*r);
            spot.Color = Color.FromArgb(160,HermesTheme.Apricot);
            g.FillEllipse(spot,x-.17f*r,y-4*r,.34f*r,8*r);
            g.FillEllipse(spot,x-3*r,y-.17f*r,6*r,.34f*r);
            spot.Color = HermesTheme.Ink;
            g.FillEllipse(spot,x-r,y-r,2*r,2*r);
        }

        // An eclipse limb in the foreground, with a thin scattering layer.
        // The centre remains unobstructed, including the clock on portrait displays.
        private static void Horizon(Graphics g, float width, float height, float unit, double t, bool deep, float beat)
        {
            var state = g.Save();
            float r = unit * (deep ? .87f : 1.06f);
            float lift = (float)Math.Sin(t*.044) * unit*.014f;
            g.TranslateTransform(deep ? width : 0, deep ? 0 : height);
            if (deep) g.RotateTransform(180);
            g.TranslateTransform(-r*.36f, r*.63f + lift);
            using (var line = new Pen(HermesTheme.Apricot))
            using (var shadow = new SolidBrush(Color.Black))
            {
                g.FillEllipse(shadow,-r,-r,2*r,2*r);
                for (int i=12;i>=0;i--)
                {
                    float radius = r + i*i*unit*.00033f;
                    line.Width = unit*(.0016f+.00145f*i);
                    line.Color = Color.FromArgb(4+(12-i)*(12-i)/7,HermesTheme.Amber);
                    g.DrawArc(line,-radius,-radius,2*radius,2*radius,285,55);
                }
                line.Width=Math.Max(.9f,unit*.0015f);
                line.Color=Color.FromArgb(184,HermesTheme.Apricot);
                g.DrawArc(line,-r,-r,2*r,2*r,285,55);
                // An orbiting sun skims the horizon, with a narrow diffraction streak.
                double a = -1.012+.095*Math.Sin(t*.085);
                g.TranslateTransform(r*(float)Math.Cos(a),r*(float)Math.Sin(a));
                g.RotateTransform(90+(float)(a*180/Math.PI));
                float radiusSun = (.012f+.006f*beat)*unit;
                for(int i=24;i>=1;i--)
                {
                    float v=radiusSun*i*.5f;
                    shadow.Color=Color.FromArgb(3+(24-i)*(24-i)/30,HermesTheme.Amber);
                    g.FillEllipse(shadow,-v,-v*.52f,2*v,v*1.04f);
                    shadow.Color=Color.FromArgb(12,HermesTheme.Apricot);
                    g.FillEllipse(shadow,-v*1.55f,-radiusSun*.16f,v*3.1f,radiusSun*.32f);
                }
                shadow.Color=HermesTheme.Ink;
                g.FillEllipse(shadow,-radiusSun,-radiusSun,2*radiusSun,2*radiusSun);
                shadow.Color=Color.Black;
                g.FillEllipse(shadow,-r,0,2*r,2*r);
            }
            g.Restore(state);
        }

        private void Streamers(Graphics g, double t, float pulse, bool deep)
        {
            // Two twisting fans of dust, with individual bright knots drifting outwards.
            var state=g.Save();
            g.RotateTransform((deep ? -9 : -14)+(float)Math.Sin(t*.095)*3);
            float range=deep ? 480 : 339;
            using (var ribbon=new LinearGradientBrush(new PointF(-range,0),new PointF(range,0),Color.Transparent,Color.Transparent))
            using (var filament=new Pen(HermesTheme.Amber))
            using (var light=new SolidBrush(HermesTheme.Ink))
            {
                for(int side=-1;side<=1;side+=2)
                {
                    for(int k=0;k<13;k++)
                    {
                        double shift=k/12.0-.5;
                        double phase=t*.31+side*.7+shift*1.45;
                        for(int j=0;j<trail.Length;j++)
                        {
                            double u=j/(double)(trail.Length-1);
                            double x=side*(50+u*(deep?430:289));
                            double spread=(deep?24:39)*Math.Sin(u*Math.PI);
                            double y=side*(deep ? 7 : -8)+spread*(shift+.67*Math.Sin(phase-5*u))+
                                (deep?9:15)*Math.Sin(phase*.66+u*7)*side;
                            trail[j]=new PointF((float)x,(float)y);
                        }
                        filament.Width=k==6 ? 1.1f : .53f;
                        Color tint=k==6 ? HermesTheme.Apricot : HermesTheme.Amber;
                        Color lit=Color.FromArgb((int)((k==6 ? 125 : 57)*(1-Math.Abs(shift))),tint);
                        Color edge=Color.FromArgb(0,tint);
                        ribbon.InterpolationColors=new ColorBlend {
                            Colors=new[]{edge,lit,lit,edge},
                            Positions=new[]{0f,.17f,.83f,1f}
                        };
                        filament.Brush=ribbon;
                        g.DrawLines(filament,trail);
                        for(int m=0;m<7;m++)
                        {
                            double f=((m*.61803+k*.3827+t*(.046+.007*(k%5)))%1)*(trail.Length-1);
                            int n=Math.Min(trail.Length-2,(int)f);
                            float x=trail[n].X+(float)(f-n)*(trail[n+1].X-trail[n].X);
                            float y=trail[n].Y+(float)(f-n)*(trail[n+1].Y-trail[n].Y);
                            float fade=(float)Math.Sin(Math.PI*f/(trail.Length-1));
                            float radius=fade*(.45f+.38f*(m%3)+pulse*.4f);
                            if(m==0 && k%4==0 && radius>.2f) Flare(g,light,x,y,3*radius);
                            else
                            {
                                light.Color=Color.FromArgb((int)(200*fade),m%2==0?HermesTheme.Apricot:HermesTheme.Ink);
                                g.FillEllipse(light,x-radius,y-radius,2*radius,2*radius);
                            }
                        }
                    }
                }
            }
            g.Restore(state);
        }

        private void Stars(Graphics g, double t, float pulse)
        {
            bool wide = style == DreamStyle.DeepSpace;
            using (var dot = new SolidBrush(HermesTheme.Amber))
            {
                int count = wide ? 410 : 286;
                for (int i=1;i<=count;i++)
                {
                    double radius = 49 + (i*73 % (wide ? 505 : 317));
                    double a = i*2.399963 + t*4/radius;
                    float x=(float)(radius*Math.Cos(a));
                    float y=(float)(radius*Math.Sin(a))*(wide ? .61f : .32f)-.14f*x;
                    if (y > (wide ? 155 : 113) && Math.Abs(x)<160) continue;
                    float focus = (float)(.5+.5*Math.Cos(t*.85+i*12.34));
                    float r = .37f+.46f*focus+.25f*pulse;
                    if (i%29==0) Flare(g,dot,x,y,1.5f*r);
                    else
                    {
                        dot.Color = Color.FromArgb((int)(42+143*focus),i%3==0 ? HermesTheme.Ink : HermesTheme.Apricot);
                        g.FillEllipse(dot,x-r,y-r,2*r,2*r);
                    }
                }
            }
        }

        private static void Dial(Graphics g, double seconds, float pulse)
        {
            using (var stroke = new Pen(Color.FromArgb(92,HermesTheme.Amber),.92f))
            using (var tip = new SolidBrush(HermesTheme.Apricot))
            {
                g.DrawEllipse(stroke,-116,-116,232,232);
                for (int i=0;i<60;i++)
                {
                    double a=i*Tau/60;
                    float c=(float)Math.Cos(a), s=(float)Math.Sin(a);
                    bool hourMark=i%5==0;
                    stroke.Color=Color.FromArgb(hourMark ? 198 : 93,HermesTheme.Apricot);
                    float end = hourMark ? 112 : 107;
                    g.DrawLine(stroke,c*104,s*104,c*end,s*end);
                }
                float phase = (float)(seconds%60)*6-90;
                for(int i=0;i<9;i++)
                {
                    stroke.Color=Color.FromArgb(230-25*i,HermesTheme.Amber);
                    stroke.Width=2.1f-.18f*i;
                    g.DrawArc(stroke,-116,-116,232,232,phase-7*i-7,7.1f);
                }
                Flare(g,tip,(float)Math.Cos(phase*Tau/360)*116,(float)Math.Sin(phase*Tau/360)*116,3+pulse);
            }
        }

        private void Corona(Graphics g, double t, float pulse, bool dial)
        {
            using (var pen = new Pen(Color.FromArgb(145,HermesTheme.Amber), .9f))
            {
                if (dial)
                {
                    for(int i=0; i<4; i++)
                    {
                        float radius=43+i*11+pulse*3;
                        float start=(float)(t*(i%2==0 ? 15 : -12))+i*22;
                        pen.Color=Color.FromArgb(i==1 ? 211 : 137, i==3 ? HermesTheme.Apricot : HermesTheme.Amber);
                        pen.Width=i==1 ? 2.6f : 1;
                        for (int k=0;k<6;k++)
                            g.DrawArc(pen,-radius,-radius,2*radius,2*radius,start+60*k,34+4*i);
                    }
                    return;
                }
                for (int k=0;k<10;k++)
                {
                    pen.Color=Color.FromArgb(k%5==0 ? 195 : 70,k<5 ? HermesTheme.Apricot : HermesTheme.Amber);
                    for(int j=0;j<trail.Length;j++)
                    {
                        double a=j*Tau/(trail.Length-1);
                        double r=63+17*Math.Sin(a*3+t*.42+k*.48)+pulse*5;
                        trail[j]=new PointF((float)(r*Math.Cos(a-t*.19)),(float)(r*Math.Sin(a-t*.19)));
                    }
                    g.DrawLines(pen,trail);
                }
            }
        }

        // Split each inclined orbit into a rear and a near half around the marble.
        // The nearest moon crosses in front of the rings, the furthest is occluded.
        private static void Orrery(Graphics g, double t, float pulse, bool front)
        {
            using (var pen = new Pen(HermesTheme.Amber))
            using (var dot = new SolidBrush(HermesTheme.Apricot))
            {
                if (!front)
                {
                    pen.Color=Color.FromArgb(78,HermesTheme.Amber);
                    pen.Width=.55f;
                    g.DrawEllipse(pen,-99,-99,198,198);
                    for(int i=0;i<120;i++)
                    {
                        double a = i*Tau/120+t*.035;
                        float c=(float)Math.Cos(a), s=(float)Math.Sin(a);
                        float r=i%10==0 ? 109 : i%5==0 ? 106 : 103;
                        pen.Color=Color.FromArgb(i%10==0 ? 176 : 82,HermesTheme.Apricot);
                        g.DrawLine(pen,c*101,s*101,c*r,s*r);
                    }
                }
                for(int k=0;k<3;k++)
                {
                    var state=g.Save();
                    g.RotateTransform((float)(-10+3*Math.Sin(.08*t+k)+k*4));
                    float radius=137+k*55;
                    float minor=(float)(43+6*k+8*Math.Cos(.11*t+k));
                    pen.Color=Color.FromArgb(front ? 92 : 58,HermesTheme.Amber);
                    pen.Width=.67f;
                    g.DrawArc(pen,-radius,-minor,2*radius,2*minor,front ? 0 : 180,180);
                    for(int m=0;m<3;m++)
                    {
                        double phase = t*(.20-.037*k)+k*2.97+m*Tau/3;
                        for (int j=19;j>=0;j--)
                        {
                            double a = phase-j*.024;
                            if ((Math.Sin(a)>=0)!=front) continue;
                            float x=radius*(float)Math.Cos(a), y=minor*(float)Math.Sin(a);
                            float r=(20-j)*.047f;
                            dot.Color=Color.FromArgb(195-j*9,HermesTheme.Apricot);
                            g.FillEllipse(dot,x-r,y-r,2*r,2*r);
                            if(j!=0) continue;
                            if(m==0)
                            {
                                r=front ? 5.1f+pulse : 3.5f;
                                dot.Color=HermesTheme.Amber;
                                g.FillEllipse(dot,x-r,y-r,r*2,r*2);
                                dot.Color=Color.Black;
                                g.FillEllipse(dot,x-.45f*r,y-r,r*1.6f,r*1.98f);
                            }
                            else Flare(g,dot,x,y,(front ? 1.7f : 1.1f)+pulse);
                        }
                    }
                    g.Restore(state);
                }
            }
        }

        // The far half of the disc is lifted into a luminous arch. The near edge
        // is compressed into a thin descending lane. The two meet at the limbs.
        private void Accretion(Graphics g, double t, float pulse, bool front)
        {
            var state=g.Save();
            g.RotateTransform((float)(-9 + 2*Math.Sin(.09*t)));
            using (var filament = new Pen(HermesTheme.Amber))
            using (var glow = new Pen(Color.FromArgb(17,HermesTheme.Amber),6))
            using (var dot = new SolidBrush(HermesTheme.Apricot))
            {
                for(int i=0;i<22;i++)
                {
                    double u=i/21.0, phase=i*2.399963+t*(.55-.36*u);
                    double extent=147+185*u;
                    double rise=98+27*u+6*Math.Sin(phase);
                    for (int j=0;j<trail.Length;j++)
                    {
                        double along=-Math.Cos(Math.PI*j/(trail.Length-1));
                        double x=extent*along;
                        double depth=Math.Sqrt(Math.Max(0,1-along*along));
                        double dx=x/(86+38*u);
                        double curve=1/(1+dx*dx*dx*dx);
                        double y=front ? 14+11*u+11*curve : -12-12*u-rise*curve;
                        y+=3*Math.Sin(phase+along*5)+1.7*Math.Cos(13*along-phase);
                        trail[j]=new PointF((float)x,(float)(y*depth));
                    }
                    if(i%5==0) g.DrawLines(glow,trail);
                    float weight=(float)((1-.65*u)*(.68+.32*Math.Cos(phase)));
                    filament.Color = Color.FromArgb((int)(56+179*weight),i%6==0 ? HermesTheme.Ink :
                        i%3==0 ? HermesTheme.Apricot : HermesTheme.Amber);
                    filament.Width=.48f+.59f*weight+.26f*pulse;
                    g.DrawLines(filament,trail);
                    for(int j=0;j<6;j++)
                    {
                        double a=phase+j*Tau/6;
                        if ((Math.Sin(a)>=0)!=front) continue;
                        double f=Math.Acos(-Math.Cos(a))/Math.PI*(trail.Length-1);
                        int n=Math.Min(trail.Length-2,(int)f);
                        var p=trail[n];
                        float x=p.X+(trail[n+1].X-p.X)*(float)(f-n);
                        float y=p.Y+(trail[n+1].Y-p.Y)*(float)(f-n);
                        if (i%11==0 && j%2==0) Flare(g,dot,x,y,1.5f+pulse);
                        else
                        {
                            dot.Color=HermesTheme.Apricot;
                            g.FillEllipse(dot,x-.68f,y-.68f,1.36f,1.36f);
                        }
                    }
                }
            }
            g.Restore(state);
        }
    }
}
