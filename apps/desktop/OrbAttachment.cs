using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed class OrbAttachment : IDisposable
    {
        private const int MaxTextBytes = 65536;
        private const int MaxImageBytes = 12 * 1024 * 1024;
        private const int MaxDocumentBytes = 24 * 1024 * 1024;
        private const int MaxImagePixels = 16000000;
        private const int MaxImageSide = 8192;
        private const int ThumbnailSize = 80;

        internal readonly string Name;
        internal readonly string Pathname;
        internal readonly string Body;
        internal readonly Bitmap Photo;
        internal readonly string Coverage;

        private OrbAttachment(string name, string pathname, string body, Bitmap photo, string coverage = null)
        {
            Name = name;
            Pathname = pathname;
            Body = body;
            Photo = photo;
            Coverage = coverage;
        }

        internal static OrbAttachment Read(string path, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a local file.");
            string extension = Path.GetExtension(path).ToLowerInvariant();
            token.ThrowIfCancellationRequested();
            bool image, document, metadataOnly = false;
            switch (extension)
            {
                case ".png": case ".jpg": case ".jpeg": case ".bmp": image = true; document = false; break;
                case ".tsv": case ".srt": case ".vtt": case ".xml": case ".yaml": case ".yml": case ".html":
                case ".css": case ".toml": case ".ini": case ".py": case ".cs": case ".js": case ".ts":
                case ".cpp": case ".java": case ".sql": case ".ps1": case ".svg": case ".jsonl":
                case ".txt": case ".md": case ".csv": case ".log": case ".json": image = document = false; break;
                case ".docx": case ".pdf": case ".xlsx": case ".pptx": image = false; document = true; break;
                default: image = document = false; metadataOnly = true; break;
            }
            string name = Path.GetFileName(path);
            using (var pinned = new LocalPaths(path, false))
            using (var stream = new FileStream(pinned.Pathname, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int limit = document ? MaxDocumentBytes : image ? MaxImageBytes : MaxTextBytes;
                long length = stream.Length;
                if (metadataOnly || length < 1 || length > limit)
                {
                    // Keep a reference only. Never launch, unpack or send arbitrary binary content.
                    string reason = length == 0 ? "It’s empty." : metadataOnly ?
                        "I can keep a reference, but can’t read this format." : "It’s over the reading limit of " +
                        (document ? "24 MB." : image ? "12 MB." : "64 KB.");
                    return new OrbAttachment(name, pinned.Pathname, null, null,
                        "File details only (" + length.ToString("N0") + " bytes). " + reason);
                }
                if (document)
                {
                    string coverage;
                    string body = extension == ".docx" ? OrbDocumentText.Word(stream, token, out coverage) :
                        extension == ".pdf" ? OrbDocumentText.Pdf(pinned.Pathname, token, out coverage) :
                        OrbDocumentText.OfficeExcerpt(stream, extension == ".xlsx", token, out coverage);
                    return new OrbAttachment(name, pinned.Pathname, body, null, coverage);
                }
                var data = new byte[(int)length];
                int count = 0;
                while (count < data.Length)
                {
                    token.ThrowIfCancellationRequested();
                    int read = stream.Read(data, count, data.Length - count);
                    if (read == 0) throw new IOException("The file ended early.");
                    count += read;
                }
                if (!image) return new OrbAttachment(name, pinned.Pathname, DecodeText(data), null);
                if (!WithinRasterBounds(ReadImageSize(data))) throw new InvalidDataException("Choose a PNG, JPEG or BMP up to 16 megapixels.");
                using (var bytes = new MemoryStream(data, writable: false))
                    using (var source = Image.FromStream(bytes, false, true))
                    return CopyPhoto(source, name, pinned.Pathname);
            }
        }

        internal static OrbAttachment CopyPhoto(Image source, string name, string pathname = null)
        {
            if (!WithinRasterBounds(source.Size)) throw new InvalidDataException("Choose an image up to 16 megapixels.");
            // Keep only a decoded RGB image and bound its size before handing it to the provider.
            return new OrbAttachment(name, pathname, null, Scale(source, 1024));
        }

        internal Bitmap Thumbnail()
        {
            if (Photo != null) return Scale(Photo, ThumbnailSize);
            var icon = new Bitmap(ThumbnailSize, ThumbnailSize);
            using (var graphics = Graphics.FromImage(icon))
            using (var pen = new Pen(HermesTheme.Amber, 3))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.DrawPolygon(pen, new[] { new Point(22, 10), new Point(46, 10), new Point(59, 23),
                    new Point(59, 70), new Point(22, 70) });
                graphics.DrawLines(pen, new[] { new Point(46, 10), new Point(46, 23), new Point(59, 23) });
                graphics.DrawLine(pen, 29, 37, 52, 37);
                graphics.DrawLine(pen, 29, 46, 52, 46);
                graphics.DrawLine(pen, 29, 55, 46, 55);
            }
            return icon;
        }

        internal static Bitmap Scale(Image source, int maxSide)
        {
            float scale = Math.Min(1f, (float)maxSide / Math.Max(source.Width, source.Height));
            var bitmap = new Bitmap(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)),
                System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.Clear(Color.White);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(source, 0, 0, bitmap.Width, bitmap.Height);
                }
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }

        internal static string Excerpt(string text, int maximum)
        {
            if (text.Length <= maximum) return text;
            int boundary = text.LastIndexOfAny(new[] { ' ', '\n', '\t' }, maximum - 1);
            return text.Substring(0, boundary > maximum / 2 ? boundary : maximum).TrimEnd();
        }

        private static string DecodeText(byte[] bytes)
        {
            string text;
            if (bytes.Length >= 2 && bytes[0] == 255 && bytes[1] == 254)
                text = new UnicodeEncoding(false, false, true).GetString(bytes, 2, bytes.Length - 2);
            else if (bytes.Length >= 2 && bytes[0] == 254 && bytes[1] == 255)
                text = new UnicodeEncoding(true, false, true).GetString(bytes, 2, bytes.Length - 2);
            else
                text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            text = text.Trim();
            if (text.Length == 0 || Regex.IsMatch(text, @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]"))
                throw new InvalidDataException("Choose a plain-text file with readable content.");
            return text;
        }

        private static bool WithinRasterBounds(Size size)
        {
            return size.Width > 0 && size.Height > 0 && size.Width <= MaxImageSide && size.Height <= MaxImageSide &&
                (long)size.Width * size.Height <= MaxImagePixels;
        }

        internal static Size ReadImageSize(byte[] bytes)
        {
            if (bytes.Length >= 54 && bytes[0] == 'B' && bytes[1] == 'M' &&
                BitConverter.ToInt32(bytes, 14) == 40 && BitConverter.ToInt32(bytes, 30) == 0)
                return new Size(BitConverter.ToInt32(bytes, 18), BitConverter.ToInt32(bytes, 22));
            if (bytes.Length >= 24 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71 &&
                bytes[4] == 13 && bytes[5] == 10 && bytes[6] == 26 && bytes[7] == 10 &&
                bytes[12] == 73 && bytes[13] == 72 && bytes[14] == 68 && bytes[15] == 82)
                return new Size(ReadBigEndian(bytes, 16, 4), ReadBigEndian(bytes, 20, 4));
            if (bytes.Length < 4 || bytes[0] != 255 || bytes[1] != 216) return Size.Empty;
            int position = 2;
            while (position < bytes.Length && bytes[position++] == 255)
            {
                while (position < bytes.Length && bytes[position] == 255) position++;
                if (position + 3 > bytes.Length) break;
                int marker = bytes[position++];
                if (marker == 218 || marker == 217) break;
                int length = ReadBigEndian(bytes, position, 2);
                if (length < 2 || length > bytes.Length - position) break;
                if ((marker == 192 || marker == 193 || marker == 194 || marker == 195 ||
                    marker == 197 || marker == 198 || marker == 199 || marker == 201 ||
                    marker == 202 || marker == 203 || marker == 205 || marker == 206 || marker == 207) && length >= 7)
                    return new Size(ReadBigEndian(bytes, position + 5, 2), ReadBigEndian(bytes, position + 3, 2));
                position += length;
            }
            return Size.Empty;
        }

        private static int ReadBigEndian(byte[] bytes, int start, int count)
        {
            int value = 0;
            for (int i = start; i < start + count; i++) value = (value << 8) | bytes[i];
            return value;
        }

        public void Dispose() { if (Photo != null) Photo.Dispose(); }
    }
}
