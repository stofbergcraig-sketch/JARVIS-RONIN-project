using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Hermes.Core;

namespace Hermes.Desktop
{
    // The same orthographic camera draws the preview, dimension sheets and
    // animation. A depth buffer lets the picker invert a visible surface pixel
    // without choosing a vertex on the back of the object.
    internal sealed class StudyFrame
    {
        internal readonly int Width,Height;
        private readonly float[] depths;
        private readonly ushort[] pieces;
        private readonly byte[] tones;
        private readonly int[] argb;
        private Vector3 eye,right,up,centre;
        internal float Scale {get;private set;}
        internal static readonly Color[] Lights=Palette();
        private static Color[] Palette()
        {
            var colours=new Color[256];
            var bases=new[]{Color.FromArgb(229,235,245),Color.FromArgb(255,185,80),Color.FromArgb(244,134,79),
                Color.FromArgb(141,177,200),Color.FromArgb(72,215,205),Color.FromArgb(238,199,135)};
            for(int i=0;i<6;i++)for(int j=0;j<40;j++)
            {
                var c=bases[i];float ratio=.12f+.86f*j/39, shine=Math.Max(0,(j-33)*7);
                colours[1+i*40+j]=Color.FromArgb(Math.Min(255,(int)(c.R*ratio+shine)),Math.Min(255,(int)(c.G*ratio+shine)),Math.Min(255,(int)(c.B*ratio+shine)));
            }
            for(int k=241;k<256;k++)colours[k]=Color.FromArgb(k-235,k-233,k-230);
            colours[0]=Color.FromArgb(8,10,13);
            return colours;
        }
        internal StudyFrame(int width,int height)
        {
            Width=width;Height=height;
            depths=new float[width*height];pieces=new ushort[depths.Length];tones=new byte[depths.Length];argb=new int[depths.Length];
        }
        internal Vector3 Projection(Vector3 point)
        {
            var v=point-centre;
            return new Vector3(Width*.5f+Vector3.Dot(v,right)*Scale,Height*.5f-Vector3.Dot(v,up)*Scale,Vector3.Dot(v,eye));
        }
        internal bool Hit(float fx,float fy,out Vector3 position,out int part)
        {
            int x=(int)fx,y=(int)fy;part=-1;position=Vector3.Zero;
            if(x<0 || y<0 || x>=Width || y>=Height)return false;
            int at=x+y*Width;
            if(pieces[at]==0)return false;
            part=pieces[at]-1;
            position=centre+right*((x+.5f-Width*.5f)/Scale)+up*((Height*.5f-y-.5f)/Scale)+eye*depths[at];
            return true;
        }
        internal void Render(WorkshopStudy model,float yaw,float pitch,float zoom,float separation,int highlight,int second,bool spin,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            float c=(float)Math.Cos(yaw),s=(float)Math.Sin(yaw), cp=(float)Math.Cos(pitch),sp=(float)Math.Sin(pitch);
            right=new Vector3(c,s,0);eye=new Vector3(s*cp,-c*cp,sp);up=Vector3.Cross(eye,right);
            var low=new Vector3(float.MaxValue);var high=new Vector3(float.MinValue);
            foreach(var part in model.Parts)
            {
                low=Vector3.Min(low,part.Low+part.Shift*separation);high=Vector3.Max(high,part.High+part.Shift*separation);
            }
            centre=(low+high)*.5f;
            var size=high-low;
            float xMax=spin?(float)Math.Sqrt(size.X*size.X+size.Y*size.Y):Math.Abs(c)*size.X+Math.Abs(s)*size.Y;
            float yMax=Math.Abs(cp)*size.Z+Math.Abs(sp)*(spin?xMax:Math.Abs(s)*size.X+Math.Abs(c)*size.Y);
            Scale=.86f*zoom*Math.Min(Width/Math.Max(.001f,xMax),Height/Math.Max(.001f,yMax));
            Array.Clear(pieces,0,pieces.Length);
            for(int i=0;i<model.Parts.Length;i++)
            {
                var part=model.Parts[i];
                int colour=i==highlight?4:i==second?5:part.Finish=="brass"?1:part.Finish=="copper"?2:
                    part.Finish=="titanium" || part.Finish=="graphite"?3:0;
                ushort partNumber=(ushort)(i+1);
                var v=new Vector3[part.Points.Length];
                for(int j=0;j<v.Length;j++)v[j]=Projection(part.Points[j]+part.Shift*separation);
                var index=part.Indices;
                for(int f=0;f<index.Length;f+=3)
                {
                    if((f&255)==0)cancel.ThrowIfCancellationRequested();
                    var a=v[index[f]];var b=v[index[f+1]];var d=v[index[f+2]];
                    float area=(b.X-a.X)*(d.Y-a.Y)-(b.Y-a.Y)*(d.X-a.X);
                    if(Math.Abs(area)<.001f)continue;
                    var n=Vector3.Cross(new Vector3((b.X-a.X)/Scale,(b.Y-a.Y)/Scale,b.Z-a.Z),
                        new Vector3((d.X-a.X)/Scale,(d.Y-a.Y)/Scale,d.Z-a.Z));
                    n=Vector3.Normalize(n);
                    if(n.Z<0)n=-n;
                    float diffuse=Math.Max(0,-.38f*n.X-.75f*n.Y+.53f*n.Z);
                    float gloss=Math.Max(0,-.18f*n.X-.44f*n.Y+.88f*n.Z);
                    float band=Math.Max(0,.96f*n.X+.27f*n.Z);
                    float shade=.16f+.59f*diffuse+.23f*(1-n.Z)+.39f*(float)Math.Pow(gloss,14)+.39f*(float)Math.Pow(band,9);
                    if(part.Finish=="graphite" && i!=highlight && i!=second)shade*=.64f;
                    byte tone=(byte)(1+colour*40+Math.Min(39,Math.Max(0,(int)(shade*39))));
                    Triangle(a,b,d,area,tone,partNumber);
                }
            }
        }
        private void Triangle(Vector3 a,Vector3 b,Vector3 c,float area,byte light,ushort part)
        {
            int x0=Math.Max(0,(int)Math.Min(a.X,Math.Min(b.X,c.X)));
            int y0=Math.Max(0,(int)Math.Min(a.Y,Math.Min(b.Y,c.Y)));
            int x1=Math.Min(Width-1,(int)Math.Max(a.X,Math.Max(b.X,c.X)));
            int y1=Math.Min(Height-1,(int)Math.Max(a.Y,Math.Max(b.Y,c.Y)));
            float ux=(c.Y-a.Y)/area,uy=(a.X-c.X)/area,vx=(a.Y-b.Y)/area,vy=(b.X-a.X)/area;
            for(int y=y0;y<=y1;y++)
            {
                float su=uy*(y+.5f-a.Y),sv=vy*(y+.5f-a.Y);
                for(int x=x0;x<=x1;x++)
                {
                    float u=ux*(x+.5f-a.X)+su,v=vx*(x+.5f-a.X)+sv;
                    if(u<-.00001f || v<-.00001f || u+v>1.00001f)continue;
                    float z=a.Z+u*(b.Z-a.Z)+v*(c.Z-a.Z);
                    int pos=y*Width+x;
                    if(pieces[pos]!=0 && z<=depths[pos])continue;
                    depths[pos]=z;pieces[pos]=part;tones[pos]=light;
                }
            }
        }
        private byte Pixel(int i,int x,int y)
        {
            if(pieces[i]==0)
            {
                float dx=(x-Width*.48f)/Width,dy=(y-Height*.48f)/Height;
                return (byte)(241+Math.Max(0,14-(int)(42*(dx*dx+dy*dy))));
            }
            if(x>0 && y>0 && (pieces[i-1]!=pieces[i] || pieces[i-Width]!=pieces[i] ||
                Math.Abs(depths[i-1]-depths[i])*Scale>4 || Math.Abs(depths[i-Width]-depths[i])*Scale>4))
                return (byte)(1+((tones[i]-1)/40)*40+6);
            return tones[i];
        }
        internal void Pixels(byte[] image)
        {
            int i=0;
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++,i++)image[i]=Pixel(i,x,y);
        }
        internal Bitmap Image(bool paper=false)
        {
            var bitmap=new Bitmap(Width,Height,PixelFormat.Format32bppArgb);
            var data=bitmap.LockBits(new Rectangle(0,0,Width,Height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try
            {
                int i=0;
                for(int y=0;y<Height;y++)for(int x=0;x<Width;x++,i++)
                    argb[i]=paper && pieces[i]==0 ? Color.White.ToArgb() : Lights[Pixel(i,x,y)].ToArgb();
                Marshal.Copy(argb,0,data.Scan0,argb.Length);
            }
            finally{bitmap.UnlockBits(data);}
            return bitmap;
        }
    }
}
