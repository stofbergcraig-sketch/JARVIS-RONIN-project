using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Windows.Foundation;
using Windows.Media.Devices;

namespace Hermes.Platform
{
    // Separate from normal dictation. Only the echo-cancelled interruption stream reaches the decoder.
    internal sealed class EchoCapture : IDisposable
    {
        private const int Samples = EchoProcessor.FrameSamples;
        private readonly CancellationTokenSource lifetime;
        internal readonly LivePcmStream Stream;
        private readonly WaveInEvent microphone;
        private readonly WasapiCapture speakers;
        private readonly BufferedWaveProvider speakerBuffer;
        private readonly ISampleProvider reference;
        private readonly EchoProcessor processor;
        private readonly object audioGate = new object();
        private readonly MicrophoneTuning tuning=MicrophoneTuning.Current;
        private readonly short[] render = new short[Samples], input = new short[Samples], clean = new short[Samples];
        private readonly float[] renderFloat = new float[Samples];
        private readonly byte[] pendingMicrophone = new byte[4 * Samples * sizeof(short)];
        private int microphoneHead;
        private readonly TypedEventHandler<object, DefaultAudioCaptureDeviceChangedEventArgs> captureChanged;
        private readonly TypedEventHandler<object, DefaultAudioRenderDeviceChangedEventArgs> renderChanged;
        private bool closed;

        internal readonly CutInEvidence Evidence;

