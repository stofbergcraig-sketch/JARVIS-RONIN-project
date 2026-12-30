using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Hermes.Storage;

namespace Hermes.Desktop
{
    // A small transparent layer for an armillary sphere. Each sampled centreline
    // carries depth. At a crossing the closest section hides the tube behind it.
    internal sealed class GoldBands : IDisposable
    {
        private OrbSculpture sculpture;
        private Bitmap layer;
        private int[] pixels;
        private float[] depths;
        private int side, raster;
        private const double Tau = Math.PI * 2;
        private static readonly float[] Profile = BuildProfile();
        // Average the narrow specular stripes over a pixel footprint. Without
        // this, a stripe thinner than one pixel flickers as the ring turns.
        private static readonly float[][] Profiles = FilterProfiles();

        private static float[][] FilterProfiles()
        {
            var result = new float[33][];
            for (int w = 0; w < result.Length; w++)
            {
                var row = result[w] = new float[256];
                double footprint = 127.5 / Math.Max(1, w * .25);
                for (int i = 0; i < row.Length; i++)
                    for (int sample = 0; sample < 8; sample++)
                    {
                        int index = (int)Math.Round(i + footprint * ((sample + .5) / 8 - .5));
                        row[i] += Profile[Math.Max(0, Math.Min(255, index))] / 8;
                    }
            }
            return result;
        }
        private static readonly int[] Gold = Spectrum(0x200c03,0x5a2605,0xbb5b0e,0xfb9c2a,0xffca5a,0xffe39c,0xfffbdd);
        private static readonly int[] Amber = Spectrum(0x241401,0x603805,0xc67b13,0xffb845,0xffd57b,0xffefc4,0xffffea);
        private static readonly int[] Galaxy = Spectrum(0x100429,0x260a5c,0x5623b7,0x9350fc,0xd08aff,0xf1bbff,0xffefff);
        private static readonly int[] Blue = Spectrum(0x020d23,0x022b64,0x0267c8,0x079fee,0x3adfff,0xabf8ff,0xf1ffff);
        private static readonly int[] Tide = Spectrum(0x021421,0x053948,0x057e8b,0x13cabc,0x7afede,0xc3ffdf,0xf9fff1);
        private static readonly int[] Ember = Spectrum(0x28030b,0x700920,0xcd1821,0xff391d,0xff8250,0xffbea0,0xfff5e7);
        private static readonly int[] Rose = Spectrum(0x330526,0x770b57,0xd91886,0xff4fa1,0xff93c8,0xffceee,0xfff8fd);
        private static readonly int[] Ice = Spectrum(0x030834,0x102487,0x204cde,0x469bff,0x80deff,0xc0faff,0xfaffff);
        private static readonly int[] Jade = Spectrum(0x051e14,0x055933,0x0ea650,0x58dc68,0xb4f68a,0xffec99,0xffffef);
        private int[] metal = Gold;
        private readonly int[] glassTint = new int[769];
        private int[] tint = Gold;
        private OrbDesign design, palette;
        private long lastMood = -1;

        // Only blend the lookup table during a colour transition. No per-pixel colour transforms.
        internal void SetMaterial(OrbDesign next, float calm, float playful, float angry, float curious = 0, float excited = 0, OrbDesign? colour = null)
        {
            int c = (int)(calm * 64 + .5f), p = (int)(playful * 64 + .5f), a = (int)(angry * 64 + .5f);
            int u = (int)(curious * 64 + .5f), r = (int)(excited * 64 + .5f);
            long key = c + (p << 7) + (a << 14) + (u << 21) + ((long)r << 28);
            OrbDesign selected = colour ?? HermesTheme.DefaultColour(next);
            if (design == next && palette == selected && key == lastMood) return;
            palette = selected;
            design = next;
            lastMood = key;
            metal = palette == OrbDesign.Galaxy ? Galaxy : palette == OrbDesign.Jarvis ? Blue :
                palette == OrbDesign.Aurora ? Tide : palette == OrbDesign.Classic ? Amber : Gold;
            if (key == 0) { tint = metal; return; }
            var cool = palette == OrbDesign.Aurora ? Galaxy : Tide;
            tint = glassTint;
            int n = Math.Max(0, 64-c-p-a-u-r);
            for (int i = 0; i < tint.Length; i++)
            {
                int value = 0;
                for (int j = 0; j < 24; j += 8)
                {
                    int v = ((metal[i] >> j) & 255) * n + ((cool[i] >> j) & 255) * c +
                        ((Rose[i] >> j) & 255) * p + ((Ember[i] >> j) & 255) * a +
                        ((Ice[i] >> j) & 255) * u + ((Jade[i] >> j) & 255) * r;
                    value |= Math.Min(255, v >> 6) << j;
                }
                tint[i] = value;
            }
        }
        internal Color InnerLight { get { return Color.FromArgb(255, Color.FromArgb(tint[440])); } }
        private const int BandCount = 3;
        private readonly PointF[] flares = new PointF[BandCount * 3];
        private readonly float[] weights = new float[BandCount * 3];

