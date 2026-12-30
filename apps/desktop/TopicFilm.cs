using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // The same photo belongs to both views. Only the fitted lens is cached, never a screen-sized frame.
    internal sealed partial class TopicPhoto
    {
        internal bool Cinema { get; private set; }
        internal string Credit = "";
        private string heading="", story="";
        private int number, total, seed;
        private bool hold, still;
        private Color light;
        private Bitmap lens, halo;
        private double revealAt;
        private EngineeringViewport assembly;
        private int partCount;
        private string sizeCaption;

        internal void Assembly(Hermes.Core.EngineeringModel.Demo demo,int current,int count)
        {
            if(assembly==null) assembly=new EngineeringViewport { BackColor=Color.Black };
            assembly.SetModel(demo.Mesh);
            partCount=demo.Mesh.Parts.Length;
            var bounds=demo.Mesh.Dimensions;
            sizeCaption=string.Format("XYZ    {0:G4} × {1:G4} × {2:G4} mm",bounds.X,bounds.Y,bounds.Z);
            AccessibleName=demo.Title;
            AccessibleDescription=demo.Explanation;
            Chapter(demo.Title,demo.Explanation,current,count);
            if(!still && !hold) { elapsed.Start(); fade.Start(); }
        }

        internal static string Narration(string text)
        {
            // Skip pronunciation guides, but retain the wording of the actual first sentence.
            string clean=Regex.Replace(text,@" \([^()]{1,100}\)(?= (?:is|was|are|were|or)\b)","",RegexOptions.CultureInvariant);
            var stop=Regex.Match(clean,@"(?<=[a-z0-9])\.(?= [A-Z])");
            return stop.Success && stop.Index>35 ? clean.Substring(0,stop.Index+1) : clean;
        }

        internal void FilmMode(bool enabled,Color accent,bool motion)
        {
            Cinema=enabled;
            light=accent;
            still=!motion;
            Margin=enabled?Padding.Empty:new Padding(0,8,18,8);
            fade.Stop();
            elapsed.Reset();
            ClearLens();
            if(enabled) SetLens();
            else animate=false;
            Invalidate();
        }

        internal void Chapter(string title,string text,int current,int count)
        {
            heading=title; story=text; number=current; total=count;
            seed=0;
            foreach(char c in title)seed=(seed*31+c)%997;
            elapsed.Reset();
            Invalidate();
        }

        internal void Hold(bool pause)
        {
            hold=pause;
            if(pause){elapsed.Stop();fade.Stop();}
            else if(Cinema && !still){elapsed.Start();fade.Start();}
            Invalidate();
        }

        private void SetLens()
        {
            ClearLens();
            revealAt=Math.Max(.5,Math.Min(13,elapsed.Elapsed.TotalSeconds));
            fade.Interval=24;
            if(!hold && !still){elapsed.Start();fade.Start();}
        }

        private void ClearLens()
        {
            if(halo!=null){halo.Dispose();halo=null;}
            if(lens!=null){lens.Dispose();lens=null;}
        }

        private void FitLens(int diameter)
        {
            diameter=Math.Min(1400,diameter);
            if(lens!=null && lens.Width==diameter)return;
            ClearLens();
            lens=new Bitmap(diameter,diameter,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using(var canvas=Graphics.FromImage(lens))
            using(var path=new GraphicsPath())
            {
                canvas.InterpolationMode=InterpolationMode.HighQualityBicubic;
                float k=diameter/(float)Math.Min(image.Width,image.Height);
                path.AddEllipse(.5f,.5f,diameter-1,diameter-1);
                canvas.SetClip(path);
                canvas.DrawImage(image,(diameter-image.Width*k)/2,(diameter-image.Height*k)/2,image.Width*k,image.Height*k);
                using(var shade=new PathGradientBrush(path))
                {
                    shade.CenterPoint=new PointF(diameter*.38f,diameter*.34f);
                    shade.CenterColor=Color.Transparent;
                    shade.SurroundColors=new[]{Color.FromArgb(214,1,5,12)};
                    shade.FocusScales=new PointF(.40f,.40f);
                    canvas.FillPath(shade,path);
                }
            }
        }

        private static float Ease(double t)
        {
            return SurfaceMotion.Smooth(t);
        }

        private void PaintFilm(Graphics g)
        {
            DrawFrame(g,still || (hold && elapsed.ElapsedMilliseconds==0)?6:Math.Min(14,elapsed.Elapsed.TotalSeconds));
        }

        internal void DrawFrame(Graphics g,double t)
        {
            g.Clear(Color.Black);
            if(Width<64 || Height<64)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            bool portrait=Height>Width;
            float w=Width,h=Height, u=Math.Min(w/1440f,h/780f);
            float x=w*.06f, y=h*.085f;
            float r=portrait?Math.Min(w*.30f,h*.165f):Math.Min(w*.182f,h*.305f);
            float cx=portrait?w*.5f:w*.733f,cy=portrait?h*.295f:h*.477f;
            // An opening flyby pulls back to a readable view. The camera returns
            // to the subject in the final seconds of each chapter.
            float approach=hold||still ? 0 : 1-Ease(t/.95);
            float detail=hold||still ? 0 : Ease((t-8)/3.1f)*(1-Ease((t-12)/2));
            float scale=1+approach*.77f+detail*.12f;
            float finalRadius=r;
            r*=scale;
            cx-=approach*(cx-w*.5f);
            cy+=approach*h*.035f;
            PaintDepth(g,t,w,h,cx,cy,u,approach);
            if(halo==null)
            {
                halo=new Bitmap(320,320,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using(var sky=Graphics.FromImage(halo))
                using(var mist=new GraphicsPath())
                {
                mist.AddEllipse(0,0,320,320);
                using(var glow=new PathGradientBrush(mist))
                {
                    glow.CenterColor=Color.FromArgb(105,light);
                    glow.SurroundColors=new[]{Color.Transparent};
                    sky.FillPath(glow,mist);
                }
                }
            }
            g.DrawImage(halo,cx-r*1.58f,cy-r*1.58f,r*3.16f,r*3.16f);
            // A projection of concentric ripples, each sampled in depth. Motion is time-based.
            using(var trace=new Pen(light))
            {
                var wave=new PointF[95];
                for(int j=0;j<24;j++)
                {
                    float z=j/24f;
                    for(int i=0;i<wave.Length;i++)
                    {
                        float a=i/(float)(wave.Length-1);
                        double d=(a-.70)*8;
                        double height=Math.Sin(d*1.8+seed+t*.42+z*3)+.44*Math.Cos(d*3-z*5+t*.53);
                        wave[i]=new PointF(a*w,h*(.80f+z*.134f)-(float)height*r*.09f*a*a);
                    }
                    trace.Color=Color.FromArgb(12+(int)(32*(1-z)),light);
                    g.DrawLines(trace,wave);
                }
            }
            var state=g.Save();
            g.TranslateTransform(cx,cy);
            g.ScaleTransform(r/240,r/240);
            PaintOrbit(g,t,false);
            if(assembly!=null)
            {
                float split=SurfaceMotion.Pace((t-2.1)/3.3)*(1-SurfaceMotion.Pace((t-10.4)/2.65));
                float yaw=1.13f+(float)(Math.PI*2)*Ease((t-.55)/12.8);
                float pitch=-.27f+(float)(Math.Cos(t*.52)*.21);
                var camera=g.Save();
                g.RotateTransform((float)(-16+9*Math.Sin(t*.33)));
                assembly.DrawAssembly(g,yaw,pitch,split,385+split*105,390);
                g.Restore(camera);
            }
            else if(image!=null)
            {
                FitLens(Math.Max(20,(int)(finalRadius*2)));
                float f=still||hold?1:Ease((t-revealAt)/.88);
                g.DrawImage(lens,-240,-240,480,480);
                if(f<1) using(var dark=new SolidBrush(Color.FromArgb((int)(255*(1-f)),Color.Black)))g.FillEllipse(dark,-241,-241,482,482);
            }
            if(assembly==null && (image==null || (!hold && !still && t-revealAt<.88)))
                PaintGlobe(g,t,image==null?1:1-Ease((t-revealAt)/.88));
            PaintOrbit(g,t,true);
            g.Restore(state);

            // Letterbox the flyby and leave the reading area clear as the camera settles.
            if(approach>0)
            {
                using(var mask=new SolidBrush(Color.Black))
                {
                    g.FillRectangle(mask,0,0,w,h*.115f*approach);
                    g.FillRectangle(mask,0,h*(1-.115f*approach),w,h*.115f*approach+1);
                }
            }
            if(!still && !hold && t<.95)
            {
                float sweep=Ease(t/.95);
                float sx=w*(.12f+.82f*sweep);
                float sy=h*(.66f-.34f*sweep);
                float flash=(float)Math.Pow(Math.Sin(sweep*Math.PI),4);
                Glass.Beam(g,sx-w*.3f,sy,w*.6f,light,(int)(35*flash),Math.Max(2,11*u));
                Glass.Beam(g,sx-w*.4f,sy,w*.8f,Color.White,(int)(170*flash),Math.Max(1,u));
                Glass.Beam(g,sx-w*.1f,sy,w*.2f,Color.White,(int)(230*flash),Math.Max(1,3*u));
            }
            if(approach>.72f)return;
            double intro=hold||still?6:Math.Max(0,t-.33);
            float leftWidth=portrait?w*.88f:w*.422f;
            float top=portrait?h*.53f:h*.255f;
            float h1=portrait?h*.102f:h*.184f;
            float bodyTop=top+h1+.026f*h;
            float slide=(1-Ease(intro/.78))*30*u;
            float small=Math.Max(11,15*u);
            DrawLine(g,Hermes.Core.RoninIdentity.Display+(assembly==null?"    /    R E S E A R C H":"    /    D E S I G N"),new RectangleF(x,y-16*u,w*.65f,32*u),small,Color.White,false,true);
            string serial=total==0?"":number.ToString("00")+"     /     "+total.ToString("00");
            DrawLine(g,serial,new RectangleF(w*.71f,y-17*u,w*.23f,34*u),small+2,light,true,true);
            using(var bar=new SolidBrush(light))
            {
                g.FillRectangle(bar,x,top-12*u,Math.Max(2,74*u*Ease(intro/.48)),3*u);
                int n=Math.Max(total,1);
                float segment=w*.88f/n;
                for(int i=0;i<n;i++)
                {
                    bar.Color=i+1==number?light:Color.FromArgb(63,light);
                    g.FillRectangle(bar,x+i*segment,h*.92f,segment-4*u,Math.Max(2,3*u));
                }
            }
            DrawLine(g,heading,new RectangleF(x-slide,top,leftWidth,h1),Math.Max(19,90*u),
                Color.FromArgb((int)(255*Ease(intro/.6)),Color.White),false,true);
            DrawLine(g,story,new RectangleF(x,bodyTop+(1-Ease((intro-.22)/.8))*14*u,leftWidth,h*.875f-bodyTop),
                Math.Max(15,23*u),Color.FromArgb((int)(255*Ease((intro-.2)/.72)),207,214,222),false,false);
            if(total>0)
            {
                DrawLine(g,assembly==null?"Wikipedia contributors   /   CC BY-SA":"LOCAL CAD    /    "+partCount.ToString("00")+" PARTS",new RectangleF(x,h*.94f,w*.45f,h*.055f),small,Color.Silver,false,false);
                float reveal=assembly==null || still || hold ? 1 : SurfaceMotion.Settle(SurfaceMotion.Unit((t-1.1)/.55));
                DrawLine(g,assembly==null?Credit:sizeCaption,new RectangleF(w*.52f,h*.94f+(1-reveal)*10*u,w*.42f,h*.055f),
                    small,Color.FromArgb((int)(255*SurfaceMotion.Unit(reveal)),Color.Silver),true,false);
            }
        }

        // Deterministic perspective dust. No new particle objects or bitmaps per frame.
        private void PaintDepth(Graphics g,double t,float w,float h,float cx,float cy,float u,float rush)
        {
            using(var pen=new Pen(light))
            {
                for(int i=1;i<=230;i++)
                {
                    double a=i*2.399963+seed*.063;
                    double z=.14+((i*.61803399+4-t*.023-rush*.18)%1);
                    float dx=(float)(Math.Cos(a)*h*.264/z);
                    float dy=(float)(Math.Sin(a)*h*.264/z);
                    float x=cx+dx, y=cy+dy;
                    if(x<0 || x>w || y<0 || y>h || (x<w*.5f && y>h*.21f && rush==0))continue;
                    int strength=(int)((.45+.5*Math.Pow(Math.Sin(i+t*.9),2))*Math.Min(165,64/z));
                    pen.Color=Color.FromArgb(strength,i%6==0 ? Color.White : light);
                    pen.Width=Math.Max(.65f,u*(float)(.48/z));
                    float trail=.002f+rush*.095f;
                    g.DrawLine(pen,x,y,x+dx*trail,y+dy*trail);
                }
            }
        }

        private static void DrawLine(Graphics g,string text,RectangleF box,float size,Color color,bool right,bool bold)
        {
            if(string.IsNullOrEmpty(text) || box.Width<1 || box.Height<1)return;
            using(var style=new StringFormat(StringFormat.GenericTypographic))
            using(var brush=new SolidBrush(color))
            {
                style.Alignment=right?StringAlignment.Far:StringAlignment.Near;
                style.LineAlignment=bold ?StringAlignment.Center:StringAlignment.Near;
                style.Trimming=StringTrimming.EllipsisWord;
                while(true)
                {
                    using(var font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
                    {
                        var bounds=g.MeasureString(text,font,new SizeF(box.Width,10000),style);
                        if(size<=12 || bounds.Height<=box.Height && bounds.Width<=box.Width+1)
                        {
                            g.DrawString(text,font,brush,box,style);
                            break;
                        }
                        size*=.92f;
                    }
                }
            }
        }

        private void PaintOrbit(Graphics g,double t,bool front)
        {
            using(var pen=new Pen(Color.FromArgb(126,light),1.1f))
            using(var spark=new SolidBrush(light))
            {
                if(front)
                {
                    g.DrawEllipse(pen,-244,-244,488,488);
                    for(int i=0;i<120;i++)
                    {
                        double a=i*Math.PI/60+.042*t;
                        float x=(float)Math.Cos(a),y=(float)Math.Sin(a),end=i%10==0?271:259;
                        g.DrawLine(pen,253*x,253*y,end*x,end*y);
                    }
                    pen.Color=light;pen.Width=3;
                    g.DrawArc(pen,-265,-265,530,530,(float)t*9-86,50);
                    g.DrawArc(pen,-265,-265,530,530,99-(float)t*10,24);
                }
                var state=g.Save();
                g.RotateTransform((float)(-26+6*Math.Sin(t*.22)));
                for(int i=0;i<3;i++)
                {
                    int a=328+i*9,b=94+i*7;
                    pen.Color=Color.FromArgb(i==0?217:76,light);
                    pen.Width=i==0?1.9f:1;
                    g.DrawArc(pen,-a,-b,2*a,2*b,front?0:180,180);
                    double angle=t*(.53+i*.07)+i*2.1;
                    if((Math.Sin(angle)>=0)!=front)continue;
                    float x=(float)Math.Cos(angle)*a, y=(float)Math.Sin(angle)*b;
                    for(int j=14;j>=2;j-=3)
                    {
                        spark.Color=Color.FromArgb(j==2?255:26,j==2?Color.White:light);
                        g.FillEllipse(spark,x-j,y-j,j*2,j*2);
                    }
                }
                g.Restore(state);
            }
        }

        // A rotating field with real depth remains available when a story has no usable image.
        private void PaintGlobe(Graphics g,double t,float opacity)
        {
            using(var pen=new Pen(light))
            using(var dot=new SolidBrush(Color.FromArgb((int)(255*opacity),Color.White)))
            {
                var ring=new PointF[65];
                for(int j=-12;j<=12;j++)
                {
                    double v=j*.118;
                    for(int i=0;i<ring.Length;i++)
                    {
                        double a=i*Math.PI/32+t*.29, d=221+11*Math.Sin(a*4+seed+v*8+t*.73);
                        double x=Math.Cos(a)*Math.Cos(v)*d,z=Math.Sin(a)*Math.Cos(v)*d;
                        double y=Math.Sin(v)*d;
                        var p=new PointF((float)(x*.94-y*.34),(float)((x*.34+y*.94)*.85+z*.52));
                        ring[i]=p;
                        if(i%4==0 && z>0)g.FillEllipse(dot,p.X-1,p.Y-1,2,2);
                    }
                    pen.Color=Color.FromArgb((int)(opacity*126),light);
                    g.DrawLines(pen,ring);
                }
            }
        }
    }
}
