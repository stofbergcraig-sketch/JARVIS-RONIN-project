using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Hermes.Core;
using Windows.Foundation;
using Windows.Media.Devices;

namespace Hermes.Platform
{
    internal sealed class MicrophoneChangedException : IOException
    {
        internal MicrophoneChangedException() : base("The default Windows microphone changed.") { }
    }

    internal static class SpeechMicrophone
    {
        // Keep 300 ms of pre-roll, including quiet consonants before speech crosses the threshold.
        // Durations count recorded samples so a slow UI cannot shorten the utterance.
        internal static async Task<byte[]> Record(CancellationToken token, Action<string> status, Action<int> level,
            Action<byte[]> onQuiet, Action onResumed, Task release = null, Guid trace = default(Guid))
        {
            if (release != null && release.IsCompleted) return null;
            VoicePolicy.RequireLiveAudio();
            var tuning=MicrophoneTuning.Current;
            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var activity = SpeechActivity.Open())
            using (var input = new WaveInEvent { DeviceNumber = tuning.Number(), WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 32 })
            using (var pcm = new MemoryStream())
            using (var clock = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                object gate = new object();
                var before = new byte[9600];
                int head = 0, stored = 0;
                var endpoint = new SpeechEndpoint(tuning);
                bool useClassifier = activity != null;
                long lastVoice = 0;
                bool sentPrefix = false, prefixCurrent = false;
                input.DataAvailable += (_, e) => {
                    lock (gate)
                    {
                        if (finished.Task.IsCompleted || (release != null && release.IsCompleted) || e.BytesRecorded < 2) return;
                        tuning.Adjust(e.Buffer,e.BytesRecorded);
                        double squares = 0;
                        for (int i = 0; i + 1 < e.BytesRecorded; i += 2)
                        {
                            double sample = (short)(e.Buffer[i] | e.Buffer[i + 1] << 8);
                            squares += sample * sample;
                        }
                        double rms = Math.Sqrt(squares / (e.BytesRecorded / 2));
                        if (level != null) level((int)Math.Min(100, rms / 30));
                        bool wasTalking = endpoint.Talking;
                        int samples = e.BytesRecorded / 2;
                        bool speech;
                        bool? classified = null;
                        if (useClassifier)
                        {
                            useClassifier = activity.TryClassify(e.Buffer, samples, out speech);
                            if (useClassifier) classified = speech;
                        }
                        bool complete = endpoint.ObserveAudio(rms, samples, classified);
                        if (!wasTalking && endpoint.Talking)
                        {
                            int first = (head - stored + before.Length) % before.Length;
                            int count = Math.Min(stored, before.Length - first);
                            pcm.Write(before, first, count);
                            pcm.Write(before, 0, stored - count);
                            status("Recording · microphone active.");
                        }
                        if (endpoint.Talking)
                        {
                            if (endpoint.QuietSamples == 0) lastVoice = System.Diagnostics.Stopwatch.GetTimestamp();
                            pcm.Write(e.Buffer, 0, e.BytesRecorded);
                            // Start decoding during the endpoint grace period. A later syllable invalidates the prefix.
                            if (release == null && !sentPrefix && endpoint.HeardSpeech && endpoint.QuietSamples >= 3840)
                            {
                                sentPrefix = prefixCurrent = true;
                                onQuiet(LocalSpeech.Wave(pcm.ToArray(), 16000, true));
                            }
                            else if (prefixCurrent && endpoint.QuietSamples == 0)
                            {
                                prefixCurrent = false;
                                onResumed();
                            }
                            if ((release == null && complete) || pcm.Length >= 16000 * 2 * 18)
                                finished.TrySetResult(endpoint.HeardSpeech);
                        }
                        else
                        {
                            for (int i = 0; i < e.BytesRecorded; i++)
                            {
                                before[head] = e.Buffer[i];
                                head = (head + 1) % before.Length;
                            }
                            stored = Math.Min(before.Length, stored + e.BytesRecorded);
                        }
                    }
                };
                input.RecordingStopped += (_, e) => {
                    if (e.Exception != null) finished.TrySetException(e.Exception);
                    else finished.TrySetResult(false);
                };
                TypedEventHandler<object, DefaultAudioCaptureDeviceChangedEventArgs> changed =
                    (_, __) => finished.TrySetException(new MicrophoneChangedException());
                MediaDevice.DefaultAudioCaptureDeviceChanged += changed;
                try
                {
                    using (clock.Token.Register(() => finished.TrySetResult(false)))
                    {
                        token.ThrowIfCancellationRequested();
                        input.StartRecording();
                        status("Listening · microphone active.");
                        // End a silent turn promptly; a started utterance has its own sample limit.
                        using (var initial = new Timer(_ => {
                            lock (gate) { if (!endpoint.Talking) finished.TrySetResult(false); }
                        }, null, 6500, Timeout.Infinite))
                        {
                            clock.CancelAfter(TimeSpan.FromSeconds(24));
                            if (release != null && await Task.WhenAny(finished.Task, release).ConfigureAwait(false) == release)
                                lock (gate) { finished.TrySetResult(endpoint.HeardSpeech); }
                            bool ready = await finished.Task.ConfigureAwait(false);
                            token.ThrowIfCancellationRequested();
                            lock (gate)
                            {
                                if (!ready) return null;
                                if (lastVoice > 0) InteractionTiming.Mark(Stage.LastSpeech, trace, lastVoice);
                                InteractionTiming.Mark(Stage.Endpoint, trace);
                                if (release == null && endpoint.QuietSamples > 3840)
                                    pcm.SetLength(pcm.Length - (endpoint.QuietSamples - 3840) * 2L);
                                return LocalSpeech.Wave(pcm.ToArray(), 16000, true);
                            }
                        }
                    }
                }
                finally
                {
                    // Wait for an in-flight audio callback before disposing its classifier and PCM.
                    lock (gate) { finished.TrySetResult(false); }
                    MediaDevice.DefaultAudioCaptureDeviceChanged -= changed;
                    input.StopRecording();
                }
            }
        }
    }

    internal sealed class SpeechEndpoint
    {
        private readonly MicrophoneTuning tuning;
        internal SpeechEndpoint():this(MicrophoneTuning.Current){}
        internal SpeechEndpoint(MicrophoneTuning selected){tuning=selected;}
        internal static int EndSilenceMilliseconds { get { return VoicePolicy.Patient ? 2000 : 1100; } }
        private const int CalibrationSamples = 3200; // 200 ms
        private const int OnsetSamples = 1600; // 100 ms above the onset threshold
        private const int MinimumSpeechSamples = 3200;
        private double floor = 45;
        private double initialMinimum = double.MaxValue;
        private int calibrated, candidate, quiet, voiced;
        private bool classifierWasUsed, useEnergy;
        private double classifiedFloor = 45;
        private double speechPeak, steadyLevel;
        private int steadySamples;
        // Snapshot the preference for this utterance. Longer requests and resumed
        // speech get a wider pause window than a short, uninterrupted command.
        private readonly bool patient = VoicePolicy.Patient;
        private bool resumed;
        internal int EndSilenceSamples
        {
            get { return 16 * (patient ? 2000 : resumed || voiced >= 32000 ? 1350 : 800); }
        }

        internal bool Talking { get; private set; }
        internal bool HeardSpeech { get { return voiced >= MinimumSpeechSamples; } }
        internal int QuietSamples { get { return quiet; } }

        internal bool ObserveAudio(double rms, int samples, bool? classified)
        {
            if (classified.HasValue && !useEnergy)
            {
                classifierWasUsed = true;
                // Follow background changes only on frames the primary detector labels non-speech.
                if (!classified.Value && !Talking && rms >= 12 && rms <= 700)
                    classifiedFloor += .12 * (rms - classifiedFloor);
                return ObserveSpeech(classified.Value && (Talking || tuning.ClearVoice(rms)), samples);
            }

            if (!useEnergy)
            {
                useEnergy = true;
                if (classifierWasUsed)
                {
                    floor = classifiedFloor;
                    // A failed detector must not discard the beginning or end of this capture.
                    calibrated = CalibrationSamples;
                    if (!Talking) candidate = 0;
                }
            }
            return Observe(rms, samples);
        }

        internal bool Observe(double rms, int samples)
        {
            if (calibrated < CalibrationSamples)
            {
                if (rms >= 12) initialMinimum = Math.Min(initialMinimum, rms);
                if (initialMinimum != double.MaxValue) floor = initialMinimum;
                calibrated += samples;
                if (calibrated < CalibrationSamples)
                    return false;
            }

            if (!Talking)
            {
                if (rms <= tuning.Onset(Math.Max(115, floor * 2.4)))
                {
                    floor = 0.90 * floor + 0.10 * rms;
                    candidate = 0;
                    return false;
                }
                candidate += samples;
                if (candidate >= OnsetSamples)
                {
                    Talking = true;
                    voiced = candidate;
                    speechPeak = rms;
                }
                return false;
            }

            // Use a lower threshold after speech starts to retain quiet syllables and trailing consonants.
            if (rms > Math.Max(85, floor * 1.65))
            {
                speechPeak = Math.Max(speechPeak, rms);
                // Only learn a sustained, nearly flat rise well below the preceding speech.
                // Ignore soft tails, short syllables and high-energy runs. This is an
                // energy fallback rather than a second speech classifier.
                if (rms >= Math.Max(115, floor * 1.8) && rms <= Math.Min(320, speechPeak * .55))
                {
                    if (steadySamples == 0 || Math.Abs(rms - steadyLevel) > Math.Max(8, steadyLevel * .07))
                    {
                        steadyLevel = rms;
                        steadySamples = 0;
                    }
                    steadySamples += samples;
                    if (steadySamples >= 12800) // 800 ms
                    {
                        floor = Math.Max(floor, steadyLevel);
                        voiced = Math.Max(0, voiced - (steadySamples - samples));
                        quiet += steadySamples;
                        steadySamples = 0;
                        return quiet >= EndSilenceSamples;
                    }
                }
                else steadySamples = 0;
                voiced += samples;
                if (quiet >= 6400) resumed = true;
                quiet = 0;
            }
            else
            {
                steadySamples = 0;
                quiet += samples;
            }

            return quiet >= EndSilenceSamples;
        }

        internal bool ObserveSpeech(bool isSpeech, int samples)
        {
            candidate = isSpeech ? candidate + samples : 0;
            if (!Talking)
            {
                if (candidate >= OnsetSamples)
                {
                    voiced = candidate;
                    Talking = true;
                }
                return false;
            }

            // Treat isolated classifier positives as noise. Sustained speech resets the pause,
            // with the pre-roll and recorded samples retaining quiet syllables in between.
            if (candidate >= OnsetSamples)
            {
                voiced += candidate - OnsetSamples < samples ? candidate : samples;
                if (quiet >= 6400) resumed = true;
                quiet = 0;
            }
            else quiet += samples;
            return quiet >= EndSilenceSamples && candidate == 0;
        }
    }
}
