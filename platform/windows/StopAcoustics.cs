using System;
using System.Globalization;
using System.IO;
using System.Threading;
using NAudio.Dsp;

namespace Hermes.Platform
{
    // Optional acoustic evidence for one complete, already endpointed control.
    // Never runs a listener, stores audio, or changes a normal dictation result.
    internal sealed class StopAcoustics
    {
        private const int Bands = 40, Frames = 128, Size = 512, Hop = 160;
        private const int Width = Hop * (Frames - 1) + Size, Channels = 64;
        private static readonly int[] Kernels = { 7, 5, 5, 5, 5, 3, 5 };
        private static readonly int[] Strides = { 2, 1, 2, 1, 2, 1, 2 };
        private static readonly Lazy<StopAcoustics> Detector = new Lazy<StopAcoustics>(Read);
        private readonly float[] taper = new float[Size];
        private readonly int[] limits = new int[Bands + 2];
        private readonly float[][] weights = new float[Kernels.Length * Channels + 1][];
        private readonly float[] bias = new float[Kernels.Length * Channels + 1];

        // The compiler embeds hash-pinned numeric rows, never a serialised
        // program or a user-provided model. A missing check cannot fire Stop.
        private static StopAcoustics Read()
        {
            using (var data = typeof(StopAcoustics).Assembly.GetManifestResourceStream("Ronin.Stop"))
            {
                if (data == null) return null;
                try
                {
                    using (var reader = new StreamReader(data)) return new StopAcoustics(reader);
                }
                catch (InvalidDataException) { return null; }
                catch (IOException) { return null; }
                catch (FormatException) { return null; }
                catch (OverflowException) { return null; }
            }
        }

        private StopAcoustics(TextReader reader)
        {
            if (reader.ReadLine() != "RONIN-STOP-4") throw new InvalidDataException();
            for (int i = 0; i < Size; i++)
                taper[i] = (float)FastFourierTransform.HammingWindow(i, Size);
            for (int i = 0; i < limits.Length; i++)
                limits[i] = (int)Math.Round((770 * Math.Pow(8300.0/770, (double)i/(Bands+1)) - 700) * Size / 16000);
            for (int row = 0; row < weights.Length; row++)
            {
                int length = row == weights.Length-1 ? 2*Channels :
                    Kernels[row/Channels] * (row < Channels ? Bands : Channels);
                var parts = (reader.ReadLine() ?? "").Split(' ');
                if (parts.Length != length + 2) throw new InvalidDataException();
                var unit = float.Parse(parts[0], CultureInfo.InvariantCulture);
                bias[row] = float.Parse(parts[1], CultureInfo.InvariantCulture);
                if (!(unit > 0 && unit < 10 && Math.Abs(bias[row]) < 1000)) throw new InvalidDataException();
                var filter = weights[row] = new float[length];
                for (int i = 0; i < length; i++)
                    filter[i] = unit * sbyte.Parse(parts[2 + i], CultureInfo.InvariantCulture);
            }
            if (reader.ReadLine() != null) throw new InvalidDataException();
        }

        internal static double Score(float[] mono, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (mono == null || mono.Length < 3200 || mono.Length > 24000) return double.NegativeInfinity;
            var model = Detector.Value;
            return model == null ? double.NegativeInfinity : model.Evaluate(mono, token);
        }

