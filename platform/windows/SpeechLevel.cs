using System;

namespace Hermes.Platform
{
    internal static class SpeechLevel
    {
        private const double TargetRms = 4200;
        private const double SilenceGate = 380;
        private const int Knee = 23000, Ceiling = 30200;

        // The MediaPlayer slider tops out at unity. Add the requested headroom
        // to a copy of the decoded speech before the per-player mute/volume.
        // Do not touch recorded source files, cached replies or input audio.
        internal static byte[] ForPlayback(byte[] wave)
        {
            if (wave.Length < 44) return wave;
            try
            {
                using (var input = new System.IO.MemoryStream(wave, false))
                using (var audio = new NAudio.Wave.WaveFileReader(input))
                {
                    if (audio.WaveFormat.Encoding != NAudio.Wave.WaveFormatEncoding.Pcm ||
                        audio.WaveFormat.BitsPerSample != 16 || audio.Length % 2 != 0 ||
                        audio.Length > wave.Length || audio.Length < 2) return wave;
                    audio.Position = 0;
                    int start = (int)input.Position;
                    if (start < 12 || start > wave.Length - audio.Length) return wave;
                    int end = start + (int)audio.Length;
                    var copy = (byte[])wave.Clone();
                    const double transition = 26000, room = 6500;
                    for (int index = start; index < end; index += 2)
                    {
                        int sample = (short)(copy[index] | copy[index + 1] << 8);
                        double magnitude = Math.Abs(sample) * 1.25;
                        if (magnitude > transition)
                        {
                            double excess = magnitude - transition;
                            magnitude = transition + room * excess / (room + excess);
                        }
                        int value = (int)Math.Round(sample < 0 ? -magnitude : magnitude);
                        copy[index] = unchecked((byte)value);
                        copy[index + 1] = unchecked((byte)(value >> 8));
                    }
                    return copy;
                }
            }
            catch (Exception ex)
            {
                // Keep the existing Windows decoder for other recording types.
                if (ex is System.IO.IOException || ex is System.IO.InvalidDataException ||
                    ex is FormatException || ex is ArgumentException || ex is OverflowException) return wave;
                throw;
            }
        }

        // The p226 recording has strong low mids. Preserve the fundamental
        // and lift consonant detail before the existing active-level control.
        // Never apply playback EQ to the microphone, files or other speakers.
        internal static void ClarifyBritishVoice(byte[] pcm, int sampleRate)
        {
            var box = new Bell(sampleRate, 315, .85, -2.2);
            var detail = new Bell(sampleRate, 3000, .84, 3.6);
            for (int i = 0; i < pcm.Length / 2; i++)
            {
                double value = detail.Filter(box.Filter(Read(pcm, i)));
                // Reserve 4 dB of headroom. Balance restores the overall level.
                int sample = (int)Math.Round(Clamp(value * .63, -Ceiling, Ceiling));
                pcm[2*i] = unchecked((byte)sample);
                pcm[2*i+1] = unchecked((byte)(sample >> 8));
            }
        }

        private struct Bell
        {
            private readonly double b0, b1, b2, a2;
            private double z1, z2;

            internal Bell(int sampleRate, double hz, double q, double gainDb)
            {
                double a = Math.Pow(10, gainDb / 40);
                double w = 2 * Math.PI * hz / sampleRate;
                double alpha = Math.Sin(w) / (2*q);
                double norm = 1 + alpha / a;
                b0 = (1 + alpha*a) / norm;
                b1 = -2 * Math.Cos(w) / norm;
                b2 = (1 - alpha*a) / norm;
                a2 = (1 - alpha/a) / norm;
                z1 = z2 = 0;
            }

            internal double Filter(double input)
            {
                double output = b0*input + z1;
                z1 = b1*(input - output) + z2;
                z2 = b2*input - a2*output;
                return output;
            }
        }

