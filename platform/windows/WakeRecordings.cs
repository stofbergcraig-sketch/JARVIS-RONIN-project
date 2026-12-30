using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace Hermes.Platform
{
    // A failed or pre-empted request never advances the set. Finish one short
    // take at a time and let normal replies pre-empt the converter immediately.
    internal sealed class WakeVariants
    {
        private static readonly string[] Lines = { "How can I help?", "I'm listening." };
        private readonly object gate = new object();
        private CancellationTokenSource preparing;
        private int next;

        internal void Cancel()
        {
            lock (gate) if (preparing != null) preparing.Cancel();
        }

        internal Task Prepare(WakeRecordings recordings, CancellationToken wake, CancellationToken lifetime,
            Func<string, CancellationToken, Task<byte[]>> render)
        {
            lock (gate)
            {
                if (next >= Lines.Length || preparing != null || wake.IsCancellationRequested || lifetime.IsCancellationRequested)
                    return Task.CompletedTask;
                var source = preparing = CancellationTokenSource.CreateLinkedTokenSource(wake, lifetime);
                source.CancelAfter(8000);
                return Task.Run(async () => {
                    try
                    {
                        source.Token.ThrowIfCancellationRequested();
                        byte[] wave = await render(Lines[next], source.Token).ConfigureAwait(false);
                        if (wave == null) return;
                        lock (gate)
                        {
                            if (source.IsCancellationRequested) return;
                            // Never hold up the next command for a long recording.
                            if (wave.Length <= 240046) recordings.AddReply(WindowsSpeech.GuardWakeCue(wave));
                            next++;
                        }
                    }
                    finally
                    {
                        lock (gate) preparing = null;
                        source.Dispose();
                    }
                });
            }
        }
    }

    // Personal recordings stay in the user's local voice directory. Neither a
    // network connection nor a warmed voice converter is required on wake.
    internal sealed class WakeRecordings
    {
        internal static readonly Lazy<WakeRecordings> Local = new Lazy<WakeRecordings>(() =>
            new WakeRecordings(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RONIN-Community-Voice")));

        private readonly System.Collections.Generic.List<byte[]> replies = new System.Collections.Generic.List<byte[]>();
        private readonly Random random = new Random();
        private readonly int recorded;
        private int previous = -1;

        internal WakeRecordings(string folder)
        {
            AddReply(Read(Path.Combine(folder, "wake-yes-sir.wav")));
            AddReply(Read(Path.Combine(folder, "wake-yes.wav")));
            recorded = replies.Count;
        }

        // An explicit "Yes, sir" answer always uses the user's original take.
        internal byte[] Next() { lock (replies) return recorded == 0 ? null : replies[0]; }

        internal void AddReply(byte[] audio)
        {
            if (audio == null) return;
            lock (replies)
            {
                if (replies.Count >= 4) return;
                foreach (var other in replies)
                    if (System.Linq.Enumerable.SequenceEqual(other, audio)) return;
                replies.Add(audio);
            }
        }

        internal byte[] NextReply(string profile)
        {
            lock (replies)
            {
                int count = profile == RvcSpeech.Ryan ? replies.Count : recorded;
                if (count == 0) return null;
                bool skip = count > 1 && previous >= 0 && previous < count;
                int index = random.Next(skip ? count - 1 : count);
                if (skip && index >= previous) index++;
                previous = index;
                return replies[index];
            }
        }

        private static byte[] Read(string path)
        {
            try
            {
                using (var input = File.OpenRead(path))
                {
                    if (input.Length < 8044 || input.Length > 161024) return null;
                    using (var reader = new WaveFileReader(input))
                    {
                        var fmt = reader.WaveFormat;
                        if (fmt.Encoding != WaveFormatEncoding.Pcm || fmt.SampleRate != 40000 ||
                            fmt.Channels != 1 || fmt.BitsPerSample != 16 || fmt.BlockAlign != 2 ||
                            reader.Length < 8000 || reader.Length > 160000 || reader.Length > input.Length ||
                            reader.Length % 2 != 0) return null;
                        byte[] pcm = new byte[reader.Length];
                        if (reader.Read(pcm, 0, pcm.Length) != pcm.Length) return null;
                        return RemovePadding(pcm);
                    }
                }
            }
            catch (Exception e)
            {
                if (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException ||
                    e is FormatException || e is ArgumentException || e is OverflowException) return null;
                throw;
            }
        }

        // Both Applio exports have long low-level padding. Keep 110 ms before
        // speech for device startup and 120 ms after the last quiet consonant.
        // Never change the level, timbre or speed of the voiced samples.
        private static byte[] RemovePadding(byte[] pcm)
        {
            int start = -1, end = 0;
            for (int i = 0; i < pcm.Length; i += 2)
            {
                int sample = (short)(pcm[i] | pcm[i+1] << 8);
                if (Math.Abs(sample) < 36) continue;
                if (start < 0) start = i;
                end = i + 2;
            }
            if (start < 0 || end - start < 8000) return null;
            const int lead = 110 * 80, tail = 120 * 80;
            var result = new byte[lead + end - start + tail];
            int firstByte = Math.Max(0, start - lead);
            Buffer.BlockCopy(pcm, firstByte, result, lead - (start - firstByte), Math.Min(end + tail, pcm.Length) - firstByte);
            return LocalSpeech.Wave(result, 40000);
        }
    }
}