        private void Spectrum(float[] mono, float[] result, CancellationToken token)
        {
            int pad = (Width - mono.Length)/2;
            var bins = new Complex[Size];
            var power = new double[Size/2+1];
            float peak = float.NegativeInfinity;
            for (int frame = 0; frame < Frames; frame++)
            {
                if ((frame & 7) == 0) token.ThrowIfCancellationRequested();
                int start = frame * Hop - pad;
                if (start >= mono.Length + 1 || start + Size <= 0)
                {
                    for (int j = 0; j < Bands; j++) result[frame*Bands+j] = -50;
                    continue;
                }
                for (int i = 0; i < Size; i++)
                {
                    int index = start+i;
                    float sample = index >= 0 && index < mono.Length ? mono[index] : 0;
                    if (index > 0 && index <= mono.Length) sample -= 0.96f * mono[index-1];
                    bins[i].X = taper[i] * sample;
                    bins[i].Y = 0;
                }
                FastFourierTransform.FFT(true, 9, bins);
                for (int i = 0; i < power.Length; i++)
                    power[i] = (bins[i].X*bins[i].X + bins[i].Y*bins[i].Y) * Size * Size;
                for (int j = 0; j < Bands; j++)
                {
                    int a = limits[j], b = limits[j+1], c = limits[j+2];
                    double sum = 0;
                    for (int k = a; k < b; k++) sum += power[k] * (k-a)/(b-a);
                    for (int k = b; k < c; k++) sum += power[k] * (c-k)/(c-b);
                    float value = (float)Math.Log(Math.Max(sum, 1e-18));
                    result[frame*Bands+j] = value;
                    peak = Math.Max(peak, value);
                }
            }
            float floor = peak - (float)(6*Math.Log(10));
            for (int j = 0; j < Bands; j++)
            {
                double mean = 0;
                for (int t = j; t < Frames*Bands; t += Bands) mean += Math.Max(result[t], floor);
                mean /= Frames;
                for (int t = j; t < Frames*Bands; t += Bands)
                    result[t] = (float)((Math.Max(result[t], floor) - mean)/3);
            }
        }

        private double Evaluate(float[] mono, CancellationToken token)
        {
            // Two scratch buffers for all stages. No candidate audio or
            // derived features survive this call, including on cancellation.
            var input = new float[Frames*Math.Max(Bands,Channels/2)];
            var output = new float[(Frames/2)*Channels];
            Spectrum(mono, input, token);
            int count = Frames, depth = Bands, row = 0;
            for (int layer = 0; layer < Kernels.Length; layer++)
            {
                token.ThrowIfCancellationRequested();
                int kernel = Kernels[layer], stride = Strides[layer];
                int next = (count+stride-1)/stride;
                for (int t = 0; t < next; t++)
                {
                    int first = t*stride - kernel/2;
                    int offset = Math.Max(0, -first)*depth;
                    int low = Math.Max(0, first)*depth;
                    int high = Math.Min(first+kernel, count)*depth;
                    // Accumulate four filters together. This reads each input
                    // once per quartet and keeps the order of each dot product.
                    for (int ch = 0; ch < Channels; ch += 4)
                    {
                        int r = row+ch;
                        var w0 = weights[r];
                        var w1 = weights[r+1];
                        var w2 = weights[r+2];
                        var w3 = weights[r+3];
                        float s0=bias[r], s1=bias[r+1], s2=bias[r+2], s3=bias[r+3];
                        for (int j = low, p = offset; j < high; j++, p++)
                        {
                            float x = input[j];
                            s0 += w0[p]*x;
                            s1 += w1[p]*x;
                            s2 += w2[p]*x;
                            s3 += w3[p]*x;
                        }
                        int pos = t*Channels+ch;
                        output[pos] = Math.Max(0,s0);
                        output[pos+1] = Math.Max(0,s1);
                        output[pos+2] = Math.Max(0,s2);
                        output[pos+3] = Math.Max(0,s3);
                    }
                }
                row += Channels;
                count = next;
                depth = Channels;
                var swap = input;
                input = output;
                output = swap;
            }
            double score = bias[row];
            for (int ch = 0; ch < Channels; ch++)
            {
                float total = 0, high = 0;
                for (int t = ch; t < count*Channels; t += Channels)
                {
                    total += input[t];
                    high = Math.Max(high, input[t]);
                }
                score += weights[row][ch] * total / count + weights[row][Channels+ch] * high;
            }
            return score;
        }
    }
}
