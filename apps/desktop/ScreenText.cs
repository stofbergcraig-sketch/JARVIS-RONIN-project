using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Platform;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Hermes.Desktop
{
    internal static class ScreenText
    {
        // Windows' installed language pack only. Never post this to a model or
        // feed the recognised text to the command parser.
        internal static async Task<string[]> Lines(Bitmap bitmap,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var reader=OcrEngine.TryCreateFromUserProfileLanguages();
            if (reader==null || bitmap.Width>OcrEngine.MaxImageDimension ||
                bitmap.Height>OcrEngine.MaxImageDimension) return new string[0];
            using (var raster=new InMemoryRandomAccessStream())
            {
                using(var data=new MemoryStream())
                using(var writer=new DataWriter(raster))
                {
                    bitmap.Save(data,ImageFormat.Png);
                    byte[] bytes=data.ToArray();
                    try
                    {
                        writer.WriteBytes(bytes);
                        if (await WinRtOperation.WaitAsync(writer.StoreAsync(),token,2500).ConfigureAwait(false)!=bytes.Length)
                            throw new IOException();
                        writer.DetachStream();
                    }
                    finally
                    {
                        Array.Clear(bytes,0,bytes.Length);
                        Array.Clear(data.GetBuffer(),0,(int)data.Length);
                    }
                }
                raster.Seek(0);
                var decoder=await WinRtOperation.WaitAsync(BitmapDecoder.CreateAsync(raster),token,2500).ConfigureAwait(false);
                using(var image=await WinRtOperation.WaitAsync(decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8,BitmapAlphaMode.Ignore),token,2500).ConfigureAwait(false))
                {
                    var found=await WinRtOperation.WaitAsync(reader.RecognizeAsync(image),token,4500).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (found.Lines.Count>150) return new string[0];
                    return found.Lines.Select(x=>x.Text.Trim()).Where(x=>x.Length>0).ToArray();
                }
            }
        }

        internal static string JustError(IList<string> lines)
        {
            if (lines.Any(ScreenGuideTarget.Private)) return null;
            var matches=lines.Where(ScreenGuideTarget.ErrorText).Take(2).ToList();
            return matches.Count==1 ? "Selected message  ·  "+matches[0] : null;
        }

        // Only on a deliberate 'Read this error' rectangle. Never take a
        // screenshot on hover, on a point, or when two errors could match.
        internal static async Task<string> ReadError(ScreenGuideTarget target, CancellationToken token)
        {
            if (target.Ambiguous || target.Scope.Width<12 || target.Scope.Height<12) return null;
            using(var crop=ScreenshotSelection.ReadCheckedArea(target,token))
            {
                if (crop==null) return null;
                var text=JustError(await Lines(crop,token).ConfigureAwait(false));
                return text!=null && target.SameVisibleArea()?text:null;
            }
        }
    }
}