        internal EchoCapture(CancellationToken token, bool checkStopEcho = false)
        {
            VoicePolicy.RequireLiveAudio();
            if (checkStopEcho) Evidence = new CutInEvidence();
            lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            Stream = new LivePcmStream(lifetime.Token);
            try
            {
                processor = new EchoProcessor();
                microphone = new WaveInEvent { DeviceNumber = tuning.Number(), WaveFormat = new WaveFormat(16000, 16, 1),
                    BufferMilliseconds = 30 };
                using (var endpoint = WasapiLoopbackCapture.GetDefaultLoopbackCaptureDevice())
                    speakers = new RenderLoopback(endpoint);
                var format = speakers.WaveFormat as WaveFormatExtensible;
                speakerBuffer = new BufferedWaveProvider(format == null ? speakers.WaveFormat : format.ToStandardWaveFormat()) {
                    BufferDuration = TimeSpan.FromMilliseconds(180), DiscardOnBufferOverflow = true
                };
                var sampleSource = speakerBuffer.ToSampleProvider();
                if (sampleSource.WaveFormat.Channels == 2) sampleSource = new StereoToMonoSampleProvider(sampleSource);
                if (sampleSource.WaveFormat.Channels != 1) throw new NotSupportedException("Use a mono or stereo audio output.");
                reference = new WdlResamplingSampleProvider(sampleSource, 16000);

                speakers.DataAvailable += (_, e) => speakerBuffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
                speakers.RecordingStopped += (_, __) => Abort();
                microphone.RecordingStopped += (_, __) => Abort();
                microphone.DataAvailable += (_, e) => Process(e);
                captureChanged = (_, __) => Abort();
                renderChanged = (_, __) => Abort();
                MediaDevice.DefaultAudioCaptureDeviceChanged += captureChanged;
                MediaDevice.DefaultAudioRenderDeviceChanged += renderChanged;
                speakers.StartRecording();
                microphone.StartRecording();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal CancellationToken Token { get { return lifetime.Token; } }

        private void Process(WaveInEventArgs data)
        {
            lock (audioGate)
            {
                if (closed || Token.IsCancellationRequested) return;
                // waveIn is configured for 30 ms, an exact multiple of WebRTC's 10 ms frame.
                int frameBytes = Samples * sizeof(short);
                var output = new byte[data.BytesRecorded / frameBytes * frameBytes];
                for (int offset = 0; offset < output.Length; offset += frameBytes)
                {
                    int count = reference.Read(renderFloat, 0, Samples);
                    for (int i = 0; i < Samples; i++)
                        render[i] = i < count ? (short)(Math.Max(-1f, Math.Min(1f, renderFloat[i])) * short.MaxValue) : (short)0;

                    // The mic callback can arrive before its render reference. Give the loopback
                    // a few frames to arrive ahead of the matching captured microphone samples.
                    Buffer.BlockCopy(pendingMicrophone, microphoneHead, input, 0, frameBytes);
                    Buffer.BlockCopy(data.Buffer, offset, pendingMicrophone, microphoneHead, frameBytes);
                    microphoneHead = (microphoneHead + frameBytes) % pendingMicrophone.Length;
                    if (!processor.Process(render, input, clean))
                    {
                        Abort();
                        return;
                    }
                    if (Evidence != null) Evidence.Observe(render, input, clean);
                    Buffer.BlockCopy(clean, 0, output, offset, frameBytes);
                }
                // Keep raw echo comparisons at unity gain.
                tuning.Adjust(output,output.Length);
                if (output.Length > 0 && !Stream.Offer(output))
                    Abort();
            }
        }

        private void Abort()
        {
            try { lifetime.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            if (closed) return;
            lock (audioGate) closed = true;
            Abort();
            if (captureChanged != null) MediaDevice.DefaultAudioCaptureDeviceChanged -= captureChanged;
            if (renderChanged != null) MediaDevice.DefaultAudioRenderDeviceChanged -= renderChanged;
            if (microphone != null) microphone.Dispose();
            if (speakers != null) speakers.Dispose();
            if (processor != null) processor.Dispose();
            Stream.Dispose();
            lifetime.Dispose();
        }

        private sealed class RenderLoopback : WasapiCapture
        {
            // The default loopback polls half a 100 ms buffer, leaving the mic and render
            // streams badly misaligned at playback startup and after render underruns.
            internal RenderLoopback(MMDevice endpoint) : base(endpoint, false, 20) { }
            protected override AudioClientStreamFlags GetAudioClientStreamFlags() { return AudioClientStreamFlags.Loopback; }
        }
    }

    internal sealed class EchoProcessor : IDisposable
    {
        // The native ABI and file name do not follow the product branding.
        // Capability detection and interop must resolve the same bridge.
        internal const string BridgeFile = "hermes-echo.dll";
        internal const int FrameSamples = 160;
        private readonly IntPtr processor = hermes_echo_create();
        private readonly SpeakerPath path = new SpeakerPath();
        private readonly ResidualEcho residual = new ResidualEcho();

        [DllImport(BridgeFile, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32 |
            DllImportSearchPath.UseDllDirectoryForDependencies)]
        private static extern IntPtr hermes_echo_create();
        [DllImport(BridgeFile, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32 |
            DllImportSearchPath.UseDllDirectoryForDependencies)]
        private static extern int hermes_echo_process(IntPtr state, short[] render, short[] input, [Out] short[] clean);
        [DllImport(BridgeFile, CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32 |
            DllImportSearchPath.UseDllDirectoryForDependencies)]
        private static extern void hermes_echo_destroy(IntPtr state);

        internal EchoProcessor()
        {
            if (processor == IntPtr.Zero) throw new InvalidOperationException("Could not start WebRTC echo cancellation.");
        }

        internal bool Process(short[] render, short[] input, short[] clean)
        {
            if (hermes_echo_process(processor, render, input, clean) != 0) return false;
            if (residual.Matches(render, clean)) Array.Clear(clean, 0, clean.Length);
            path.Process(render, input, clean);
            return true;
        }

        public void Dispose() { hermes_echo_destroy(processor); }
    }


    // A word in the reply is not a veto on a separate person saying Stop.
    // Reuse the loopback reference and compare the *raw* input too. Publish
    // just frame flags. The decoder must see evidence from the very same
    // candidate, not an earlier voice or audio queued behind it.
    internal sealed class CutInEvidence
    {
        private readonly ResidualEcho original = new ResidualEcho();
        private readonly byte[] history = new byte[1024];
        private int frames;

        internal void Observe(short[] render, short[] input, short[] clean)
        {
            bool echo = original.Matches(render, input);
            double output = 0, raw = 0, kept = 0;
            for (int i = 0; i < clean.Length; i++)
            {
                output += (double)render[i] * render[i];
                raw += (double)input[i] * input[i];
                kept += (double)clean[i] * clean[i];
            }
            int value = output >= render.Length * 40.0 * 40 ? 1 : 0;
            if (kept >= clean.Length * 140.0 * 140 && raw >= input.Length * 140.0 * 140)
                value |= echo ? 2 : 4;
            lock (history) history[frames++ % history.Length] = (byte)value;
        }

        internal bool Independent(int end, int count)
        {
            lock (history)
            {
                if (end > frames || count < 18 || count > end || end-count < frames-history.Length) return false;
                int reference = 0, other = 0, same = 0;
                // Allow 300 ms for delayed speaker playback. Compare input only
                // inside the candidate, excluding the final 100 ms of quiet.
                for (int i = Math.Max(0, end-count-30); i < end; i++)
                {
                    int sample = history[i % history.Length];
                    if ((sample & 1) != 0) reference++;
                    if (i < end-count || i >= end-10) continue;
                    if ((sample & 4) != 0) other++;
                    if ((sample & 2) != 0) same++;
                }
                return reference >= 4 && other >= 7 && other > same;
            }
        }
    }

    // WebRTC can leak a recognisable last syllable during convergence or a
    // change in speaker delay. Suppress only residual audio that still closely
    // follows the *waveform* of the render reference, never volume alone.
    internal sealed class ResidualEcho
    {
        // 16 kHz to 2 kHz for comparison only. Keep 30 ms of cleaned mic and
        // allow 320 ms for delayed wireless audio and speaker tails. No allocations in the capture callback.
        private const int Frame = 20, Window = 3 * Frame, Lag = 32 * Frame;
        private readonly double[] reference = new double[Lag + Window];
        private readonly double[] microphone = new double[Window];
        private int frames;

        internal bool Matches(short[] render, short[] clean)
        {
            Array.Copy(reference, Frame, reference, 0, reference.Length - Frame);
            Array.Copy(microphone, Frame, microphone, 0, Window - Frame);
            for (int i = 0; i < Frame; i++)
            {
                int a = 0, b = 0;
                for (int j = i * 8; j < (i + 1) * 8; j++) { a += render[j]; b += clean[j]; }
                reference[reference.Length - Frame + i] = a / 8d;
                microphone[Window - Frame + i] = b / 8d;
            }
            if (frames < 3 && ++frames < 3) return false;
            double inputPower = 0, referencePower = 0;
            for (int i = 0; i < Window; i++)
            {
                inputPower += microphone[i] * microphone[i];
                referencePower += reference[i] * reference[i];
            }
            if (inputPower < Window * 60 * 60) return false;
            for (int i = 0; i <= Lag; i++)
            {
                if (referencePower > Window * 30 * 30)
                {
                    double dot = 0;
                    for (int j = 0; j < Window; j++) dot += microphone[j] * reference[i+j];
                    if (dot * dot > .72 * .72 * inputPower * referencePower) return true;
                }
                if (i < Lag) referencePower += reference[i+Window] * reference[i+Window] - reference[i] * reference[i];
            }
            return false;
        }
    }
}