        private static float[] BuildProfile()
        {
            var result = new float[256];
            for (int i = 0; i < result.Length; i++)
            {
                double u = i / 127.5 - 1;
                result[i] = (float)(.19 + .33 * (1 - u * u)
                    + .90 * Math.Exp(-98 * (u + .42) * (u + .42))
                    + .55 * Math.Exp(-185 * (u - .76) * (u - .76))
                    - .32 * Math.Exp(-34 * (u - .3) * (u - .3)));
            }
            return result;
        }

        private static int[] Spectrum(params int[] tones)
        {
            Color[] stops = Array.ConvertAll(tones, x => Color.FromArgb(x));
            var result = new int[769];
            for (int i=0;i<result.Length;i++)
            {
                int s=Math.Min(i/128,stops.Length-2), b=i-s*128, a=128-b;
                Color x=stops[s], y=stops[s+1];
                result[i]=((x.R*a+y.R*b)/128 << 16) | ((x.G*a+y.G*b)/128 << 8) | ((x.B*a+y.B*b)/128);
            }
            return result;
        }

        // The polished surface stays in world light while the coloured glass
        // inside turns. Cache the normals, rim caustic and softbox reflection.
        private struct GlassPoint
        {
            internal int Index, Alpha;
            internal float U, V, Body, Shine, Z;
        }
        private GlassPoint[] glass;
        private int glassCount;

        private void BuildGlass(float radius)
        {
            int extent=(int)Math.Ceiling(radius+1);
            glass=new GlassPoint[4*extent*extent];
            glassCount=0;
            for(int j=-extent;j<extent;j++)
            for(int i=-extent;i<extent;i++)
            {
                double x=(i+.5)/radius, y=(j+.5)/radius;
                double r2=x*x+y*y, r=Math.Sqrt(r2);
                double coverage=Math.Min(1,.5+radius*(1-r));
                if(coverage<=0) continue;
                double z=Math.Sqrt(Math.Max(0,1-r2));
                double key=Math.Max(0,-.45*x-.67*y+.59*z);
                double pool=Math.Max(0,.30*x+.79*y+.53*z);
                double rim=Math.Exp(-1050*(r-.966)*(r-.966));
                double caustic=Math.Exp(-140*(r-.79)*(r-.79))*Math.Pow(pool,6);
                double reflection=(x+.36)*(x+.36)*16+(y+.52-.47*(x+.36))*(y+.52-.47*(x+.36))*57;
                double glint=(x+.42)*(x+.42)+(y+.54)*(y+.54);
                double shine=.61*Math.Exp(-reflection)+1.85*Math.Exp(-glint*310)
                    +.38*Math.Pow(key,19)+.91*caustic+rim*(.39+.49*Math.Abs(x+y));
                double arc=y+.80-.46*x*x;
                shine+=.64*Math.Exp(-arc*arc*1850-7*(x+.12)*(x+.12));
                double body=.02+.12*z+.33*Math.Pow(pool,4)+.14*(1-z);
                // Bend the ribbon near the silhouette as it passes through the lens.
                double bend=1.96*(1-z);
                double c=Math.Cos(bend), s=Math.Sin(bend);
                glass[glassCount++]=new GlassPoint {
                    Index=(raster/2+j)*raster+raster/2+i, Alpha=(int)(255*coverage)<<24,
                    U=(float)(x*c+y*s), V=(float)(y*c-x*s), Z=(float)z,
                    Body=(float)body, Shine=(float)shine
                };
            }
        }

