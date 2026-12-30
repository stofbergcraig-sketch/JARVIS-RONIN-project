using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Hermes.Platform
{
    // The pinned Whisper pack already contains the CPU Silero model used for transcription.
    // Keep a small rolling history because this version resets the model's state on each call.
    internal sealed class SpeechActivity : IDisposable
    {
        private const int Frame = 512;
        private const int History = 6;
        private static readonly string Pack = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "speech");
        private static readonly Lazy<Backend> Library = new Lazy<Backend>(Backend.Load);
        private readonly float[] recent = new float[Frame * History];
        private readonly float[] scores = new float[History];
        private readonly Backend backend;
        private readonly IntPtr state;

        private SpeechActivity(Backend backend, IntPtr state)
        {
            this.backend = backend;
            this.state = state;
        }

        internal static SpeechActivity Open()
        {
            string model = Path.Combine(Pack, "ggml-silero-v5.1.2.bin");
            if (!File.Exists(model)) return null;
            var backend = Library.Value;
            if (backend == null) return null;
            var state = backend.Open(Encoding.UTF8.GetBytes(model + '\0'), new VadOptions { Threads = 1 });
            return state == IntPtr.Zero ? null : new SpeechActivity(backend, state);
        }

        internal bool IsSpeech(byte[] pcm, int samples)
        {
            bool speech;
            return TryClassify(pcm, samples, out speech) && speech;
        }

        internal bool TryClassify(byte[] pcm, int samples, out bool speech)
        {
            speech = false;
            int count = Math.Min(samples, recent.Length);
            Array.Copy(recent, count, recent, 0, recent.Length - count);
            for (int i = 0; i < count; i++)
            {
                int offset = (samples - count + i) * 2;
                recent[recent.Length - count + i] = (short)(pcm[offset] | pcm[offset + 1] << 8) / 32768f;
            }
            if (!backend.Detect(state, recent, recent.Length) || backend.ScoreCount(state) != scores.Length) return false;
            IntPtr probabilities = backend.Scores(state);
            if (probabilities == IntPtr.Zero) return false;
            Marshal.Copy(probabilities, scores, 0, scores.Length);
            float confidence = scores[History - 1];
            if (float.IsNaN(confidence) || confidence < 0 || confidence > 1) return false;
            speech = confidence >= 0.60f;
            return true;
        }

        public void Dispose() { backend.Close(state); }

        // C ABI from the installed whisper.cpp v1.8.2. Use the absolute app-owned DLL path,
        // with dependency lookup limited to that DLL's directory and Windows System32.
        [StructLayout(LayoutKind.Sequential)]
        private struct VadOptions
        {
            internal int Threads;
            [MarshalAs(UnmanagedType.I1)] internal bool UseGpu;
            internal int GpuDevice;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CreateVad(byte[] model, VadOptions options);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        private delegate bool DetectSpeech(IntPtr state, float[] pcm, int samples);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr ReadScores(IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ReadScoreCount(IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FreeVad(IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Log(int level, IntPtr message, IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ConfigureLog(Log logger, IntPtr data);

        private sealed class Backend
        {
            private static readonly Log IgnoreLog = delegate { };
            internal CreateVad Open;
            internal DetectSpeech Detect;
            internal ReadScores Scores;
            internal ReadScoreCount ScoreCount;
            internal FreeVad Close;

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
            [DllImport("kernel32.dll", ExactSpelling = true)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            private static extern IntPtr GetProcAddress(IntPtr handle, string name);
            [DllImport("kernel32.dll", ExactSpelling = true)]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            private static extern bool FreeLibrary(IntPtr handle);

            internal static Backend Load()
            {
                const uint dllDirectory = 0x100, systemDirectory = 0x800;
                var module = LoadLibraryEx(Path.Combine(Pack, "whisper", "whisper.dll"), IntPtr.Zero, dllDirectory | systemDirectory);
                if (module == IntPtr.Zero) return null;
                try
                {
                    var backend = new Backend {
                        Open = Export<CreateVad>(module, "whisper_vad_init_from_file_with_params"),
                        Detect = Export<DetectSpeech>(module, "whisper_vad_detect_speech"),
                        Scores = Export<ReadScores>(module, "whisper_vad_probs"),
                        ScoreCount = Export<ReadScoreCount>(module, "whisper_vad_n_probs"),
                        Close = Export<FreeVad>(module, "whisper_vad_free")
                    };
                    Export<ConfigureLog>(module, "whisper_log_set")(IgnoreLog, IntPtr.Zero);
                    return backend;
                }
                catch (EntryPointNotFoundException)
                {
                    FreeLibrary(module);
                    return null;
                }
            }

            private static T Export<T>(IntPtr module, string name) where T : class
            {
                var address = GetProcAddress(module, name);
                if (address == IntPtr.Zero) throw new EntryPointNotFoundException(name);
                return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
            }
        }
    }
}
