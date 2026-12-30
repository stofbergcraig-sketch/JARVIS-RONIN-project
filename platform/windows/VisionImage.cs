using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using Hermes.Core;

namespace Hermes.Platform
{
    internal static class VisionImage
    {
        internal const int MaximumEdge = 1600;
        internal const int MaximumSourcePixels = 25000000;

        internal static byte[] Encode(Bitmap source)
        {
            if (source == null) throw new ArgumentNullException("source");
            using (var frame = Resize(source, MaximumEdge))
            using (var stream = new MemoryStream())
            {
                frame.Save(stream, ImageFormat.Png);
                if (stream.Length <= GemmaConversationProvider.MaxImageBytes) return stream.ToArray();
                stream.SetLength(0);
                frame.Save(stream, ImageFormat.Jpeg);
                if (stream.Length <= GemmaConversationProvider.MaxImageBytes) return stream.ToArray();
                throw new InvalidDataException("The image is too large. Choose a smaller image or screenshot area.");
            }
        }

        internal static Bitmap Resize(Image source, int maxEdge)
        {
            double scale = Math.Min(1, maxEdge / (double)Math.Max(source.Width, source.Height));
            int width = Math.Max(1, (int)Math.Round(source.Width * scale));
            int height = Math.Max(1, (int)Math.Round(source.Height * scale));
            var destination = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            try
            {
                using (var graphics = Graphics.FromImage(destination))
                {
                    graphics.Clear(Color.FromArgb(20, 20, 20));
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                }
                return destination;
            }
            catch { destination.Dispose(); throw; }
        }
    }
}
