using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NAudio.Wave;

namespace Hermes.Platform
{
    // Speaker extractor ABI from sherpa-onnx 1.12.23, licensed under Apache-2.0.
    // Shared by the local comparison and the opt-in voice gate.
    internal sealed class SpeakerEmbedding : IDisposable
    {
        internal const string Model = "3dspeaker_speech_eres2net_sv_en_voxceleb_16k.onnx";
        internal const string ModelHash = "C4947CAF150B8502FDD75BBE4089B971AB1EC42E90EE3BA547FACA2CDE44D9EE";
        internal const int Rate = 16000;
        internal const int MaximumSeconds = 20;
        private readonly Native native;
        private IntPtr extractor;
        internal readonly int Dimensions;

        private SpeakerEmbedding(Native native, IntPtr extractor, int dimensions)
        {
            this.native = native;
            this.extractor = extractor;
            Dimensions = dimensions;
        }

        internal static SpeakerEmbedding Open(string directory)
        {
            directory = Path.GetFullPath(directory);
            string model = Path.Combine(directory, Model);
            CheckFile(model, ModelHash);
            // Extract the DLLs from the independently verified NuGet package.
            CheckFile(Path.Combine(directory, "sherpa-onnx-c-api.dll"), "C031CFBAD3E293A07AD36657C00B2901414B69B813A80E5AE1262A082C1AAAC2");
            CheckFile(Path.Combine(directory, "onnxruntime.dll"), "DEC964AB1EE36CC9B0AE247D13B376627992FC57DEC0454354017AB8FD84F1EA");
            var api = new Native(Path.Combine(directory, "sherpa-onnx-c-api.dll"));
            IntPtr handle = IntPtr.Zero;
            IntPtr modelText = IntPtr.Zero, provider = IntPtr.Zero;
            try
            {
                var name = Encoding.UTF8.GetBytes(model + '\0');
                modelText = Marshal.AllocHGlobal(name.Length);
                Marshal.Copy(name, 0, modelText, name.Length);
                provider = Marshal.StringToHGlobalAnsi("cpu");
                var cfg = new Config { Model = modelText, Threads = 1, Provider = provider };
                handle = api.Make(ref cfg);
                int size = handle == IntPtr.Zero ? 0 : api.Dimension(handle);
                if (size < 32 || size > 1024) throw new InvalidDataException("Speaker model is unavailable.");
                return new SpeakerEmbedding(api, handle, size);
            }
            catch
            {
                if (handle != IntPtr.Zero) api.Release(handle);
                api.Dispose();
                throw;
            }
            finally
            {
                if (modelText != IntPtr.Zero) Marshal.FreeHGlobal(modelText);
                if (provider != IntPtr.Zero) Marshal.FreeHGlobal(provider);
            }
        }

