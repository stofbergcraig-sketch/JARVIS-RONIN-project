using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Media.Playback;

namespace Hermes.Platform
{
    internal sealed class SpeechOutputLevel
    {
        private readonly object gate = new object();
        private MediaPlayer current;
        private int value = 100;
        private float[] envelope;
        private long started;
        private double rate = 1;

        // Keep only a tiny 25 Hz amplitude trace of our own PCM. Never tap an
        // audio device. Other formats use the speaking indicator without invented amplitude.
        internal static float[] Envelope(byte[] wav)
        {
            if (wav == null || wav.Length < 44 || BitConverter.ToInt32(wav, 0) != 0x46464952 ||
                BitConverter.ToInt32(wav, 8) != 0x45564157) return null;
            int stride = 0;
            for (int pos = 12; pos <= wav.Length - 8; )
            {
                int id = BitConverter.ToInt32(wav, pos);
                int count = BitConverter.ToInt32(wav, pos + 4);
                pos += 8;
                if (count < 0 || count > wav.Length - pos) return null;
                if (id == 0x20746d66 && count >= 16)
                {
                    int rate = BitConverter.ToInt32(wav, pos + 4);
                    int channels = BitConverter.ToUInt16(wav, pos + 2);
                    if (rate < 8000 || rate > 192000 || channels < 1 || channels > 2 ||
                        BitConverter.ToInt16(wav, pos) != 1 || BitConverter.ToInt16(wav, pos + 14) != 16) return null;
                    stride = rate / 25 * 2 * channels;
                }
                if (id == 0x61746164 && stride != 0 && count > 1)
                {
                    int frames = Math.Min(3000, 1 + (count - 1) / stride);
                    var trace = new float[frames];
                    for (int i = 0; i < frames; i++)
                    {
                        int end = pos + Math.Min((i + 1) * stride, count);
                        int sum = 0, n = 0;
                        for (int j = pos + i * stride; j < end - 1; j += 10)
                        {
                            sum += Math.Abs((int)BitConverter.ToInt16(wav, j));
                            n++;
                        }
                        trace[i] = Math.Min(1f, sum / (3800f * Math.Max(1, n)));
                    }
                    return trace;
                }
                pos += count + (count & 1);
            }
            return null;
        }

        internal void StartPulse(MediaPlayer player, float[] trace, double playbackRate)
        {
            lock (gate) if (current == player) { envelope = trace; rate = playbackRate; started = Stopwatch.GetTimestamp(); }
        }

        // Unlike the decorative orb, the HUD must never extrapolate an audio
        // position through a stall, device switch or cancellation.
        internal bool TryReadPlayback(out float signal)
        {
            signal = -1;
            MediaPlayer player;
            float[] samples;
            if (!System.Threading.Monitor.TryEnter(gate)) return false;
            try
            {
                if (current == null || started == 0 || value == 0) return false;
                player = current;
                samples = envelope;
            }
            finally { System.Threading.Monitor.Exit(gate); }

            try
            {
                var session = player.PlaybackSession;
                if (session.PlaybackState != MediaPlaybackState.Playing) return false;
                if (samples != null)
                {
                    int index = (int)(session.Position.Ticks / (TimeSpan.TicksPerSecond / 25));
                    if (index >= 0 && index < samples.Length) signal = samples[index];
                }
                return object.ReferenceEquals(player, System.Threading.Volatile.Read(ref current));
            }
            catch (ExternalException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        internal float Pulse
        {
            get
            {
                if (!System.Threading.Monitor.TryEnter(gate)) return -1;
                try
                {
                    if (current == null || envelope == null) return -1;
                    long i = (long)((Stopwatch.GetTimestamp() - started) * 25 * rate / Stopwatch.Frequency);
                    return i >= 0 && i < envelope.Length ? envelope[i] : 0;
                }
                finally { System.Threading.Monitor.Exit(gate); }
            }
        }

        internal void Set(int level)
        {
            lock (gate)
            {
                value = level;
                if (current != null)
                {
                    try { current.Volume = WindowsSpeech.PlaybackGain(level); }
                    catch (ExternalException) { current = null; }
                }
            }
        }

        internal void Attach(MediaPlayer player)
        {
            lock (gate)
            {
                player.Volume = WindowsSpeech.PlaybackGain(value);
                current = player;
                started = 0;
                envelope = null;
            }
        }

        internal void Detach(MediaPlayer player)
        {
            lock (gate) if (current == player) { current = null; envelope = null; }
        }
    }
}
