using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Hermes.Platform;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Hermes.Desktop
{
    internal static class OrbDocumentText
    {
        private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        private const string StrictWordNamespace = "http://purl.oclc.org/ooxml/wordprocessingml/main";
        private const int MaxMarkup = 2 * 1024 * 1024;
        private const int MaxText = 24000;
        private const uint PdfPageLimit = 8;

        internal static string Word(Stream stream, CancellationToken token, out string coverage)
        {
            var text = new StringBuilder();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            {
                var part = archive.GetEntry("word/document.xml");
                if (part == null || part.Length > MaxMarkup)
                    throw new InvalidDataException("Choose a readable Word document with a smaller main body.");
                try
                {
                    using (var contents = part.Open())
                    using (var xml = XmlReader.Create(contents, new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null,
                        MaxCharactersInDocument = MaxMarkup
                    }))
                    {
                        while (!xml.EOF && text.Length <= MaxText)
                        {
                            token.ThrowIfCancellationRequested();
                            bool isWord = xml.NamespaceURI == WordNamespace || xml.NamespaceURI == StrictWordNamespace;
                            if (isWord && xml.NodeType == XmlNodeType.Element && xml.LocalName == "t")
                            {
                                text.Append(xml.ReadElementContentAsString());
                                continue;
                            }
                            if (isWord && xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "p")
                                text.AppendLine();
                            if (isWord && xml.NodeType == XmlNodeType.Element && (xml.LocalName == "br" || xml.LocalName == "tab"))
                                text.Append(xml.LocalName == "tab" ? '\t' : '\n');
                            xml.Read();
                        }
                    }
                }
                catch (XmlException) { throw new InvalidDataException("I couldn't read the Word document's text."); }
            }
            coverage = text.Length <= MaxText ? null : "I loaded the beginning of the Word document.";
            return Finish(text);
        }

        // Extract stored values only. Never run Office, follow relationships,
        // evaluate formulae or extract archive entries to the file system.
        internal static string OfficeExcerpt(Stream stream, bool workbook, CancellationToken token, out string coverage)
        {
            var text = new StringBuilder();
            var shared = new List<string>();
            int remaining = MaxMarkup;
            coverage = workbook ? "Opening worksheet excerpt, using stored values without recalculation or formatting." :
                "Text excerpt from up to eight slide parts, in file-number order.";
            try
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
                {
                    if (workbook)
                    {
                        var strings = archive.GetEntry("xl/sharedStrings.xml");
                        if (strings != null)
                        using (var xml = ReadPart(strings, ref remaining))
                        {
                            var value = new StringBuilder();
                            while (xml.Read())
                            {
                                token.ThrowIfCancellationRequested();
                                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "si") value.Clear();
                                if (xml.NodeType == XmlNodeType.Text) value.Append(xml.Value);
                                if (xml.LocalName == "si" && (xml.NodeType == XmlNodeType.EndElement || xml.IsEmptyElement))
                                {
                                    if (shared.Count >= 16384) throw new InvalidDataException("Too many shared spreadsheet values.");
                                    shared.Add(value.ToString());
                                }
                            }
                        }
                    }
                    for (int i = 1; i <= (workbook ? 1 : 8) && text.Length < MaxText; i++)
                    {
                        var part = archive.GetEntry((workbook ? "xl/worksheets/sheet" : "ppt/slides/slide") + i + ".xml");
                        if (part == null) break;
                        string kind = null, element = null;
                        using (var xml = ReadPart(part, ref remaining))
                        while (text.Length < MaxText && xml.Read())
                        {
                            token.ThrowIfCancellationRequested();
                            if (xml.NodeType == XmlNodeType.Element)
                            {
                                element = xml.LocalName;
                                if (workbook && element == "c") kind = xml.GetAttribute("t");
                            }
                            else if (xml.NodeType == XmlNodeType.Text && (element == "t" || (workbook && element == "v")))
                            {
                                var value = xml.Value;
                                if (workbook && kind == "s" && element == "v")
                                {
                                    int index;
                                    if (!int.TryParse(value, out index) || index < 0 || index >= shared.Count)
                                        throw new InvalidDataException("The spreadsheet has an invalid text reference.");
                                    value = shared[index];
                                }
                                text.Append(value);
                            }
                            else if (xml.NodeType == XmlNodeType.EndElement)
                            {
                                element = null;
                                if (workbook && xml.LocalName == "c") text.Append('\t');
                                if (xml.LocalName == (workbook ? "row" : "p")) text.AppendLine();
                            }
                        }
                        text.AppendLine();
                    }
                }
            }
            catch (XmlException) { throw new InvalidDataException("I couldn’t read this Office document safely."); }
            return Finish(text);
        }

        private static XmlReader ReadPart(ZipArchiveEntry part, ref int remaining)
        {
            if (part.Length > remaining) throw new InvalidDataException("The Office excerpt exceeds the local reading limit.");
            remaining -= (int)part.Length;
            return XmlReader.Create(part.Open(), new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true,
                MaxCharactersInDocument = Math.Max(1, part.Length)
            });
        }

        internal static string Pdf(string path, CancellationToken token, out string coverage)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(18));
                try
                {
                    var result = ReadPdfAsync(path, deadline.Token).GetAwaiter().GetResult();
                    coverage = result.Item2;
                    return result.Item1;
                }
                catch (OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    throw new InvalidDataException("Reading this PDF took too long. Try a shorter document.");
                }
                catch (COMException) { throw new InvalidDataException("I couldn't read this PDF. Check that it opens without a password."); }
                catch (TimeoutException) { throw new InvalidDataException("Reading this PDF took too long. Try a shorter document."); }
            }
        }

        private static async Task<Tuple<string, string>> ReadPdfAsync(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var reader = OcrEngine.TryCreateFromUserProfileLanguages();
            if (reader == null) throw new InvalidDataException("Enable a Windows OCR language to read PDF text here.");
            var file = await WinRtOperation.WaitAsync(StorageFile.GetFileFromPathAsync(path), token, 5000).ConfigureAwait(false);
            var document = await WinRtOperation.WaitAsync(PdfDocument.LoadFromFileAsync(file), token, 6000).ConfigureAwait(false);
            if (document.IsPasswordProtected) throw new InvalidDataException("Choose a PDF that opens without a password.");
            var text = new StringBuilder();
            uint scanned = 0;
            while (scanned < Math.Min(document.PageCount, PdfPageLimit) && text.Length < MaxText)
            {
                token.ThrowIfCancellationRequested();
                using (var page = document.GetPage(scanned))
                using (var raster = new InMemoryRandomAccessStream())
                {
                    double scale = Math.Min(OcrEngine.MaxImageDimension, 1500u) / Math.Max(page.Size.Width, page.Size.Height);
                    var options = new PdfPageRenderOptions
                    {
                        DestinationWidth = (uint)Math.Max(1, Math.Floor(page.Size.Width * scale)),
                        DestinationHeight = (uint)Math.Max(1, Math.Floor(page.Size.Height * scale))
                    };
                    await WinRtOperation.WaitAsync(page.RenderToStreamAsync(raster, options), token, 6000).ConfigureAwait(false);
                    raster.Seek(0);
                    var decoder = await WinRtOperation.WaitAsync(BitmapDecoder.CreateAsync(raster), token, 4000).ConfigureAwait(false);
                    var decode = decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                    using (var image = await WinRtOperation.WaitAsync(decode, token, 4000).ConfigureAwait(false))
                    {
                        var result = await WinRtOperation.WaitAsync(reader.RecognizeAsync(image), token, 8000).ConfigureAwait(false);
                        if (scanned > 0) text.Append('\f');
                        foreach (var line in result.Lines) text.AppendLine(line.Text);
                    }
                }
                scanned++;
            }
            string coverage = scanned < document.PageCount || text.Length > MaxText
                ? "I loaded a text excerpt from the first " + scanned + (scanned == 1 ? " page." : " pages.")
                : null;
            return Tuple.Create(Finish(text), coverage);
        }

        private static string Finish(StringBuilder text)
        {
            string result = text.ToString(0, Math.Min(MaxText, text.Length)).Trim(' ', '\r', '\n', '\t');
            if (string.IsNullOrWhiteSpace(result)) throw new InvalidDataException("I couldn't find readable text in this document.");
            return result;
        }
    }
}