        internal float Gather, Warmth, Focus, Assembly = 1;
        internal double Flow;

        private void Marble(double time, Quaternion orientation, float energy, float radius)
        {
            // Match the host's wrap at one revolution. Use the rotated axis so
            // equivalent quaternions q and -q produce the same view.
            var axis=Vector3.Transform(Vector3.UnitZ,orientation);
            time += Flow;
            double turn=time-.29*Math.Sin(time)+.45*axis.X;
            float c=(float)Math.Cos(turn), s=(float)Math.Sin(turn);
            float drift=.16f*(float)Math.Sin(2*time)-.12f*axis.Y;
            float dropX = .38f * (float)Math.Sin(time * 2);
            float dropY = .52f * (float)Math.Cos(time);
            float poolX = .43f * (float)Math.Cos(time * 2 + .7);
            dropX *= 1 - .64f * Gather;
            dropY *= 1 - .54f * Gather;
            poolX *= 1 - .64f * Gather;
            float luminosity = 1 - .17f * Warmth;
            for(int i=0;i<glassCount;i++)
            {
                var p=glass[i];
                float x=p.U*c+p.V*s, y=p.V*c-p.U*s;
                // Two warm pools stretch and merge into the refracted ribbon.
                float dx=x-dropX, dy=y-dropY, px=x-poolX, py=y+.62f*dropY;
                float melt=1/(1+dx*dx*25+dy*dy*16)+.82f/(1+px*px*19+py*py*24);
                float wave=y+.45f*x-.97f*x*x*x+(drift+.135f*melt)*p.Z;
                float strand=wave-.16f*x*x+.08f;
                float thread=wave+.18f-.38f*x*x;
                float ribbon=.44f/(1+wave*wave*56)+.63f/(1+strand*strand*1960)
                    +.51f/(1+thread*thread*3700)+.28f/(1+(wave-.12f)*(wave-.12f)*1180);
                float level=p.Body+p.Shine+(.26f*melt*melt+ribbon)*p.Z*(.9f+.54f*energy)+.14f*energy*p.Z;
                pixels[p.Index]=p.Alpha|tint[Math.Min(768,(int)(level*600*luminosity))];
                if (depths != null) depths[p.Index]=side+radius*p.Z;
            }
        }

        // The marble sits at the focus. Parameterise the travelling light by
        // mean anomaly so it sweeps faster near the marble and slows farther out.
        internal static double EccentricAngle(double mean, double eccentricity)
        {
            double t = mean;
            for (int i = 0; i < 2; i++)
                t -= (t - eccentricity * Math.Sin(t) - mean) / (1 - eccentricity * Math.Cos(t));
            return t;
        }

