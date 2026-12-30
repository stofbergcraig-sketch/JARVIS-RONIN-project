using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Core;
using Hermes.Platform;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Hermes.Desktop
{
    internal sealed class EngineeringProject
    {
        internal sealed class Item
        {
            internal string Name, Location;
            internal byte[] Photo;
            public override string ToString() { return Name + "   ·   " + Location; }
        }

        internal sealed class Callout
        {
            internal RectangleF Region;
            internal string Label;
            public override string ToString() { return Label; }
        }

        internal const int MaxItems = 60;
        private const int ProjectLimit = 16 * 1024 * 1024;
        private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("HERMES.Forge.1");
        internal readonly List<Item> Items = new List<Item>();
        internal string Notes = "", ModelName = "", DrawingName = "", Unit = "";
        internal EngineeringModel Source;
        internal byte[] Drawing;

        internal static byte[] Picture(string path, bool drawing, CancellationToken token)
        {
            if (!new[] { ".png", ".jpeg", ".jpg", ".bmp" }.Contains(Path.GetExtension(path).ToLowerInvariant()))
                throw new InvalidDataException("Choose a local PNG, JPEG or BMP.");
            using (var input = OrbAttachment.Read(path, token))
            using (var buffer = new MemoryStream())
            {
                if (input.Photo == null) throw new InvalidDataException("Choose a readable image under 12 MB.");
                if (drawing) input.Photo.Save(buffer, ImageFormat.Png);
                else using (var thumbnail = OrbAttachment.Scale(input.Photo, 400)) thumbnail.Save(buffer, ImageFormat.Jpeg);
                return buffer.ToArray();
            }
        }

        internal static Bitmap Decode(byte[] encoded)
        {
            if (encoded == null) return null;
            using (var buffer = new MemoryStream(encoded, false))
            using (var decoded = Image.FromStream(buffer, false, true))
            {
                if (decoded.Width > 1024 || decoded.Height > 1024) throw new InvalidDataException("Invalid project image.");
                return new Bitmap(decoded);
            }
        }

        internal static async Task<List<Callout>> ReadCallouts(byte[] bytes, CancellationToken token)
        {
            var reader = OcrEngine.TryCreateFromUserProfileLanguages();
            if (reader == null) throw new InvalidDataException("Install a Windows OCR language to read dimensions.");
            var labels = await Scan(reader, bytes, token).ConfigureAwait(false);
            // Short, isolated numerals can lose leading digits at display size.
            // Keep both readings if they disagree and show the original line.
            using (var original = Decode(bytes))
            {
                using (var small = OrbAttachment.Scale(original, Math.Max(360, Math.Max(original.Width, original.Height) / 2)))
                using (var padded = new Bitmap(small.Width + 160, small.Height + 160))
                using (var stream = new MemoryStream())
                {
                    using (var g = Graphics.FromImage(padded))
                    {
                        g.Clear(Color.White);
                        g.DrawImageUnscaled(small, 80, 80);
                    }
                    padded.Save(stream, ImageFormat.Png);
                    float sx = original.Width / (float)small.Width, sy = original.Height / (float)small.Height;
                    var second = await Scan(reader, stream.ToArray(), token).ConfigureAwait(false);
                    foreach (var item in second)
                    {
                        var box = item.Region;
                        item.Region = new RectangleF((box.X - 80) * sx, (box.Y - 80) * sy, box.Width * sx, box.Height * sy);
                        var other = labels.FirstOrDefault(label => label.Region.IntersectsWith(item.Region) && item.Label == label.Label);
                        if (other != null) other.Label += " · two readings agree";
                        else if (labels.Count < 100)
                        {
                            item.Label = "Verify   " + item.Label;
                            labels.Add(item);
                        }
                    }
                }
            }
            return labels;
        }

        private static async Task<List<Callout>> Scan(OcrEngine reader, byte[] bytes, CancellationToken token)
        {
            var labels = new List<Callout>();
            using (var raster = new InMemoryRandomAccessStream())
            {
                using (var writer = new DataWriter(raster))
                {
                    writer.WriteBytes(bytes);
                    uint written = await WinRtOperation.WaitAsync(writer.StoreAsync(), token, 4000).ConfigureAwait(false);
                    if (written != bytes.Length) throw new IOException();
                    writer.DetachStream();
                }
                raster.Seek(0);
                var decoder = await WinRtOperation.WaitAsync(BitmapDecoder.CreateAsync(raster), token, 4000).ConfigureAwait(false);
                using (var image = await WinRtOperation.WaitAsync(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Ignore), token, 4000).ConfigureAwait(false))
                {
                    var result = await WinRtOperation.WaitAsync(reader.RecognizeAsync(image), token, 8000).ConfigureAwait(false);
                    foreach (var line in result.Lines)
                    {
                        if (line.Words.Count == 0) continue;
                        var bounds = line.Words.Select(word => word.BoundingRect)
                            .Select(r => new RectangleF((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height))
                            .Aggregate(RectangleF.Union);
                        var candidates = EngineeringMeasures.Labels(line.Text).ToList();
                        if (candidates.Count == 0 && line.Text.Length <= 120 && line.Text.Any(Char.IsDigit))
                            candidates.Add("Uncertain label   " + line.Text);
                        foreach (string label in candidates)
                        {
                            labels.Add(new Callout { Label = label + "    ·    OCR “" + OrbAttachment.Excerpt(line.Text, 90) + "”", Region = bounds });
                            if (labels.Count >= 100) return labels;
                        }
                    }
                }
            }
            return labels;
        }

        internal byte[] Pack()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Notes);
                writer.Write(ModelName);
                writer.Write(Unit);
                writer.Write(Source == null ? "" : Source.TriangulatedObj());
                writer.Write(DrawingName);
                writer.Write(Drawing == null ? 0 : Drawing.Length);
                if (Drawing != null) writer.Write(Drawing);
                writer.Write(Items.Count);
                foreach (var item in Items)
                {
                    writer.Write(item.Name);
                    writer.Write(item.Location);
                    writer.Write(item.Photo.Length);
                    writer.Write(item.Photo);
                }
                if (stream.Length > ProjectLimit - 4096) throw new InvalidDataException("Project exceeds 16 MB. Remove a photo first.");
                return ProtectedData.Protect(stream.ToArray(), Purpose, DataProtectionScope.CurrentUser);
            }
        }

        internal static EngineeringProject Load(string file, CancellationToken token)
        {
            byte[] encrypted;
            using (var safe = new LocalPaths(file, false))
            using (var input = new FileStream(safe.Pathname, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var read = new BinaryReader(input))
            {
                if (input.Length > ProjectLimit || !String.Equals(Path.GetExtension(file), ".forge", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose a local " + RoninIdentity.Display + " Forge project up to 16 MB.");
                encrypted = read.ReadBytes((int)input.Length);
            }
            var project = new EngineeringProject();
            byte[] bytes = ProtectedData.Unprotect(encrypted, Purpose, DataProtectionScope.CurrentUser);
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                project.Notes = reader.ReadString();
                project.ModelName = reader.ReadString();
                project.Unit = reader.ReadString();
                var mesh = reader.ReadString();
                if (mesh != "") using (var source = new StringReader(mesh)) project.Source = EngineeringModel.ReadObj(source, token);
                project.DrawingName = reader.ReadString();
                project.Drawing = ReadBytes(reader);
                int count = reader.ReadInt32();
                if (count < 0 || count > MaxItems) throw new InvalidDataException("Invalid inventory.");
                for (int i = 0; i < count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    project.Items.Add(new Item { Name = reader.ReadString(), Location = reader.ReadString(), Photo = ReadBytes(reader) });
                }
            }
            return project;
        }

        private static byte[] ReadBytes(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length == 0) return null;
            if (length < 0 || length > 5 * 1024 * 1024) throw new InvalidDataException("Invalid image size.");
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            return bytes;
        }

        internal static void WriteNew(string path, string extension, byte[] bytes)
        {
            if (!String.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase) ||
                path.IndexOf(':', 2) >= 0 || Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException("Choose a new " + extension + " file.");
            using (var folder = new LocalPaths(Path.GetDirectoryName(path), true))
            {
                string final = Path.Combine(folder.Pathname, Path.GetFileName(path));
                if (File.Exists(final)) throw new InvalidDataException("Choose a new name. Originals are never overwritten.");
                string stage = Path.Combine(folder.Pathname, Guid.NewGuid().ToString("N") + ".tmp");
                bool created = false;
                try
                {
                    using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        output.Write(bytes, 0, bytes.Length);
                        output.Flush(true);
                    }
                    File.Move(stage, final);
                    created = false;
                    if (new FileInfo(final).Length != bytes.Length) throw new IOException();
                }
                finally { if (created) File.Delete(stage); }
            }
        }
    }
}
