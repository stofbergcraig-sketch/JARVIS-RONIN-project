using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Hermes.Platform
{
    internal sealed class RecordedVoice
    {
        private const int MaxClipBytes = 4 * 1024 * 1024;
        private const int MaxArchiveBytes = 64 * 1024 * 1024;
        internal const string AppReplyName = "app-reply.mp3";
        internal const string TaskReplyName = "task-reply.mp3";
        internal const string FileName = "startup-voice.audio";
        internal const string PendingName = "startup-voice.pending";

        internal readonly byte[] Bytes;
        internal readonly string ContentType;

        private RecordedVoice(byte[] bytes)
        {
            if (bytes.Length < 16)
                throw new InvalidDataException("This recording is too short.");
            Bytes = bytes;
            if (bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
                bytes[8] == 'W' && bytes[9] == 'A' && bytes[10] == 'V' && bytes[11] == 'E')
                ContentType = "audio/wav";
            else if ((bytes[0] == 'I' && bytes[1] == 'D' && bytes[2] == '3') ||
                (bytes[0] == 0xff && (bytes[1] & 0xe0) == 0xe0))
                ContentType = "audio/mpeg";
            else
                throw new InvalidDataException("Select a WAV or MP3 recording.");
        }

        internal static RecordedVoice Read(string path)
        {
            using (var stream = File.OpenRead(path))
                return ReadBounded(stream);
        }

        // An explicit replay is strictly a live journal entry. Opening clips,
        // stored WAVs, conversion caches and files read by path cannot be replays.
        private Hermes.Core.HeardJournal.Entry replay;
        internal bool IsReplay { get { return replay!=null; } }
        internal bool CanReplay { get { return replay!=null && Object.ReferenceEquals(replay.Wave,Bytes); } }

        internal static RecordedVoice FromReplay(Hermes.Core.HeardJournal journal,Hermes.Core.HeardJournal.Entry entry)
        {
            if (journal==null || !journal.Replay || entry==null || !journal.Items.Contains(entry)) return null;
            byte[] wave=entry.Wave;
            if (wave==null || wave.Length<=44 || wave.Length>610000) return null;
            try
            {
                using (var reader=new NAudio.Wave.WaveFileReader(new MemoryStream(wave,false)))
                {
                    var format=reader.WaveFormat;
                    if (format.Encoding!=NAudio.Wave.WaveFormatEncoding.Pcm || format.Channels!=1 ||
                        format.BitsPerSample!=16 || format.SampleRate!=16000 || reader.Length<2 || reader.Length%2!=0)
                        return null;
                }
                return new RecordedVoice(wave){replay=entry};
            }
            catch (IOException) { return null; }
            catch (FormatException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (ArgumentException) { return null; }
        }

        internal static IList<ZipArchiveEntry> Clips(ZipArchive archive)
        {
            return archive.Entries.Where(IsAudio).OrderBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase)
                .Take(501).ToList();
        }

        internal static ZipArchive OpenArchive(string path)
        {
            var stream = File.OpenRead(path);
            try
            {
                if (stream.Length > MaxArchiveBytes)
                    throw new InvalidDataException("The recording archive is larger than 64 MB.");
                return new ZipArchive(stream, ZipArchiveMode.Read);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        internal static RecordedVoice Read(ZipArchiveEntry entry)
        {
            if (!IsAudio(entry))
                throw new InvalidDataException("Select a WAV or MP3 recording up to 4 MB.");
            using (var stream = entry.Open())
                return ReadBounded(stream);
        }

        internal static RecordedVoice LoadSaved(string directory)
        {
            string path = Path.Combine(directory, FileName);
            if (!File.Exists(path))
                return null;
            return Read(path);
        }

        internal static void Save(string directory, RecordedVoice clip)
        {
            string path = Path.Combine(directory, FileName);
            if (clip == null)
            {
                File.Delete(path);
                return;
            }

            string pending = Path.Combine(directory, PendingName);
            File.Delete(pending);
            try
            {
                using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(clip.Bytes, 0, clip.Bytes.Length);
                    file.Flush(true);
                }
                if (File.Exists(path))
                    File.Replace(pending, path, null);
                else
                    File.Move(pending, path);
            }
            finally { File.Delete(pending); }
        }

        private static bool IsAudio(ZipArchiveEntry entry)
        {
            string name = entry.Name;
            return entry.Length >= 16 && entry.Length <= MaxClipBytes &&
                (name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase));
        }

        private static RecordedVoice ReadBounded(Stream stream)
        {
            using (var outStream = new MemoryStream())
            {
                var buffer = new byte[8192];
                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (outStream.Length + count > MaxClipBytes)
                        throw new InvalidDataException("The recording is larger than 4 MB.");
                    outStream.Write(buffer, 0, count);
                }
                return new RecordedVoice(outStream.ToArray());
            }
        }
    }
}