        internal void Paint(Graphics g, float scale, double time, Quaternion orientation, float energy)
        {
            // Quantise buffer sizes during resize. Never allocate per moving point.
            // Limit only the shaded raster. The surrounding filaments and
            // highlight flares still draw at the full display resolution.
            int size = Math.Max(160, Math.Min(384, 32 * (int)Math.Ceiling(scale*212/32)));
            // Only the three metallic rings need per-pixel depth testing. All
            // other shells are vector layers. Keep two transparent pixels
            // around their glass disc for the resampling filter.
            bool bands = design < OrbDesign.Jarvis;
            int extent = bands ? size : 2*((int)Math.Ceiling(34*size/212f)+2);
            if (size != side || extent != raster)
            {
                Dispose();
                layer = new Bitmap(extent,extent,PixelFormat.Format32bppArgb);
                raster=extent;
                side=size;
                pixels=new int[raster*raster];
                if (bands) depths=new float[pixels.Length];
                BuildGlass(34*side/212f);
            }
            // Without rings every covered pixel is replaced by Marble and
            // uncovered pixels stay transparent for the life of the surface.
            if (bands)
            {
                Array.Clear(pixels,0,pixels.Length);
                Array.Clear(depths,0,depths.Length);
            }
            float m=side/212f;
            Marble(time,orientation,energy,34*m);
            // Keep clear lanes at the back. A partial camera tilt leaves the
            // bands legible even when the inner shell is swept edge-on.
            // Scaling the full transparent square costs more than drawing
            // the metal on a large display. Always include the whole marble,
            // even when all the rings are only partly assembled at boot.
            float half = side * .5f;
            float left = half - 34 * m, right = half + 34 * m;
            float top = left, bottom = right;
            for(int k=0;bands && k<BandCount;k++)
            {
                double phase = time + k * Tau / BandCount;
                float eccentricity = .054f + .012f*k;
                float minor = (float)Math.Sqrt(1 - eccentricity * eccentricity);
                float radius = (93 - 8*k) * m / (1 + .5f * eccentricity);
                float incline = (float)(.857 + .087*Math.Sin(phase*(k+1)) + .04*Math.Cos(phase));
                float azimuth = (float)(-.77 + k*Math.PI/BandCount + .135*Math.Sin(phase*2) + time);
                azimuth += (1 - k) * .49f * Focus;
                float arc = Math.Max(0, Math.Min(1, Assembly * 1.6f - .30f * k));
                var lean = Quaternion.Slerp(Quaternion.Identity, orientation, .33f + .07f*k);
                var basis = Matrix4x4.CreateRotationX(incline) * Matrix4x4.CreateRotationZ(azimuth)
                    * Matrix4x4.CreateFromQuaternion(lean);
                float width = Math.Max(1.38f, (2.65f-.20f*k)*m);
                int steps=side<=224?80:128;
                var last=Vector3.Zero;
                float previous=0;
                // Follow all three highlights continuously. Picking just the
                // brightest sample made the glow jump between sides.
                for (int j=0;j<3;j++)
                {
                    double t=EccentricAngle((Tau*j-2*phase)/3,eccentricity);
                    var p=Vector3.TransformNormal(new Vector3((float)Math.Cos(t)-eccentricity,minor*(float)Math.Sin(t),0),basis);
                    float r=radius*(1+.073f*p.Z)/m;
                    flares[k*3+j]=new PointF(p.X*r,p.Y*r);
                    weights[k*3+j]=arc*Math.Max(0,Math.Min(1,p.Z*2))*(.68f-.28f*p.Y);
                }
                for(int j=0;j<=steps;j++)
                {
                    double t=Tau*j/steps;
                    double sin = Math.Sin(t);
                    var p=Vector3.TransformNormal(new Vector3((float)Math.Cos(t)-eccentricity,minor*(float)sin,0),basis);
                    double mean=t-eccentricity*sin;
                    float key = (float)(.5+.5*Math.Cos(3*mean+phase*2));
                    float shine = key*key; shine *= shine; shine *= shine;
                    float light = (.56f+.20f*p.Z-.23f*p.Y+.24f*key+1.05f*shine) * (.96f+.26f*energy);
                    float perspective = 1+.073f*p.Z;
                    var v=new Vector3(p.X*radius*perspective+side*.5f,p.Y*radius*perspective+side*.5f,p.Z*radius);
                    if (j <= steps * arc)
                    {
                        left = Math.Min(left, v.X);
                        right = Math.Max(right, v.X);
                        top = Math.Min(top, v.Y);
                        bottom = Math.Max(bottom, v.Y);
                        if (j > 0) Tube(last, v, width, previous, light, m);
                    }
                    last=v;
                    previous=light;
                }
            }
            var data=layer.LockBits(new Rectangle(0,0,raster,raster),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try { Marshal.Copy(pixels,0,data.Scan0,pixels.Length); }
            finally { layer.UnlockBits(data); }
            float widthOfLayer = raster/m;
            // The high-quality filter prefilters thin highlights at small sizes
            // and avoids the slow default GDI+ scaling path at large diameters.
            var previousFilter = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            if (design >= OrbDesign.Eclipse)
            {
                if (sculpture == null) sculpture = new OrbSculpture();
                sculpture.Paint(g, layer, widthOfLayer, design, HermesTheme.ForColour(palette), time, orientation, energy, Assembly, size <= 192);
            }
            else if (bands)
            {
                // Match Tube's widest bounds plus a filter margin. Keep the
                // original pixel spacing and centre through every rotation.
                int margin = (int)Math.Ceiling(2.65f * m * 1.15f) + 4;
                int x = Math.Max(0, (int)left - margin);
                int y = Math.Max(0, (int)top - margin);
                int w = Math.Min(side, (int)Math.Ceiling(right) + margin) - x;
                int h = Math.Min(side, (int)Math.Ceiling(bottom) + margin) - y;
                var bounds = g.Save();
                g.SetClip(new RectangleF((x - half) / m, (y - half) / m, w / m, h / m), CombineMode.Intersect);
                g.DrawImage(layer,-widthOfLayer/2,-widthOfLayer/2,widthOfLayer,widthOfLayer);
                g.Restore(bounds);
            }
            else g.DrawImage(layer,-widthOfLayer/2,-widthOfLayer/2,widthOfLayer,widthOfLayer);
            g.InterpolationMode = previousFilter;
            if (!bands) return;
            using(var gold=new SolidBrush(Color.Transparent))
            {
                for(int k=0;k<flares.Length;k++)
                {
                    if(weights[k]<.02f) continue;
                    var pt=flares[k];
                    for(int i=7;i>=1;i--)
                    {
                        float r=i*1.47f;
                        int alpha=(int)(weights[k]*170/(i*i));
                        gold.Color = Color.FromArgb(alpha, Color.FromArgb(metal[336 + 245/i]));
                        g.FillEllipse(gold,pt.X-r,pt.Y-r,2*r,2*r);
                    }
                }
            }
        }

        private void Tube(Vector3 a, Vector3 b, float width, float start, float end, float m)
        {
            var d=b-a;
            float length=(float)Math.Sqrt(d.X*d.X+d.Y*d.Y);
            if (length<.001f) return;
            float nx=d.X/length, ny=d.Y/length;
            var profile=Profiles[Math.Min(Profiles.Length-1,(int)(width*4+.5f))];
            float pad=width*1.15f+1;
            int x0=Math.Max(0,(int)(Math.Min(a.X,b.X)-pad)), x1=Math.Min(side-1,(int)(Math.Max(a.X,b.X)+pad));
            int y0=Math.Max(0,(int)(Math.Min(a.Y,b.Y)-pad)), y1=Math.Min(side-1,(int)(Math.Max(a.Y,b.Y)+pad));
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                float px=x+.5f-a.X, py=y+.5f-a.Y;
                float u=px*nx+py*ny, v=nx*py-ny*px;
                float t=Math.Max(0,Math.Min(1,u/length));
                float z=a.Z+d.Z*t;
                float w=width*(1+.0016f*z/m);
                float along=u-length*t;
                float dist2=v*v+along*along;
                if(dist2>(w+.6f)*(w+.6f))continue;
                float dist=(float)Math.Sqrt(dist2);
                float depth=z+side-dist-along*along*3;
                int index=y*side+x;
                if(depth<=depths[index]) continue;
                float opacity=Math.Min(1,Math.Max(0,w+.6f-dist));
                float shade=start+(end-start)*t;
                if(z<0)
                {
                    float rx=x-side*.5f, ry=y-side*.5f;
                    float cover=Math.Min(1,Math.Max(0,(4050*m*m-rx*rx-ry*ry)/(990*m*m)));
                    opacity*=1-.29f*cover;
                    shade=Math.Max(shade,.52f);
                }
                int band=Math.Max(0, Math.Min(255, (int)(128+127*v/w)));
                float level=profile[band]*shade+.28f*Math.Max(0,shade-1);
                int tone=metal[Math.Min(768,(int)(level*566))];
                pixels[index]=((int)(opacity*255)<<24)|tone;
                depths[index]=depth;
            }
        }

        public void Dispose() { if(layer!=null) layer.Dispose(); layer=null; glass=null; pixels=null; depths=null; side=raster=0; }
    }
}
