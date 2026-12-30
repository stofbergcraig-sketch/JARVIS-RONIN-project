using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Hermes.Desktop
{
    internal static class RoninEmblem
    {
        private static readonly Lazy<Bitmap> original = new Lazy<Bitmap>(() => {
            using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ronin.Wings.png"))
            using (var image = new Bitmap(data)) return new Bitmap(image);
        });
        internal static Bitmap Wings { get { return original.Value; } }
        private static readonly int[] Sizes = {16,20,24,32,40,48,64,96,128,256};
        // Resampling the same wing for each palette used to block the UI
        // thread. Keep one immutable set of source pixels (~404 KiB), never
        // a live Icon, HICON or GDI drawing surface shared between windows.
        private static readonly Lazy<int[][]> frames = new Lazy<int[][]>(()=>Scale(Wings));
        internal static Icon Create(Color tint)
        {
            using (var data=new MemoryStream(Encode(frames.Value,tint),false))
                return new Icon(data,32,32);
        }

        // A 32-bit DIB per size preserves the metal edges at fractional scale.
        internal static byte[] Encode(Bitmap wings, Color tint)
        {
            return Encode(Scale(wings),tint);
        }

        private static byte[] Encode(int[][] pixels,Color tint)
        {
            int lengthTotal = 6 + Sizes.Length*16;
            foreach (int size in Sizes) lengthTotal += 40 + size*(size*4+(size+31)/32*4);
            var bytes = new byte[lengthTotal];
            using (var data = new MemoryStream(bytes,true))
            using (var writer = new System.IO.BinaryWriter(data))
            {
                writer.Write((short)0);
                writer.Write((short)1);
                writer.Write((short)Sizes.Length);
                int offset = 6 + Sizes.Length * 16;
                foreach (int size in Sizes)
                {
                    int length = 40 + size * (size * 4 + (size + 31) / 32 * 4);
                    writer.Write(unchecked((byte)size));
                    writer.Write(unchecked((byte)size));
                    writer.Write((short)0);
                    writer.Write((short)1);
                    writer.Write((short)32);
                    writer.Write(length);
                    writer.Write(offset);
                    offset += length;
                }
                for(int i=0;i<Sizes.Length;i++) WriteFrame(writer,pixels[i],Sizes[i],tint);
                return bytes;
            }
        }


        private static int Highlight(int original, float level)
        {
            return (int)Math.Min(255, Math.Max(0, level<1 ? original*level : original+(255-original)*(level-1)));
        }

        private static int[][] Scale(Bitmap wings)
        {
            return Array.ConvertAll(Sizes,size=>ScaleFrame(wings,size));
        }

        private static int[] ScaleFrame(Bitmap wings, int size)
        {
            using (var bitmap = new Bitmap(size,size))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.CompositingQuality=CompositingQuality.HighQuality;
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    float w=size<=32 ? size : size*.97f;
                    float h=w*wings.Height/wings.Width;
                    g.DrawImage(wings,(size-w)/2,(size-h)/2,w,h);
                }
                var pixels = new int[size*size];
                var bits=bitmap.LockBits(new Rectangle(0,0,size,size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try
                {
                    for(int y=0;y<size;y++)
                        Marshal.Copy(IntPtr.Add(bits.Scan0,(size-y-1)*bits.Stride),pixels,y*size,size);
                }
                finally { bitmap.UnlockBits(bits); }
                return pixels;
            }
        }

        private static void WriteFrame(BinaryWriter writer, int[] pixels, int size, Color tint)
        {
                writer.Write(40);
                writer.Write(size);
                writer.Write(2 * size);
                writer.Write((short)1);
                writer.Write((short)32);
                writer.Write(new byte[24]);
                int stride = (size + 31) / 32 * 4;
                byte[] mask = new byte[stride * size];
                for (int y = 0; y < size; ++y)
                    for (int x = 0; x < size; ++x)
                    {
                        var pixel = Color.FromArgb(pixels[y*size+x]);
                        // Small Windows icons lose brightness at the diagonals.
                        int alpha=Math.Min(255,(int)(pixel.A*(size<=24?1.62:size<=48?1.27:1)));
                        if(alpha<11)
                        {
                            writer.Write(0);
                            mask[y*stride+x/8] |= (byte)(128 >> (x%8));
                            continue;
                        }
                        Color c=pixel;
                        if (!tint.IsEmpty)
                        {
                            float v=Math.Min(1.78f,(pixel.R+pixel.G*.3f)/202f+(size<=24?.15f:0));
                            c=Color.FromArgb(Highlight(tint.R,v),Highlight(tint.G,v),Highlight(tint.B,v));
                        }
                        else if (size<=48)
                            c=Color.FromArgb(Math.Min(255,pixel.R+46),Math.Min(255,pixel.G+27),Math.Min(255,pixel.B+8));
                        writer.Write(Color.FromArgb(alpha,c).ToArgb());
                    }
                writer.Write(mask);
        }
    }
}