        // Measure active 20 ms windows. Pause length and individual peaks should not set reply loudness.
        // Ride level gently over a wider speech window so a long reply stays even without flattening syllables.
        internal static void Balance(byte[] pcm, int sampleRate)
        {
            int samples = pcm.Length / 2;
            int frame = Math.Max(1, sampleRate / 50);
            int frames = (samples + frame - 1) / frame;
            var energy = new double[frames + 1];
            var voiced = new int[frames + 1];
            for (int index = 0; index < frames; index++)
            {
                int start = index * frame, end = Math.Min(samples, start + frame);
                double squares = 0;
                for (int i = start; i < end; i++)
                {
                    int value = Read(pcm, i);
                    squares += (double)value * value;
                }
                bool active = squares >= (end - start) * SilenceGate * SilenceGate;
                energy[index + 1] = energy[index] + (active ? squares : 0);
                voiced[index + 1] = voiced[index] + (active ? end - start : 0);
            }
            if (voiced[frames] == 0) return;
            double rms = Math.Sqrt(energy[frames] / voiced[frames]);
            double overall = Clamp(TargetRms / rms, .5, 2.25);
            double previous = overall;

            const int HalfWindow = 17;
            for (int index = 0; index < frames; index++)
            {
                int left = Math.Max(0, index - HalfWindow), right = Math.Min(frames, index + HalfWindow + 1);
                int activeSamples = voiced[right] - voiced[left];
                double adjustment = 1;
                if (activeSamples >= frame * 3)
                {
                    double local = Math.Sqrt((energy[right] - energy[left]) / activeSamples);
                    adjustment = Clamp(Math.Sqrt(rms / local), .75, 1.34);
                }
                double desired = Clamp(overall * adjustment, .5, 2.25);
                int start = index * frame, end = Math.Min(samples, start + frame);
                double gain = index == 0 ? desired : previous;
                double step = (desired - gain) / (end - start);
                for (int i = start; i < end; i++)
                {
                    double value = Read(pcm, i) * gain;
                    double magnitude = Math.Abs(value);
                    if (magnitude > Knee)
                    {
                        double excess = magnitude - Knee;
                        magnitude = Knee + (Ceiling - Knee) * excess / (Ceiling - Knee + excess);
                    }
                    int limited = (int)Math.Round(value < 0 ? -magnitude : magnitude);
                    pcm[i * 2] = unchecked((byte)limited);
                    pcm[i * 2 + 1] = unchecked((byte)(limited >> 8));
                    gain += step;
                }
                previous = desired;
            }
        }

        internal static byte[] TrimPadding(byte[] pcm, int sampleRate, int tailMilliseconds, bool trainedVoice = false)
        {
            int count = pcm.Length / 2;
            int last = count - 1;
            while (last >= 0 && Math.Abs(Read(pcm, last)) < 110) last--;
            if (last < 0) return pcm;
            int first = 0;
            while (first < last && Math.Abs(Read(pcm, first)) < 110) first++;
            first = Math.Max(0, first - sampleRate * 40 / 1000);
            if (trainedVoice)
            {
                // A soft fricative may follow a short closure. Look only near the
                // last strong sample so distant noise cannot extend the pause.
                int limit = Math.Min(count, last + 1 + sampleRate / 4);
                for (int i = limit - 1; i > last; i--)
                    if (Math.Abs(Read(pcm, i)) >= 24) { last = i; break; }
                // A soft ending can straddle that search limit. Follow the
                // connected sound, never a distant click or an unbounded tail.
                if (limit - last <= sampleRate / 30 && limit < count)
                {
                    int endOfSound = Math.Min(count, limit + sampleRate / 4);
                    for (int i = limit; i < endOfSound && i - last <= sampleRate / 30; i++)
                        if (Math.Abs(Read(pcm, i)) >= 24) last = i;
                }
            }
            int end = Math.Min(count, last + 1 + sampleRate * tailMilliseconds / 1000);
            if (first == 0 && end == count) return pcm;
            var trimmed = new byte[(end - first) * 2];
            Buffer.BlockCopy(pcm, first * 2, trimmed, 0, trimmed.Length);
            return trimmed;
        }

        private static int Read(byte[] pcm, int sample)
        {
            int index = sample * 2;
            return (short)(pcm[index] | pcm[index + 1] << 8);
        }

        private static double Clamp(double value, double min, double max)
        {
            return Math.Max(min, Math.Min(max, value));
        }
    }
}