        private static void CheckFile(string file, string expected)
        {
            using (var bytes = File.OpenRead(file))
            using (var sha256 = SHA256.Create())
            {
                if (bytes.Length == 0 || bytes.Length > 64 * 1024 * 1024 ||
                    !String.Equals(BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", ""), expected, StringComparison.Ordinal))
                    throw new InvalidDataException("The optional speaker model package did not verify.");
            }
        }

        internal float[] ExtractWave(byte[] bytes, int minimumActiveMilliseconds, CancellationToken token, bool quietBackground = false)
        {
            if (extractor == IntPtr.Zero) throw new ObjectDisposedException("SpeakerEmbedding");
            if (bytes == null || bytes.Length < 44 || bytes.Length > MaximumSeconds * Rate * 2 + 4096)
                return null;
            token.ThrowIfCancellationRequested();
            float[] pcm;
            using (var wave = new WaveFileReader(new MemoryStream(bytes, false)))
            {
                var format = wave.WaveFormat;
                if (format.Encoding != WaveFormatEncoding.Pcm || format.SampleRate != Rate ||
                    format.BitsPerSample != 16 || format.Channels != 1 || wave.Length % 2 != 0 ||
                    wave.Length > MaximumSeconds * Rate * 2) return null;
                const int samplesPerFrame = Rate / 50;
                const int clipping = 32760;
                const int energyFloor = 190;
                var frame = new byte[samplesPerFrame * 2];
                pcm = new float[(int)wave.Length / 2];
                int sampleCount = 0, active = 0, first = -1, last = 0, clipped = 0;
                while (sampleCount * 2L < wave.Length)
                {
                    token.ThrowIfCancellationRequested();
                    int length = wave.Read(frame, 0, Math.Min(frame.Length, pcm.Length * 2 - sampleCount * 2)) / 2;
                    if (length == 0) return null;
                    double squares = 0;
                    for (int i = 0; i < length; i++)
                    {
                        int index = i * 2;
                        int value = (short)(frame[index] | frame[index + 1] << 8);
                        if (Math.Abs(value) >= clipping) clipped++;
                        pcm[sampleCount + i] = value / 32768f;
                        squares += value * (double)value;
                    }
                    if (squares >= energyFloor * energyFloor * length)
                    {
                        if (first < 0) first = sampleCount;
                        last = sampleCount + length;
                        active += length;
                    }
                    sampleCount += length;
                }
                if (first < 0 || active * 1000L < minimumActiveMilliseconds * (long)Rate ||
                    clipped > pcm.Length / 100) return null;
                if (quietBackground)
                {
                    // Only for the speaker vector, never for playback or transcription.
                    // Attenuate low-energy 10 ms frames relative to this utterance.
                    const int width = Rate / 100;
                    var energy = new double[(pcm.Length + width - 1) / width];
                    double peak = 0;
                    for (int i = 0; i < pcm.Length; i++)
                        peak = Math.Max(peak, energy[i / width] += pcm[i] * (double)pcm[i]);
                    first = -1;
                    last = active = 0;
                    for (int i = 0; i < pcm.Length; i += samplesPerFrame)
                    {
                        int end = Math.Min(pcm.Length,i + samplesPerFrame);
                        double squares = 0;
                        for (int j = i; j < end; j++)
                        {
                            pcm[j] = (short)(pcm[j] * 32768 * Math.Min(1, energy[j / width] / (peak * .005))) / 32768f;
                            squares += pcm[j] * (double)pcm[j];
                        }
                        if (squares * 32768 * 32768 < energyFloor * energyFloor * (end - i)) continue;
                        if (first < 0) first = i;
                        last = end;
                        active += end - i;
                    }
                    if (first < 0 || active * 1000L < minimumActiveMilliseconds * (long)Rate) return null;
                }
                int from = Math.Max(0, first - samplesPerFrame * 2);
                int to = Math.Min(pcm.Length, last + samplesPerFrame * 2);
                var trimmed = new float[to - from];
                Array.Copy(pcm, from, trimmed, 0, trimmed.Length);
                Array.Clear(pcm, 0, pcm.Length);
                pcm = trimmed;
            }

            IntPtr stream = native.Stream(extractor);
            try
            {
                if (stream == IntPtr.Zero) return null;
                native.Accept(stream, Rate, pcm, pcm.Length);
                native.End(stream);
                token.ThrowIfCancellationRequested();
                if (native.Ready(extractor, stream) == 0) return null;
                IntPtr output = native.Compute(extractor, stream);
                if (output == IntPtr.Zero) return null;
                try
                {
                    token.ThrowIfCancellationRequested();
                    var values = new float[Dimensions];
                    Marshal.Copy(output, values, 0, Dimensions);
                    return VoiceVector.Unit(values) ? values : null;
                }
                finally { native.ReleaseOutput(output); }
            }
            finally
            {
                Array.Clear(pcm, 0, pcm.Length);
                if (stream != IntPtr.Zero) native.ReleaseStream(stream);
            }
        }

        public void Dispose()
        {
            if (extractor == IntPtr.Zero) return;
            native.Release(extractor);
            extractor = IntPtr.Zero;
            native.Dispose();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Config
        {
            internal IntPtr Model;
            internal int Threads;
            internal int Debug;
            internal IntPtr Provider;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr Construct(ref Config config);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Finish(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr NewStream(IntPtr extractor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetDimension(IntPtr extractor);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void AddWave(IntPtr stream, int sampleRate, float[] samples, int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CanCompute(IntPtr extractor, IntPtr stream);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr ComputeOutput(IntPtr extractor, IntPtr stream);

        private sealed class Native : IDisposable
        {
            private IntPtr module;
            internal readonly Construct Make;
            internal readonly Finish Release, ReleaseStream, ReleaseOutput, End;
            internal readonly NewStream Stream;
            internal readonly GetDimension Dimension;
            internal readonly AddWave Accept;
            internal readonly CanCompute Ready;
            internal readonly ComputeOutput Compute;

            internal Native(string path)
            {
                const uint loadDirectory = 0x100, systemDirectory = 0x800;
                module = LoadLibraryEx(path, IntPtr.Zero, loadDirectory | systemDirectory);
                if (module == IntPtr.Zero) throw new InvalidDataException("Windows could not load the optional speaker engine.");
                try
                {
                    Make = Get<Construct>("CreateSpeakerEmbeddingExtractor");
                    Release = Get<Finish>("DestroySpeakerEmbeddingExtractor");
                    Dimension = Get<GetDimension>("SpeakerEmbeddingExtractorDim");
                    Stream = Get<NewStream>("SpeakerEmbeddingExtractorCreateStream");
                    Ready = Get<CanCompute>("SpeakerEmbeddingExtractorIsReady");
                    Compute = Get<ComputeOutput>("SpeakerEmbeddingExtractorComputeEmbedding");
                    ReleaseOutput = Get<Finish>("SpeakerEmbeddingExtractorDestroyEmbedding");
                    Accept = Get<AddWave>("OnlineStreamAcceptWaveform");
                    End = Get<Finish>("OnlineStreamInputFinished");
                    ReleaseStream = Get<Finish>("DestroyOnlineStream");
                }
                catch { Dispose(); throw; }
            }

            private T Get<T>(string name) where T : class
            {
                IntPtr export = GetProcAddress(module, "SherpaOnnx" + name);
                if (export == IntPtr.Zero) throw new EntryPointNotFoundException(name);
                return (T)(object)Marshal.GetDelegateForFunctionPointer(export, typeof(T));
            }

            public void Dispose()
            {
                if (module == IntPtr.Zero) return;
                FreeLibrary(module);
                module = IntPtr.Zero;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetProcAddress(IntPtr handle, string name);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool FreeLibrary(IntPtr handle);
    }

    internal static class VoiceVector
    {
        internal static bool Unit(float[] values)
        {
            if (values == null || values.Length < 32 || values.Length > 1024) return false;
            double squared = 0;
            foreach (var value in values)
            {
                if (float.IsNaN(value) || float.IsInfinity(value)) return false;
                squared += value * (double)value;
            }
            if (squared < 1e-10) return false;
            double norm = Math.Sqrt(squared);
            for (int i = 0; i < values.Length; i++) values[i] = (float)(values[i] / norm);
            return true;
        }

        internal static double Similarity(float[] first, float[] second)
        {
            if (first == null || second == null || first.Length != second.Length) return -1;
            double dot = 0, a = 0, b = 0;
            for (int i = 0; i < first.Length; i++)
            {
                var x = first[i];
                var y = second[i];
                dot += x * (double)y;
                a += x * (double)x;
                b += y * (double)y;
            }
            return a < 1e-10 || b < 1e-10 || Double.IsNaN(dot) || Double.IsInfinity(dot) ? -1 : dot / Math.Sqrt(a * b);
        }
    }
}
