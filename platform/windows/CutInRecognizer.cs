using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Platform
{
    // One CPU decoder for short, already echo-cancelled utterances during playback.
    // Loading never opens a device. It is separate from dictation and the chat queue.
    internal static class CutInRecognizer
    {
        private static readonly object state = new object(), decoder = new object(), verifierLoad = new object();
        private static Task<bool> warming;
        private static TaskCompletionSource<bool> primary;
        private static IntPtr recognizer, verifier;
        private static volatile bool ready;
        private static int revision;

        internal static bool Ready { get { return ready; } }

        // Inspect after Prime has completed, never on the UI or capture path.
        // The first detector is usable even when the optional check failed.
        internal static bool VerifierReady
        {
            get { lock (decoder) return ready && verifier != IntPtr.Zero; }
        }
        internal static bool Starting { get { lock (state) return warming != null && !warming.IsCompleted; } }

        // A completed cue during the first second can otherwise go to
        // Windows' restricted grammar just as the full detector comes online.
        // Observe the load already authorised by WindowsVoice. Never start
        // another load or wait for the slower verifier from the reader.
        internal static Task<bool> PendingPrimary
        {
            get
            {
                lock (state) return primary != null && !primary.Task.IsCompleted ? primary.Task : null;
            }
        }

        internal static Task<bool> Prime()
        {
            lock (state)
            {
                if (warming != null) return warming;
                int requested = ++revision;
                var signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                primary = signal;
                warming = Task.Factory.StartNew(() => {
                    try { return Initialise(requested); }
                    finally { signal.TrySetResult(false); }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                return warming;
            }
        }

        private static bool Initialise(int requested)
        {
            lock (decoder)
            {
                if (requested != Volatile.Read(ref revision)) return false;
                try
                {
                    if (recognizer == IntPtr.Zero)
                    {
                        string root = AppDomain.CurrentDomain.BaseDirectory;
                        // Verify the runtime alongside the larger model. The worker
                        // only reads local files. Join it before loading native code,
                        // including on a missing or invalid model.
                        var runtime = Task.Factory.StartNew(() => {
                            Check(root, "sherpa-onnx.dll", "E3BDFCF391D71A7FD8824174A8FBF8CB2F846FFEBAA4F9C4BA7CF07760FD8972");
                            Check(root, "sherpa-onnx-c-api.dll", "C031CFBAD3E293A07AD36657C00B2901414B69B813A80E5AE1262A082C1AAAC2");
                            Check(root, "onnxruntime.dll", "DEC964AB1EE36CC9B0AE247D13B376627992FC57DEC0454354017AB8FD84F1EA");
                        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                        string model, tokens;
                        try
                        {
                            model = Check(root, "speech/ronin-cut-in.onnx", "66CFDE4CE0B6DA9E1A4352E58F0C968F87DA23070CF229C81AE0D520CDDAD2A2");
                            tokens = Check(root, "speech/ronin-cut-in.txt", "1ADCE7866285E6A4AAC6208B120D5B8E4302B7CAE5F2AE541C343097773FD988");
                        }
                        finally { runtime.GetAwaiter().GetResult(); }
                        if (requested != Volatile.Read(ref revision)) return false;
                        recognizer = Open(model, tokens);
                        if (recognizer == IntPtr.Zero) return false;
                        Read(recognizer, new float[9600]);
                        StopAcoustics.Score(new float[9600], CancellationToken.None);
                    }
                    lock (state)
                    {
                        if (requested != revision) return false;
                        ready = true;
                        primary.TrySetResult(true);
                    }
                    if (verifier != IntPtr.Zero) return true;
                }
                catch (Exception e)
                {
                    if (!OptionalFailure(e)) throw;
                    Close();
                    return false;
                }
            }
            // A fresh unmute must not queue its primary detector behind an
            // earlier verifier load. Serialize only like-for-like allocations.
            lock (verifierLoad)
            {
                lock (decoder)
                {
                    if (!ready || requested != Volatile.Read(ref revision)) return false;
                    if (verifier != IntPtr.Zero) return true;
                }
                return InitialiseVerifier(requested);
            }
        }

        private static bool InitialiseVerifier(int requested)
        {
            IntPtr next = IntPtr.Zero;
            try
            {
                next = OpenVerifier(AppDomain.CurrentDomain.BaseDirectory);
                if (next != IntPtr.Zero) Read(next, new float[9600]);
                lock (decoder)
                lock (state)
                {
                    // If another unmute already published its primary detector,
                    // it can use the same verified weights. This handle has only
                    // seen silence. No stream, input or decision crosses a mute.
                    if (!ready || recognizer == IntPtr.Zero) return false;
                    verifier = next;
                    next = IntPtr.Zero;
                }
            }
            catch (Exception e) { if (!OptionalFailure(e)) throw; }
            finally { if (next != IntPtr.Zero) Destroy(next); }
            return ready && requested == Volatile.Read(ref revision);
        }

        // Never wait on inference on the UI thread. A rapid unmute can keep the
        // same weights, but cannot reuse a stream or a pending recognition.
        internal static Task Release(bool briefMute = false)
        {
            lock (state)
            {
                if (warming == null) return Task.CompletedTask;
                bool retain = briefMute && ready;
                ready = false;
                int requested = ++revision;
                warming = null;
                primary.TrySetCanceled();
                primary = null;
                // Only the immutable weights survive a short toggle. Each
                // inference owns and disposes its stream. Neither microphone
                // permission nor audio buffers are kept by this timer.
                return Task.Run(async () => {
                    if (retain) await Task.Delay(2000).ConfigureAwait(false);
                    lock (decoder)
                        if (requested == Volatile.Read(ref revision)) Close();
                });
            }
        }

        private static void Close()
        {
            ready = false;
            if (verifier != IntPtr.Zero) Destroy(verifier);
            verifier = IntPtr.Zero;
            if (recognizer != IntPtr.Zero) Destroy(recognizer);
            recognizer = IntPtr.Zero;
        }

        private static bool OptionalFailure(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is DllNotFoundException ||
                e is BadImageFormatException || e is EntryPointNotFoundException || e is TypeLoadException ||
                e is InvalidOperationException || e is ExternalException || e is CryptographicException;
        }

        internal static string Check(string root, string name, string digest)
        {
            var file = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unexpected linked speech asset.");
            using (var input = File.OpenRead(file))
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != digest)
                    throw new IOException("Unverified speech asset.");
            return file;
        }

        // The upstream managed recogniser hides the native handle. Check for
        // failed creation explicitly before passing it to the stream API.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IntPtr Open(string model, string tokens)
        {
            var config = new SherpaOnnx.OfflineRecognizerConfig();
            config.ModelConfig.NeMoCtc.Model = model;
            config.ModelConfig.Tokens = tokens;
            config.ModelConfig.ModelType = "nemo_ctc";
            config.ModelConfig.Provider = "cpu";
            config.ModelConfig.NumThreads = 1;
            return Create(ref config);
        }

        // Only the verifier needs an extra CPU worker on larger machines.
        // Each recognition still uses a single stream per engine.
        // It shares the verified CPU runtime and has no input device of its own.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IntPtr OpenVerifier(string root)
        {
            var config = new SherpaOnnx.OfflineRecognizerConfig();
            // This pinned Zipformer is an offline transducer. Auto-detection
            // first opens the whole encoder solely to inspect its metadata.
            config.ModelConfig.ModelType = "transducer";
            config.ModelConfig.Transducer.Decoder = Check(root, "speech/ronin-check-decoder.onnx",
                "683315A5D8C55BAD6CE7D74791D2955B27A944D7DBD21A17EAECF85872301EDF");
            config.ModelConfig.Transducer.Encoder = Check(root, "speech/ronin-check-encoder.onnx",
                "62BE226A7B28A38E82CC522184EE01C46751DF06BDD070DC9E1572A836EBBE78");
            config.ModelConfig.Transducer.Joiner = Check(root, "speech/ronin-check-joiner.onnx",
                "80160E45CCA71DD52F6B0A6D3D12BE18126F5308B2D4BA03F001300FEA377C64");
            config.ModelConfig.Tokens = Check(root, "speech/ronin-check-tokens.txt",
                "0EF7D736BF4DE3EF947292E4B119EF13F6808CD5F3AEC225A843A7135AC1C2CE");
            config.ModelConfig.Provider = "cpu";
            config.ModelConfig.NumThreads = Environment.ProcessorCount >= 8 ? 2 : 1;
            return Create(ref config);
        }

        private const string Api = "sherpa-onnx-c-api.dll";
        private const DllImportSearchPath Local = DllImportSearchPath.AssemblyDirectory |
            DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32;
        [DefaultDllImportSearchPaths(Local)]
        [DllImport(Api, EntryPoint="SherpaOnnxCreateOfflineRecognizer")]
        private static extern IntPtr Create(ref SherpaOnnx.OfflineRecognizerConfig config);
        [DefaultDllImportSearchPaths(Local)]
        [DllImport(Api, EntryPoint="SherpaOnnxDestroyOfflineRecognizer")]
        private static extern void Destroy(IntPtr handle);
        [DefaultDllImportSearchPaths(Local)]
        [DllImport(Api, EntryPoint="SherpaOnnxCreateOfflineStream")]
        private static extern IntPtr CreateStream(IntPtr handle);
        [DefaultDllImportSearchPaths(Local)]
        [DllImport(Api, EntryPoint="SherpaOnnxDecodeOfflineStream")]
        private static extern void Decode(IntPtr recognizerHandle, IntPtr streamHandle);

        private static string Read(IntPtr engine, float[] mono)
        {
            var handle = CreateStream(engine);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Could not open offline speech stream.");
            using (var stream = new SherpaOnnx.OfflineStream(handle))
            {
                stream.AcceptWaveform(16000, mono);
                Decode(engine, handle);
                return (stream.Result.Text ?? "").Trim().ToLowerInvariant();
            }
        }

        // A null result requests the original Windows/Whisper route. An empty
        // result means this utterance was examined and was not a command.
        internal static string Hear(byte[] pcm, CancellationToken token, CutInWindow window = null)
        {
            // The primary signals readiness just before releasing this lock.
            // Permit that hand-off, never queue behind another recognition.
            if (!ready || !Monitor.TryEnter(decoder, 4)) return null;
            try
            {
                token.ThrowIfCancellationRequested();
                if (!ready || recognizer == IntPtr.Zero) return null;
                var mono = new float[pcm.Length / 2];
                for (int i = 0; i < mono.Length; i++)
                    mono[i] = (short)(pcm[2*i] | pcm[2*i+1] << 8) / 32768f;
                string heard = Read(recognizer,mono);
                if (window != null) window.RetainPrefix = CutInPhrase.RequiresContext(heard);
                return CutInPhrase.Resolve(heard, pcm, mono, samples => Read(recognizer, samples), token,
                    verifier == IntPtr.Zero ? (Func<float[],string>)null : samples => Read(verifier, samples));
            }
            catch (Exception e)
            {
                if (!OptionalFailure(e)) throw;
                Close();
                return null;
            }
            finally { Monitor.Exit(decoder); }
        }
    }
}
