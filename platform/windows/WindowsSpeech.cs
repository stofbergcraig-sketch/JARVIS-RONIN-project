using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Threading;
using System.Text.RegularExpressions;
using System.Security;
using System.Threading.Tasks;
using Hermes.Core;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.Devices;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace Hermes.Platform
{
    internal static class WindowsSpeech
    {
        internal static readonly string[] WakePhrases = { RoninIdentity.FullWake, RoninIdentity.Spoken };
        // Standby alternatives are rejection hypotheses, never addresses.
        // Without competitors SAPI forces other two-syllable names into a wake.
        internal static readonly string[] WakeDistractors = { "Ronan", "Roland", "Rowan", "rolling", "running", "roll in", "run in" };
        private static void LoadWakeDistractors(SpeechRecognitionEngine recognizer, CultureInfo culture)
        {
            var alternatives = new GrammarBuilder { Culture = culture };
            alternatives.Append("hey", 0, 1);
            alternatives.Append(new Choices(WakeDistractors));
            recognizer.LoadGrammar(new Grammar(alternatives) { Name = "exclude" });
        }

        private static readonly string[] Interruptions = { "hang on", "hold on", "stop", "cancel that", "oi", "oy", "wait" };
        // Give near matches a real grammar choice. Forcing "how long?" into
        // the seven trigger words can otherwise stop a reply over speaker echo.
        private static readonly string[] InterruptionCandidates = Interruptions.Concat(
            new[] { "wait only page one", "wait only page two", "wait only page three", "wait only page four",
                "wait only page five", "wait only page six", "wait only page seven", "wait only page eight" }).Concat(
            new[] { RoninIdentity.FullWake, "how long", "go on", "boy" }).ToArray();
        private static readonly string[] AddressedInterruptions = {
            RoninIdentity.Spoken + " stop", RoninIdentity.FullWake + " stop",
            RoninIdentity.Spoken + " hang on", RoninIdentity.FullWake + " hang on"
        };
        private static readonly string[] ShortCandidates = InterruptionCandidates.Where(p => p != "wait").ToArray();
        private static readonly string[] OpenVowelCandidates = ShortCandidates.Where(p => p != "boy").ToArray();
        private static readonly string[] WakeAppCommands = LocalIntents.SpokenDestinations.Select(alias => "open " + alias)
            .Concat(new[] { "open disney", "open microsoft teams", "open brave browser", "open prime video" })
            .Concat(LocalIntents.SpokenCloseCommands).Concat(FilmProtocols.WakeCommands)
            .Concat(SettingsSpeech.WakeCommands).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        private const int MaximumTranscript = 240;
        private const int MaximumSpokenChars = 620;
        private const float WakeConfidence = 0.72f;
        private const float DictationConfidence = 0.46f;

        internal static bool HasRecognizer
        {
            get
            {
                try { return ChooseRecognizer() != null; }
                catch (InvalidOperationException) { return false; }
                catch (ExternalException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        internal static IList<VoiceOption> GetVoices()
        {
            try
            {
                return SpeechSynthesizer.AllVoices.Select(voice => new VoiceOption(voice)).ToList();
            }
            catch (ExternalException) { return new List<VoiceOption>(); }
            catch (InvalidOperationException) { return new List<VoiceOption>(); }
            catch (UnauthorizedAccessException) { return new List<VoiceOption>(); }
        }

        internal static VoiceOption SelectVoice(IList<VoiceOption> voices, string selectedName)
        {
            if (!string.IsNullOrWhiteSpace(selectedName))
            {
                var selected = voices.FirstOrDefault(voice => string.Equals(voice.Name, selectedName, StringComparison.OrdinalIgnoreCase));
                return selected;
            }
            return voices
                .OrderByDescending(voice => voice.Name == "Microsoft George")
                .ThenByDescending(voice => voice.Language.Equals("en-GB", StringComparison.OrdinalIgnoreCase) && voice.Male)
                .ThenByDescending(voice => voice.Language.Equals("en-GB", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(voice => voice.Language.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();
        }

        private static int interruptionPrimed;

        // The first recogniser in a process loads speech libraries and the
        // interruption grammar. Do that during synthesis on silent PCM only.
        internal static void PrimeInterruptions()
        {
            if (Interlocked.Exchange(ref interruptionPrimed, 1) != 0) return;
            Task.Run(async () =>
            {
                try
                {
                    var recognizer = ChooseRecognizer();
                    if (recognizer == null) return;
                    using (var timeout = new CancellationTokenSource(1200))
                    using (var silent = new MemoryStream(LocalSpeech.Wave(new byte[6400], 16000), false))
                        await RecognizeDesktop(recognizer, true, timeout.Token, delegate { }, silent,
                            false, null, null, true, null, completedPhrase: true).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (InvalidOperationException) { }
                catch (ExternalException) { }
                catch (UnauthorizedAccessException) { }
                catch (NotSupportedException) { }
                catch (ArgumentException) { }
            });
        }

        internal static async Task<AudioOutcome> Recognize(bool wake, CancellationToken token, Action<string> status,
            Stream fixture = null, bool commandsOnly = false, Action<int> inputLevel = null, string[] approvedApps = null,
            bool speaking = false, Action<string> caption = null, Task release = null,
            Func<string, bool> onInterrupted = null, Guid trace = default(Guid), bool completedPhrase = false,
            BusyRoom speaker = null, bool replayVowel = false, Action<byte[]> preview = null)
        {
            token.ThrowIfCancellationRequested();
            if (fixture == null) VoicePolicy.RequireLiveAudio();
            // Stop remains a universal safety control. Every subsequent command, including
            // after an interruption or an accepted wake, needs its own speaker check.
            bool verify = !speaking && speaker != null && speaker.Enabled;
            if (verify)
            {
                if (speaker.Invalid) return new AudioOutcome(null, "Busy Room profile unreadable. Delete it in Voice settings.", true);
                try { speaker.Prepare(token); }
                catch (Exception error)
                {
                    if (!BusyRoom.Recoverable(error)) throw;
                    return new AudioOutcome(null, "Busy Room engine unavailable. Check Voice settings or type instead.", true);
                }
                if (!wake)
                {
                    var capture = fixture == null ?
                        await SpeechMicrophone.Record(token, status, inputLevel, delegate { }, delegate { }, release, trace).ConfigureAwait(false) :
                        LocalSpeech.DictationWave(fixture);
                    if (capture == null) return new AudioOutcome(null, "Busy Room · no clear speech.");
                    try
                    {
                        status("Busy Room · checking voice locally.");
                        if (!speaker.Accept(capture, false, token))
                            return new AudioOutcome(null, "Busy Room · voice unconfirmed. Try a longer phrase.");
                        if(preview!=null && fixture==null)preview(capture);
                        if (!commandsOnly && LocalSpeech.HasDictation)
                            return await LocalSpeech.DecodeLive(capture, status, token).ConfigureAwait(false);
                        using (var audio = new MemoryStream(capture, false))
                            return await Recognize(false, token, status, audio, commandsOnly, approvedApps: approvedApps).ConfigureAwait(false);
                    }
                    finally { Array.Clear(capture, 0, capture.Length); }
                }
            }
            if (!wake && !commandsOnly && LocalSpeech.HasDictation)
                return await LocalSpeech.Recognize(fixture, token, status, inputLevel, release, trace, preview).ConfigureAwait(false);
            if (!wake && fixture == null && release != null)
            {
                var captured = await SpeechMicrophone.Record(token, status, inputLevel, delegate { }, delegate { }, release, trace).ConfigureAwait(false);
                if (captured == null) return new AudioOutcome(null, "I didn't hear clear speech. Hold the orb while you speak.");
                if(preview!=null)preview(captured);
                using (var audio = new MemoryStream(captured, false))
                    return await Recognize(false, token, status, audio, commandsOnly, approvedApps: approvedApps).ConfigureAwait(false);
            }
            RecognizerInfo info = null;
            try { info = ChooseRecognizer(); }
            catch (InvalidOperationException) { if (fixture != null) throw; }
            catch (ExternalException) { if (fixture != null) throw; }
            catch (UnauthorizedAccessException) { if (fixture != null) throw; }
            if (info != null)
            {
                bool started = false;
                try
                {
                    RecognizedAudio spokenWake = null;
                    var outcome = await RecognizeDesktop(info, wake, token, message =>
                    {
                        started = true;
                        status(message);
                    }, fixture, commandsOnly, inputLevel, approvedApps, speaking, caption,
                        onInterrupted: onInterrupted, completedPhrase: completedPhrase,
                        wakeAudio: verify ? new Action<RecognizedAudio>(clip => spokenWake = clip) : null).ConfigureAwait(false);
                    if (verify && outcome.Woke)
                    {
                        if (spokenWake == null) return new AudioOutcome(null, "Busy Room · wake audio unavailable.", true);
                        using (var buffer = new MemoryStream())
                        {
                            spokenWake.WriteToWaveStream(buffer);
                            buffer.Position = 0;
                            var wave = LocalSpeech.DictationWave(buffer);
                            try
                            {
                                if (!speaker.Accept(wave, true, token))
                                    return new AudioOutcome(null, "Busy Room · wake ignored.");
                            }
                            finally { Array.Clear(wave, 0, wave.Length); }
                        }
                    }
                    // In the UK grammar adding “wait” can make SAPI reject a short “oi”.
                    // Retry only finished, bounded clips, without opening a second device.
                    if (speaking && completedPhrase && !outcome.Woke && fixture is MemoryStream &&
                        fixture.CanSeek && fixture.Length <= (replayVowel ? 49000 : 40000) && !token.IsCancellationRequested)
                    {
                        fixture.Position = 0;
                        return await RecognizeDesktop(info, wake, token, status, fixture, commandsOnly, inputLevel,
                            approvedApps, speaking, caption, onInterrupted: onInterrupted, completedPhrase: true,
                            retryShort: true, openVowel: replayVowel || HasVowelOnset((MemoryStream)fixture)).ConfigureAwait(false);
                    }
                    if (!wake || speaking || fixture != null || !outcome.MicrophoneFailed || outcome.MicrophoneChanged)
                        return outcome;
                }
                catch (InvalidOperationException)
                {
                    if ((started && (!wake || speaking)) || fixture != null) throw;
                }
                catch (COMException error)
                {
                    const int ClassNotRegistered = unchecked((int)0x80040154);
                    if (fixture != null || speaking || (!wake && (started || error.ErrorCode != ClassNotRegistered))) throw;
                }
            }
            if (speaking) return new AudioOutcome(null, null);
            if (verify) return new AudioOutcome(null, "Busy Room requires Windows speech recognition for wake. Use Talk or type.", true);
            if(fixture==null && MicrophoneTuning.Current.Custom)
                return new AudioOutcome(null,"This input needs Windows desktop speech recognition. Check Microphone calibration.",true);
            return fixture == null ? await WindowsCommandRecognition.Recognize(wake, token, status, approvedApps).ConfigureAwait(false) :
                new AudioOutcome(null, "No offline Windows dictation recogniser is available for the waveform fixture.", true);
        }

        private static bool HasVowelOnset(MemoryStream clip)
        {
            using (var reader = new NAudio.Wave.WaveFileReader(new MemoryStream(clip.ToArray(), false)))
            {
                var format = reader.WaveFormat;
                if (format.SampleRate != 16000 || format.Channels != 1 || format.BitsPerSample != 16) return false;
                var pcm = new byte[reader.Length];
                return reader.Read(pcm, 0, pcm.Length) == pcm.Length && InterruptionVowel.OpenOnset(pcm);
            }
        }

        private static async Task<AudioOutcome> RecognizeDesktop(RecognizerInfo info, bool wake, CancellationToken token,
            Action<string> status, Stream fixture, bool commandsOnly, Action<int> inputLevel, string[] approvedApps,
            bool speaking, Action<string> caption, bool fastCommand = false, Func<string, bool> onInterrupted = null,
            bool completedPhrase = false, bool retryShort = false, Action<RecognizedAudio> wakeAudio = null, bool openVowel = false)
        {
            using (var engine = new SpeechRecognitionEngine(info.Id))
            {
                if (fastCommand) ConfigureFastCommands(engine, info.Culture);
                else ConfigureRecognizer(engine, info.Culture, wake, commandsOnly, approvedApps, speaking, retryShort, openVowel);
                var completed = Signal<RecognizeCompletedEventArgs>();
                var interrupted = Signal<bool>();
                var deviceChanged = Signal<bool>();
                var activation = Signal<AudioOutcome>();
                Task pendingGreeting = Task.FromResult(false);
                engine.RecognizeCompleted += (_, result) => completed.TrySetResult(result);
                if (wake)
                {
                    if (!speaking && !VoicePolicy.StrictWake)
                    {
                        bool enrolled = wakeAudio != null;
                        // A competing voice can make the long action grammar win over
                        // the greeting. Recheck at most one short utterance at a time.
                        Action<RecognitionResult> retry = result => {
                            if (result == null || result.Audio == null || activation.Task.IsCompleted ||
                                token.IsCancellationRequested || !pendingGreeting.IsCompleted ||
                                result.Audio.Duration.TotalMilliseconds < 320 || result.Audio.Duration.TotalSeconds > 2.5) return;
                            if (!LocalSpeech.HasDictation || !NeedsWakeCheck(result)) return;
                            var clip = result.Audio;
                            pendingGreeting = Task.Run(async () => {
                                try
                                {
                                    if (token.IsCancellationRequested || activation.Task.IsCompleted) return;
                                    // When every alleged action word is below the confidence
                                    // floor, isolate the address. Never pass those words on.
                                    var address=result.Words.Count>2
                                        ? result.GetAudioForWordRange(result.Words[0],result.Words[1]) : clip;
                                    if (result.Words.Count>2 && !CoversAddress(clip,address)) return;
                                    if (!await ConfirmNoisyGreeting(address,token,result.Words.Count>2).ConfigureAwait(false) || VoicePolicy.StrictWake)
                                        return;
                                    lock (activation)
                                    {
                                        if (token.IsCancellationRequested || activation.Task.IsCompleted || completed.Task.IsCompleted && fixture == null) return;
                                        if (enrolled) wakeAudio(clip);
                                        activation.TrySetResult(new AudioOutcome(null,"Wake detected.",false,true));
                                    }
                                }
                                catch (Exception error)
                                {
                                    if (!(error is OperationCanceledException || error is InvalidOperationException ||
                                        error is ArgumentException || error is ExternalException || error is IOException))
                                        activation.TrySetResult(new AudioOutcome(null,"Unable to verify the greeting.",true));
                                }
                            });
                        };
                        engine.SpeechRecognitionRejected += (_, evt) => retry(evt.Result);
                        engine.SpeechRecognized += (_, evt) => retry(evt.Result);
                    }
                    engine.SpeechRecognized += (_, match) =>
                    {
                        if (!speaking && !VoicePolicy.StrictWake && LocalSpeech.HasDictation && NeedsWakeCheck(match.Result)) return;
                        if (match.Result.Grammar.Name == "exclude") return;
                        // Compound commands also need a reliable address. A high
                        // confidence verb cannot rescue an uncertain name.
                        if (!speaking && match.Result.Words.Count > 2 && match.Result.Words.Take(
                            match.Result.Text.StartsWith("all right ", StringComparison.OrdinalIgnoreCase) ? 3 :
                            match.Result.Text.StartsWith(RoninIdentity.Spoken+" ",StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                            .Any(w => w.Confidence < .66f)) return;
#if LEGACY_PROVIDER_TESTS
                        if (!speaking && Environment.GetEnvironmentVariable("RONIN_TEST_WAKE") == "1")
                            Console.WriteLine("SAPI · confidence {0:F3}, words {1}",match.Result.Confidence,String.Join(",",match.Result.Words.Select(x=>x.Confidence.ToString("F3"))));
#endif
                        string command = speaking ? null : WakeAppCommand(match.Result.Text, match.Result.Confidence);
                        if (command == null && !speaking && !VoicePolicy.StrictWake && !commandsOnly &&
                            LocalSpeech.HasDictation && match.Result.Audio != null &&
                            match.Result.Audio.Duration.TotalMilliseconds >= 650 && match.Result.Audio.Duration.TotalSeconds <= 4 &&
                            ((match.Result.Confidence >= .60f && Regex.IsMatch(match.Result.Text,
                                @"\A(?:hey )?ronin (?:start|stop|enter) dream mode\z",RegexOptions.IgnoreCase)) ||
                                LocalSpeech.MusicCandidate(match.Result.Text)) &&
                            pendingGreeting.IsCompleted && !activation.Task.IsCompleted && !token.IsCancellationRequested)
                        {
                            var phraseAudio = match.Result.Audio;
                            pendingGreeting = Task.Run(async () => {
                                try
                                {
                                    using (var buffer = new MemoryStream())
                                    {
                                        phraseAudio.WriteToWaveStream(buffer);
                                        buffer.Position = 0;
                                        var checkedCommand = await LocalSpeech.VerifyShortWake(LocalSpeech.DictationWave(buffer),match.Result.Text,token).ConfigureAwait(false);
                                        if (checkedCommand == null || token.IsCancellationRequested) return;
                                        lock (activation)
                                        {
                                            if (activation.Task.IsCompleted || (completed.Task.IsCompleted && fixture==null)) return;
                                            if (wakeAudio != null) wakeAudio(phraseAudio);
                                            activation.TrySetResult(new AudioOutcome(checkedCommand,"Wake detected.",false,true));
                                        }
                                    }
                                }
                                catch (Exception error)
                                {
                                    if (!(error is OperationCanceledException || error is InvalidOperationException ||
                                        error is ArgumentException || error is ExternalException || error is IOException))
                                        throw;
                                }
                            });
                            return;
                        }
                        // A truncated snapshot can sound like a short command. Only allow
                        // the phrase-specific thresholds after a detected pause.
                        if (speaking && !completedPhrase && match.Result.Confidence < .85f) return;
                        if (retryShort && (match.Result.Confidence < .80f ||
                            !(match.Result.Text == "oi" || match.Result.Text == "oy" || match.Result.Text == "stop"))) return;
                        // Only the full, standalone two-word greeting can use evidence
                        // from the enrolled speaker. No one-word or action shortcuts.
                        bool checkOwner = wakeAudio != null && !speaking && !VoicePolicy.StrictWake &&
                            match.Result.Text.Equals(RoninIdentity.FullWake,StringComparison.OrdinalIgnoreCase) &&
                            match.Result.Confidence >= .60f;
                        if (command == null && !checkOwner && !IsWake(match.Result.Text, match.Result.Confidence, speaking)) return;
                        // A small grammar may spot a cue within residual playback at a
                        // sentence break. Only act on a complete, isolated utterance.
                        // Read a snapshot without moving SAPI's stream position.
                        var clip = fixture as MemoryStream;
                        if (speaking && clip != null && match.Result.Audio != null)
                        {
                            using (var snapshot = new MemoryStream(clip.ToArray(), false))
                                if (!CoversSpeech(snapshot, match.Result.Audio.AudioPosition, match.Result.Audio.Duration, true))
                                    return;
                        }
                        if (speaking && onInterrupted != null && !onInterrupted(match.Result.Text)) return;
                        lock (activation)
                        {
                            if (activation.Task.IsCompleted) return;
                            if (wakeAudio != null) wakeAudio(match.Result.Audio);
                            activation.TrySetResult(new AudioOutcome(command, "Wake detected.", false, true));
                        }
                    };
                }
                else
                {
                    engine.SpeechDetected += (_, __) => status("Recording · microphone active.");
                    if (caption != null)
                        engine.SpeechHypothesized += (_, update) => caption(update.Result.Text);
                    if (inputLevel != null && fixture == null)
                    {
                        var clock = Stopwatch.StartNew();
                        engine.AudioLevelUpdated += (_, value) =>
                        {
                            if (clock.ElapsedMilliseconds < 62)
                                return;
                            clock.Restart();
                            inputLevel(value.AudioLevel);
                        };
                    }
                }

                TypedEventHandler<object, DefaultAudioCaptureDeviceChangedEventArgs> captureDevice =
                    (_, __) => deviceChanged.TrySetResult(true);
                bool ownsCapture = fixture == null;
                RecognitionInput selectedInput=null;
                if (ownsCapture)
                    MediaDevice.DefaultAudioCaptureDeviceChanged += captureDevice;
                try
                {
                    if (fixture==null && MicrophoneTuning.Current.Custom)
                        selectedInput=new RecognitionInput(engine,MicrophoneTuning.Current,token);
                    else if (fixture == null)
                        engine.SetInputToDefaultAudioDevice();
                    else
                        engine.SetInputToWaveStream(fixture);
                    token.ThrowIfCancellationRequested();
                    using (token.Register(() => interrupted.TrySetResult(true)))
                    {
                        engine.RecognizeAsync(wake ? RecognizeMode.Multiple : RecognizeMode.Single);
                        status(wake ? "Wake listening · microphone active." :
                            commandsOnly ? "Listening for a local command · microphone active." : "Listening · microphone active.");
                        using (var timer = new CancellationTokenSource())
                        {
                            Task deadline = wake && fixture == null ? activation.Task :
                                Task.Delay(TimeSpan.FromSeconds(wake ? 3 : 14), timer.Token);
                            Task first = await Task.WhenAny(completed.Task, interrupted.Task, deviceChanged.Task,
                                wake ? activation.Task : deadline, deadline).ConfigureAwait(false);
                            timer.Cancel();
                            if (first != completed.Task)
                            {
                                await CancelRecognition(engine, completed.Task).ConfigureAwait(false);
                                token.ThrowIfCancellationRequested();
                                if (first == deviceChanged.Task)
                                    return AudioOutcome.DefaultMicrophoneChanged();
                                if (wake && first == activation.Task)
                                    return await activation.Task.ConfigureAwait(false);
                                return new AudioOutcome(null, "Listening timed out. Press Talk to try again.");
                            }
                        }
                    }

                    token.ThrowIfCancellationRequested();
                    var outcome = await completed.Task.ConfigureAwait(false);
                    if (fixture!=null && !activation.Task.IsCompleted) await pendingGreeting.ConfigureAwait(false);
                    if (wake && activation.Task.IsCompleted)
                        return await activation.Task.ConfigureAwait(false);
                    if (outcome.Error != null || outcome.Cancelled ||
                        (outcome.InputStreamEnded && fixture == null && outcome.Result == null))
                        return new AudioOutcome(null, "Microphone or recogniser stopped. Use Talk to reconnect.", true);
                    // A finite stream with no match is a normal rejection. Live capture
                    // has no natural end and still needs to report a disconnected mic.
                    if (wake && fixture != null && outcome.InputStreamEnded)
                        return new AudioOutcome(null, "No wake phrase detected.");
                    if (wake)
                        return new AudioOutcome(null, "Wake stopped. Use Talk or Voice settings to resume it.", true);
                    status("Transcribing…");
                    if (outcome.InitialSilenceTimeout)
                        return new AudioOutcome(null, "I didn't hear anything. Press Talk or type.");
                    var result = outcome.Result;
                    var accepted = AcceptTranscript(result);
                    if (!fastCommand) return accepted;
                    if (accepted.Transcript == null || result.Confidence < 0.88f ||
                        !FastCommands.Contains(result.Text) || result.Audio == null) return null;
                    return CoversSpeech(fixture, result.Audio.AudioPosition, result.Audio.Duration) ? accepted : null;
                }
                finally
                {
                    if (ownsCapture)
                        MediaDevice.DefaultAudioCaptureDeviceChanged -= captureDevice;
                    if(selectedInput!=null)selectedInput.Dispose();
                }
            }
        }

        private static readonly HashSet<string> FastCommands = new HashSet<string>(new[] {
            "what time is it", "what's the time", "tell me the time",
            "how much ram am i using", "ram usage", "check ram", "have i got any reminders", "do i have any reminders",
            "check the calendar for reminders", "show my reminders", "list reminders",
            "open brave browser", "open microsoft teams", "open prime video", "open windows explorer",
            "put prime video on", "watch netflix", "watch disney plus", "pull up steam", "launch calculator",
            "turn down the volume", "turn up the volume", "turn the volume down", "turn the volume up", "volume down", "volume up",
            "start dream mode", "stop dream mode",
            "open it once", "cancel"
        }.Concat(LocalIntents.SpokenDestinations.Select(app => "open " + app))
            .Concat(LocalIntents.SpokenCloseCommands), StringComparer.OrdinalIgnoreCase);

        private static void ConfigureFastCommands(SpeechRecognitionEngine engine, CultureInfo culture)
        {
            var phrases = new GrammarBuilder { Culture = culture };
            phrases.Append(new Choices(FastCommands.Concat(LocalIntents.SpokenCloseAlternatives).ToArray()));
            engine.LoadGrammar(new Grammar(phrases));
            // Competing words before or after a command must be heard. A closed list alone can
            // confidently force "do not open Netflix" to the closest allowed launch.
            var before = new GrammarBuilder { Culture = culture };
            before.AppendWildcard();
            before.Append(phrases);
            engine.LoadGrammar(new Grammar(before));
            var after = new GrammarBuilder { Culture = culture };
            after.Append(phrases);
            after.AppendWildcard();
            engine.LoadGrammar(new Grammar(after));
        }

        internal static bool CoversSpeech(Stream fixture, TimeSpan start, TimeSpan duration, bool interruption = false)
        {
            // Single-phrase recognition can stop before a correction following a pause.
            // Check the actual mono 16-bit capture outside its matched span before taking the shortcut.
            fixture.Position = 0;
            using (var recording = new NAudio.Wave.WaveFileReader(fixture))
            {
                if (recording.WaveFormat.Channels != 1 || recording.WaveFormat.BitsPerSample != 16) return false;
                int rate = recording.WaveFormat.SampleRate;
                long first = Math.Max(0, (long)((start.TotalSeconds - 0.05) * rate));
                long last = (long)(((start + duration).TotalSeconds + 0.05) * rate);
                byte[] frame = new byte[2 * rate / 50];
                var setupNoise = new List<double>();
                var outsideSpeech = new List<double>();
                double peak = 0;
                long offset = 0;
                int count;
                while ((count = recording.Read(frame, 0, frame.Length)) > 0)
                {
                    long next = offset + count / 2;
                    if (interruption) peak = Math.Max(peak, CaptureLevel(frame, count));
                    if (next <= first || offset >= last)
                    {
                        double rms = CaptureLevel(frame, count);
                        outsideSpeech.Add(rms);
                        // The first 150 ms are zero padding added for decoding. Use only real
                        // pre-roll before the recognised phrase to estimate the room noise.
                        if (offset >= rate * 15 / 100 && next <= Math.Min(first, rate * 35 / 100) && rms >= 12)
                            setupNoise.Add(rms);
                    }
                    offset = next;
                }
                setupNoise.Sort();
                double limit = setupNoise.Count >= 3 ? Math.Max(115, Math.Min(1200, 2.2 * setupNoise[setupNoise.Count / 2])) : 115;
                // Tolerate faint residual echo and one isolated 20 ms transient.
                if (interruption) return outsideSpeech.Count(rms => rms > Math.Max(limit, peak * .28)) < 2;
                return outsideSpeech.All(rms => rms <= limit);
            }
        }

        private static double CaptureLevel(byte[] pcm, int count)
        {
            double power = 0;
            for (int i = 0; i + 1 < count; i += 2)
            {
                int sample = (short)(pcm[i] | pcm[i + 1] << 8);
                power += (double)sample * sample;
            }
            return Math.Sqrt(power / Math.Max(1, count / 2));
        }

        internal static async Task<AudioOutcome> TryFastCommand(byte[] wave, CancellationToken token)
        {
            if (wave.Length > 144000) return null;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var audio = new MemoryStream(wave, false))
            {
                deadline.CancelAfter(550);
                try
                {
                    var recognizer = ChooseRecognizer();
                    if (recognizer == null) return null;
                    return await RecognizeDesktop(recognizer, false, deadline.Token, delegate { }, audio,
                        false, null, null, false, null, fastCommand: true).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); return null; }
                catch (Exception error)
                {
                    if (!(error is InvalidOperationException || error is ExternalException || error is UnauthorizedAccessException ||
                        error is ArgumentException || error is NotSupportedException)) throw;
                    return null;
                }
            }
        }

        // Retain only the engine identity whose renderer actually reached Playing.
        internal static volatile string LastPlayedVoice;

        internal static Task<byte[]> RenderSpeech(string text, string selected, int rate, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (selected == RvcSpeech.Name)
            {
                var workshop = OpeningAudio.WorkshopCue(text);
                if (workshop != null) return Task.FromResult(workshop);
            }
            if (RvcSpeech.Trained(selected) && System.Text.RegularExpressions.Regex.IsMatch(text ?? "",
                @"\A\s*yes,?\s+sir[.?!]*\s*\z", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                var take = OpeningAudio.YesCue();
                if (take != null) return Task.FromResult(take);
            }
            var line = RvcSpeech.Trained(selected) ? SpeechReadout.ForRyan(text) : SpeechReadout.Format(text);
            return RvcSpeech.Trained(selected) ? RvcSpeech.Render(line, false, selected, token) :
                LocalSpeech.Synthesize(line, rate, token, selected);
        }

        internal static async Task<AudioOutcome> Speak(string text, string selected, int rate, int pitch,
            CancellationToken token, Action<string> status, bool renderMuted = false, bool wakeCue = false, int volume = 100,
            SpeechOutputLevel outputLevel = null, Guid trace = default(Guid), Task<byte[]> prepared = null,
            Action<double> playbackRateApplied = null, ReplyCursor cursor = null)
        {
            token.ThrowIfCancellationRequested();
            double playbackRate = AdaptiveSpeaking.PlaybackRate(text, VoicePolicy.AdaptiveSpeech, wakeCue);
            if (string.IsNullOrWhiteSpace(selected)) selected = WindowsVoice.DefaultVoice;
            // Defence in depth for previews and stale prepared clips. Reject a
            // different renderer before touching speech devices or input text.
            if (!renderMuted && selected != WindowsVoice.LockedProfile(selected))
                return new AudioOutcome(null, "HERMES only. Reopen Voice settings to check the model.");
            Action<string> report = message => {
                if (message == "Speaking.")
                {
                    LastPlayedVoice = selected;
                    InteractionTiming.Mark(wakeCue ? Stage.CuePlaying : Stage.Playing, trace);
                }
                status(message);
            };
            if (LocalSpeech.UsesLocalRenderer(selected))
            {
                if (!LocalSpeech.Available(selected))
                    return new AudioOutcome(null, RvcSpeech.Trained(selected) ?
                        RvcSpeech.Unavailable(selected) : "Voice pack missing.");
                status(RvcSpeech.Trained(selected) && RvcSpeech.Warming ? "Warming up your trained voice…" : "Preparing speech…");
                byte[] audio;
                try
                {
                    audio = await (prepared ?? (wakeCue && RvcSpeech.Trained(selected) ?
                        RvcSpeech.Render(text, true, selected, token) : wakeCue ? LocalSpeech.SynthesizeWakeCue(rate, token, selected)
                        : RenderSpeech(text, selected, rate, token))).ConfigureAwait(false);
                }
                catch (RvcSpeech.VoicePressure)
                {
                    token.ThrowIfCancellationRequested();
                    return new AudioOutcome(null, "I’m keeping memory free for local chat. Read this reply on screen or try Read aloud later.");
                }
                catch (IOException)
                {
                    token.ThrowIfCancellationRequested();
                    return new AudioOutcome(null, RvcSpeech.Trained(selected) ?
                        "HERMES unavailable. Check the trained model, index and Applio. The reply is on screen." :
                        "Piper couldn't prepare speech. Check the voice pack in Voice settings.");
                }
                token.ThrowIfCancellationRequested();
                if (!renderMuted && !await RvcSpeech.ReadyForClip(token).ConfigureAwait(false))
                    return new AudioOutcome(null, RvcSpeech.Unavailable(selected));
                if (wakeCue && selected == RvcSpeech.Name) audio = GuardWakeCue(audio);
                else if (!wakeCue && RvcSpeech.Trained(selected)) audio = GuardReplyTail(audio);
                InteractionTiming.Mark(wakeCue ? Stage.CueReady : Stage.AudioReady, trace);
                return await PlayBytes(audio, "audio/wav", token, report, renderMuted, 120, volume, outputLevel,
                    playbackRate, playbackRateApplied, cursor).ConfigureAwait(false);
            }
            text = SpeechReadout.Format(text);
            var voice = SelectVoice(GetVoices(), selected);
            if (voice == null)
                return new AudioOutcome(null, "The chosen voice is unavailable. Check Voice settings or read the answer on screen.");

            status("Preparing speech…");
            using (var synthesizer = new SpeechSynthesizer())
            {
                ConfigureVoice(synthesizer, voice, rate, pitch);
                using (var wave = await Synthesize(synthesizer, text, token, voice.Language).ConfigureAwait(false))
                {
                    if (wave.Size <= 8000000)
                    {
                        using (var reader = new DataReader(wave.GetInputStreamAt(0)))
                        {
                            var read = Signal<uint>();
                            var load = reader.LoadAsync((uint)wave.Size);
                            load.Completed = (operation, _) => {
                                try { read.TrySetResult(operation.GetResults()); }
                                catch (Exception e) { read.TrySetException(e); }
                            };
                            using (token.Register(() => read.TrySetCanceled()))
                            {
                                uint size = await read.Task.ConfigureAwait(false);
                                if (size == wave.Size)
                                {
                                    var buffer = new byte[size];
                                    reader.ReadBytes(buffer);
                                    return await PlayBytes(buffer, "audio/wav", token, report, renderMuted, 75, volume,
                                        outputLevel, playbackRate, playbackRateApplied).ConfigureAwait(false);
                                }
                            }
                        }
                    }
                    using (var media = MediaSource.CreateFromStream(wave, wave.ContentType))
                        return await Play(media, token, report, renderMuted, 75, volume, outputLevel,
                            playbackRate: playbackRate, playbackRateApplied: playbackRateApplied).ConfigureAwait(false);
                }
            }
        }

        internal static Task<AudioOutcome> PlayWakeRecording(byte[] wave, CancellationToken token,
            Action<string> status, bool renderMuted, SpeechOutputLevel outputLevel, Guid trace)
        {
            token.ThrowIfCancellationRequested();
            if (!renderMuted && (!RvcSpeech.Verified || !(OpeningAudio.Matches(wave,2) || OpeningAudio.Matches(wave,5))))
                return Task.FromResult(new AudioOutcome(null, "HERMES wake clip unavailable."));
            InteractionTiming.Mark(Stage.CueReady, trace);
            return PlayBytes(GuardWakeCue(wave), "audio/wav", token, message =>
            {
                if (message == "Speaking.")
                {
                    LastPlayedVoice = "Recorded wake";
                    InteractionTiming.Mark(Stage.CuePlaying, trace);
                }
                status(message);
            }, renderMuted, 5, 100, outputLevel);
        }

        internal static Task<AudioOutcome> ReplayMyCapture(RecordedVoice capture,CancellationToken token,
            Action<string> status,int volume,SpeechOutputLevel outputLevel)
        {
            token.ThrowIfCancellationRequested();
            if (capture==null || !capture.CanReplay || volume<=0 || VoicePolicy.PrivateReview)
                return Task.FromResult(new AudioOutcome(null,"Recording no longer available."));
            return PlayBytes(capture.Bytes,"audio/wav",token,status,false,30,volume,outputLevel);
        }

        internal static async Task<AudioOutcome> SpeakRecording(RecordedVoice recording, CancellationToken token,
            Action<string> status, bool renderMuted = false, int volume = 100, SpeechOutputLevel outputLevel = null)
        {
            token.ThrowIfCancellationRequested();
            if (!renderMuted && (!(OpeningAudio.Matches(recording.Bytes,0) || OpeningAudio.Matches(recording.Bytes,1)) ||
                !await RvcSpeech.ReadyForClip(token).ConfigureAwait(false)))
                return new AudioOutcome(null,"HERMES opening unavailable. Check the voice pack.");
            byte[] clip=recording.ContentType=="audio/wav" ? GuardReplyTail(recording.Bytes) : recording.Bytes;
            return await PlayBytes(clip, recording.ContentType, token, status, renderMuted, 30, volume, outputLevel).ConfigureAwait(false);
        }

        // A short release buffer keeps the last consonant clear of MediaEnded
        // and of the next hands-free capture. Most RVC clips already have it.
        internal static byte[] GuardReplyTail(byte[] audio)
        {
            using (var wave = new NAudio.Wave.WaveFileReader(new MemoryStream(audio, false)))
            {
                var fmt = wave.WaveFormat;
                if (fmt.SampleRate != 40000 || fmt.Channels != 1 || fmt.BitsPerSample != 16 ||
                    wave.Length < 2 || wave.Length > 8000000) return audio;
                const int desired = 120 * 80;
                var tail = new byte[Math.Min(desired, (int)wave.Length)];
                wave.Position = wave.Length - tail.Length;
                if (wave.Read(tail, 0, tail.Length) != tail.Length) return audio;
                int quiet = 0;
                for (int i = tail.Length - 2; i >= 0 && Math.Abs((int)BitConverter.ToInt16(tail, i)) < 80; i -= 2)
                    quiet += 2;
                if (quiet == desired) return audio;
                int size = (int)wave.Length;
                var pcm = new byte[size + desired - quiet];
                wave.Position = 0;
                if (wave.Read(pcm, 0, size) != size) return audio;
                return LocalSpeech.Wave(pcm, 40000);
            }
        }

        // A freshly opened output device can swallow the start of this short cue.
        // Leave the cached conversion untouched and taper only the outer 5 ms.
        internal static byte[] GuardWakeCue(byte[] audio)
        {
            using (var reader = new NAudio.Wave.WaveFileReader(new MemoryStream(audio, false)))
            {
                var format = reader.WaveFormat;
                if (format.SampleRate != 40000 || format.Channels != 1 || format.BitsPerSample != 16 ||
                    reader.Length < 800 || reader.Length > 160000) return audio;
                const int lead = 80 * 80, tail = 40 * 80, fade = 200;
                int size = (int)reader.Length;
                var pcm = new byte[lead + size + tail];
                if (reader.Read(pcm, lead, size) != size) return audio;
                for (int i = 0; i < fade; i++)
                {
                    FadeCueSample(pcm, lead + i * 2, i, fade);
                    FadeCueSample(pcm, lead + size - 2 - i * 2, i, fade);
                }
                return LocalSpeech.Wave(pcm, 40000);
            }
        }

        private static void FadeCueSample(byte[] pcm, int index, int step, int steps)
        {
            int sample = (short)(pcm[index] | pcm[index + 1] << 8) * step / steps;
            pcm[index] = (byte)sample;
            pcm[index + 1] = (byte)(sample >> 8);
        }

        private static async Task<AudioOutcome> PlayBytes(byte[] bytes, string contentType, CancellationToken token,
            Action<string> status, bool renderMuted, int seconds, int volume, SpeechOutputLevel outputLevel,
            double playbackRate = 1, Action<double> playbackRateApplied = null, ReplyCursor cursor = null)
        {
            token.ThrowIfCancellationRequested();
            if (contentType == "audio/wav") bytes = SpeechLevel.ForPlayback(bytes);
            using (RvcSpeech.HoldOutput())
            using (var stream = new InMemoryRandomAccessStream())
            {
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(bytes);
                    var stored = Signal<uint>();
                    writer.StoreAsync().Completed = (result, _) =>
                    {
                        try { stored.TrySetResult(result.GetResults()); }
                        catch (Exception error) { stored.TrySetException(error); }
                    };
                    using (token.Register(() => stored.TrySetCanceled()))
                    {
                        uint written = await stored.Task.ConfigureAwait(false);
                        if (written != bytes.Length)
                            throw new IOException("The startup recording could not be buffered.");
                    }
                    writer.DetachStream();
                }
                stream.Seek(0);
                using (var media = MediaSource.CreateFromStream(stream, contentType))
                    return await Play(media, token, status, renderMuted, seconds, volume, outputLevel,
                        outputLevel == null && cursor == null ? null : SpeechOutputLevel.Envelope(bytes), playbackRate,
                        playbackRateApplied, cursor).ConfigureAwait(false);
            }
        }

        private static async Task<AudioOutcome> Play(MediaSource media, CancellationToken token,
            Action<string> status, bool renderMuted, int maxSeconds, int volume, SpeechOutputLevel outputLevel,
            float[] envelope = null, double playbackRate = 1, Action<double> playbackRateApplied = null,
            ReplyCursor cursor = null)
        {
            using (var player = new MediaPlayer())
            {
                token.ThrowIfCancellationRequested();
                player.CommandManager.IsEnabled = false;
                player.Volume = PlaybackGain(volume);
                player.IsMuted = renderMuted || VoicePolicy.PrivateReview;
                var ended = Signal<bool>();
                var failed = Signal<bool>();
                var interrupted = Signal<bool>();
                var started = Signal<bool>();
                TypedEventHandler<object, DefaultAudioRenderDeviceChangedEventArgs> renderDevice =
                    (_, __) => failed.TrySetResult(true);
                TypedEventHandler<MediaPlayer, object> outputEnded = (_, __) => ended.TrySetResult(true);
                TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs> outputFailed = (_, __) => failed.TrySetResult(true);
                TypedEventHandler<MediaPlaybackSession, object> playbackChanged = (session, _) =>
                {
                    if (session.PlaybackState == MediaPlaybackState.Playing)
                        started.TrySetResult(true);
                };
                player.MediaEnded += outputEnded;
                player.MediaFailed += outputFailed;
                player.PlaybackSession.PlaybackStateChanged += playbackChanged;
                MediaDevice.DefaultAudioRenderDeviceChanged += renderDevice;
                try
                {
                    // Silence only this player in the cancelling thread. Decoder or
                    // UI backlogs must not leave speech audible during teardown.
                    using (token.Register(() => {
                        try { player.IsMuted = true; }
                        catch (ExternalException) { }
                        catch (InvalidOperationException) { }
                        finally { interrupted.TrySetResult(true); }
                    }))
                    using (var timeout = new CancellationTokenSource())
                    {
                        token.ThrowIfCancellationRequested();
                        if (outputLevel != null) outputLevel.Attach(player);
                        player.Source = media;
                        if (playbackRate < 1)
                        {
                            // Keep the synthesis rate, pitch and source audio intact.
                            // A device that rejects variable playback still reads the answer.
                            try
                            {
                                player.PlaybackSession.PlaybackRate = playbackRate;
                            }
                            catch (Exception error)
                            {
                                if (!(error is ArgumentException || error is InvalidOperationException ||
                                    error is NotSupportedException || error is ExternalException)) throw;
                            }
                        }
                        token.ThrowIfCancellationRequested();
                        player.Play();
                        Task first = await Task.WhenAny(started.Task, ended.Task, failed.Task, interrupted.Task,
                            Task.Delay(TimeSpan.FromSeconds(6), timeout.Token)).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        if (first == started.Task)
                        {
                            double realisedRate = playbackRate < 1 ? player.PlaybackSession.PlaybackRate : 1;
                            if (realisedRate < .85 || realisedRate > 1 || double.IsNaN(realisedRate)) realisedRate = 1;
                            if (playbackRateApplied != null) playbackRateApplied(realisedRate);
                            if (outputLevel != null) outputLevel.StartPulse(player, envelope, realisedRate);
                            if (cursor != null) cursor.Attach(player.PlaybackSession, envelope);
                            status("Speaking.");
                            first = await Task.WhenAny(ended.Task, failed.Task, interrupted.Task,
                                Task.Delay(TimeSpan.FromSeconds(maxSeconds), timeout.Token)).ConfigureAwait(false);
                        }
                        timeout.Cancel();
                        token.ThrowIfCancellationRequested();
                        return new AudioOutcome(null, first == ended.Task ? "Voice ready." :
                            "Windows audio output changed or stopped. Read the answer on screen.");
                    }
                }
                finally
                {
                    if (cursor != null) cursor.Detach(token.IsCancellationRequested);
                    if (outputLevel != null) outputLevel.Detach(player);
                    MediaDevice.DefaultAudioRenderDeviceChanged -= renderDevice;
                    player.PlaybackSession.PlaybackStateChanged -= playbackChanged;
                    player.MediaFailed -= outputFailed;
                    player.MediaEnded -= outputEnded;
                    player.Pause();
                    player.Source = null;
                }
            }
        }

        internal static double PlaybackGain(int volume) { return Math.Max(0, Math.Min(100, volume)) / 100d; }

        // Lives only on the current speech work item. F8 samples before cancellation,
        // spoken cut-ins after cancellation, when the player has already closed.
        internal sealed class ReplyCursor
        {
            private readonly object gate = new object();
            private MediaPlaybackSession session;
            private float[] envelope;
            private int stoppedAt;

            internal void Attach(MediaPlaybackSession current, float[] levels)
            {
                lock (gate) { session = current; envelope = levels; }
            }

            private int Position()
            {
                if (session == null) return stoppedAt;
                try { return (int)session.Position.TotalMilliseconds; }
                catch (ExternalException) { return 0; }
                catch (InvalidOperationException) { return 0; }
                catch (NotSupportedException) { return 0; }
            }

            internal void Detach(bool cancelled)
            {
                lock (gate)
                {
                    if (cancelled) stoppedAt = Position();
                    else envelope = null;
                    session = null;
                }
            }

            internal int ResumeOffset(string caption)
            {
                lock (gate) return ResumeOffset(caption, envelope, Position());
            }

            // Use media time (already adjusted for adaptive playback) and the
            // existing 40 ms visualiser trace. A pause alone cannot confirm a
            // sentence. Require one distinct gap per textual boundary and
            // plausible timing. On ambiguity replay the whole unconfirmed clip.
            internal static int ResumeOffset(string caption, float[] levels, int milliseconds)
            {
                if (milliseconds <= 0 || string.IsNullOrEmpty(caption) || levels == null) return 0;
                int first = Array.FindIndex(levels, v => v >= .02f);
                int last = Array.FindLastIndex(levels, v => v >= .02f);
                if (first < 0 || last <= first) return 0;
                int prior = 0, resume = 0, gapStart = -1;
                var remaining = new System.Text.StringBuilder(caption);
                for (int i = first; i <= last; ++i)
                {
                    if (levels[i] < .02f)
                    {
                        if (gapStart < 0) gapStart = i;
                        continue;
                    }
                    int start = gapStart;
                    gapStart = -1;
                    if (start < 0 || i - start < 6) continue;
                    int boundary = SpokenReply.Boundary(remaining, 0, remaining.Length + 1);
                    if (boundary <= 0) return 0;
                    while (boundary < remaining.Length && char.IsWhiteSpace(remaining[boundary])) ++boundary;
                    if (boundary == remaining.Length) return 0;
                    prior += boundary;
                    remaining.Remove(0, boundary);
                    double fraction = ((start + i) * .5 - first) / (last - first + 1);
                    if (Math.Abs(fraction - (double)prior / caption.Length) > .18) return 0;
                    if (milliseconds >= (start + 3) * 40) resume = prior;
                }
                return SpokenReply.Boundary(remaining, 0, remaining.Length + 1) == 0 ? resume : 0;
            }
        }

        // Return a boundary in the original caption, before the renderer applies
        // BoundedReply to the much longer spoken form of dates and measurements.
        internal static int ReadoutBoundary(string text)
        {
            if (!text.Any(char.IsDigit)) return text.Length;
            string line = SpeechReadout.Format(text);
            if (line.Length <= MaximumSpokenChars) return text.Length;

            var gaps = Regex.Matches(text, @"(?<=\S)\s+(?=\S)");
            int fit = -1, end = gaps.Count;
            while (fit + 1 < end)
            {
                int test = (fit + end) / 2;
                if (SpeechReadout.Format(text.Substring(0, gaps[test].Index)).Length <= MaximumSpokenChars)
                    fit = test;
                else end = test;
            }
            // Cutting between '11:59' and 'pm', for example, changes what is said.
            for (int i = fit; i >= 0; i--)
            {
                var gap = gaps[i];
                string left = SpeechReadout.Format(text.Substring(0, gap.Index));
                string right = SpeechReadout.Format(text.Substring(gap.Index + gap.Length));
                if (left.Length <= MaximumSpokenChars && left + gap.Value + right == line) return gap.Index;
            }

            // Dense data may have no word breaks. Ensure progress without
            // separating the UTF-16 halves of a single character.
            int cut = fit >= 0 ? gaps[fit].Index : text.Length / 2;
            while (SpeechReadout.Format(text.Substring(0, cut)).Length > MaximumSpokenChars) cut /= 2;
            return char.IsHighSurrogate(text[cut - 1]) ? cut - 1 : cut;
        }

        internal static string BoundedReply(string text)
        {
            text = text.Trim();
            text = Regex.Replace(text, @"\[([^\[\]\r\n]{1,160})\]\(https?://[^\s)]+\)", "$1");
            text = Regex.Replace(text, @"(?m)^\s{0,4}(?:#{1,6}\s+|[-*]\s+)", "");
            text = Regex.Replace(text, @"(?<!\w)\*{1,3}(?=\w)|(?<=\w)\*{1,3}(?!\w)", "");
            text = Regex.Replace(text, @"`([^`\r\n]+)`", "$1");
            if (text.Length <= MaximumSpokenChars)
                return text;
            int sentence = text.LastIndexOfAny(new[] { '.', '!', '?' }, MaximumSpokenChars - 1);
            if (sentence < 80)
                sentence = text.LastIndexOf(' ', MaximumSpokenChars - 1);
            if (sentence < 80)
                sentence = MaximumSpokenChars - 1;
            return text.Substring(0, sentence + 1).TrimEnd();
        }

        internal static bool IsWake(string text, float confidence, bool speaking = false)
        {
            if (text == null || !(confidence >= 0 && confidence <= 1)) return false;
            string phrase = text.Trim().TrimEnd('?', '.', '!');
            float threshold = speaking ? (phrase.Equals("hang on", StringComparison.OrdinalIgnoreCase) ? .40f :
                phrase.Equals("hold on", StringComparison.OrdinalIgnoreCase) ? .74f : .50f)
                : phrase.Equals(WakePhrases[0], StringComparison.OrdinalIgnoreCase) ?
                WakeConfidence : phrase.Equals(RoninIdentity.Spoken, StringComparison.OrdinalIgnoreCase) ? 0.82f : 0.78f;
            if (!speaking && phrase.Equals(RoninIdentity.Spoken, StringComparison.OrdinalIgnoreCase) && !VoicePolicy.ShortWake) return false;
            if (speaking && AddressedInterruptions.Contains(phrase,StringComparer.OrdinalIgnoreCase))
                return confidence >= .85f;
            if (!speaking && VoicePolicy.StrictWake) threshold = Math.Max(threshold, .90f);
            return confidence >= threshold && (speaking ? IsInterruptionPhrase(phrase) :
                WakePhrases.Contains(phrase, StringComparer.OrdinalIgnoreCase));
        }

        internal static bool IsInterruptionPhrase(string text)
        {
            if (text == null) return false;
            var phrase = text.Trim().TrimEnd('?', '.', '!');
            return Interruptions.Contains(phrase, StringComparer.OrdinalIgnoreCase) || ReplyInterruption.IsStopPhrase(phrase) ||
                ReplyInterruption.PageRevision(phrase, true) > 0;
        }

        internal static string WakeAppCommand(string text, float confidence)
        {
            if (!(confidence >= 0.90f && confidence <= 1)) return null;
            if (String.IsNullOrWhiteSpace(text)) return null;
            // Extra greetings apply to a complete local showcase only. Never
            // enable them as standalone wakes, approvals or app launch aliases.
            foreach (var address in Lexicon.Greetings)
            {
                if (!text.StartsWith(address+" ",StringComparison.OrdinalIgnoreCase)) continue;
                var phrase = text.Substring(address.Length+1);
                if (Lexicon.IsShowcase(phrase)) return phrase;
                if (address!=RoninIdentity.FullKey) return null;
                break;
            }
            const string longForm = RoninIdentity.FullWake + " ", shortForm = RoninIdentity.Spoken + " ";
            string prefix = text.StartsWith(longForm, StringComparison.OrdinalIgnoreCase) ? longForm : shortForm;
            if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || (prefix == shortForm && !VoicePolicy.ShortWake)) return null;
            string command = text.Substring(prefix.Length);
            return WakeAppCommands.Contains(command, StringComparer.OrdinalIgnoreCase) || Lexicon.IsShowcase(command) ? command : null;
        }

        private static readonly Regex NameInSpeech = new Regex(
            @"(?<![\w.])(?:" + RoninIdentity.Spoken + "|" + RoninIdentity.Spelling + @")(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string PronunciationMarkup(string text, string language)
        {
            if (!NameInSpeech.IsMatch(text)) return null;
            // Escape the model's text before adding our own SSML markup.
            string escaped = SecurityElement.Escape(text);
            string inner = NameInSpeech.Replace(escaped, match =>
                "<phoneme alphabet=\"ipa\" ph=\"ˈrəʊnɪn\">" + RoninIdentity.Spoken + "</phoneme>" +
                (match.Value.EndsWith(".", StringComparison.Ordinal) ? "." : ""));
            return "<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"" +
                SecurityElement.Escape(language) + "\">" + inner + "</speak>";
        }

        internal static async Task<SpeechSynthesisStream> Synthesize(SpeechSynthesizer synthesizer, string text,
            CancellationToken token, string spokenLanguage = null)
        {
            token.ThrowIfCancellationRequested();
            var completed = Signal<SpeechSynthesisStream>();
            var interrupted = Signal<bool>();
            string markup = spokenLanguage == null ? null : PronunciationMarkup(text, spokenLanguage);
            var operation = markup == null ? synthesizer.SynthesizeTextToStreamAsync(text) :
                synthesizer.SynthesizeSsmlToStreamAsync(markup);
            operation.Completed = (value, status) =>
            {
                try
                {
                    var wave = value.GetResults();
                    if (!completed.TrySetResult(wave) && wave != null)
                        wave.Dispose();
                }
                catch (Exception error) { completed.TrySetException(error); }
            };
            using (token.Register(() => interrupted.TrySetResult(true)))
            using (var timer = new CancellationTokenSource())
            {
                var first = await Task.WhenAny(completed.Task, interrupted.Task,
                    Task.Delay(TimeSpan.FromSeconds(8), timer.Token)).ConfigureAwait(false);
                timer.Cancel();
                if (first != completed.Task)
                {
                    // The native completion callback still owns any stream delivered after cancellation.
                    if (!completed.TrySetCanceled() && completed.Task.Status == TaskStatus.RanToCompletion)
                        completed.Task.Result.Dispose();
                    else if (completed.Task.IsFaulted)
                        GC.KeepAlive(completed.Task.Exception);
                    try { operation.Cancel(); }
                    catch (ExternalException) { }
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("Windows synthesis did not finish before its deadline.");
                }
                return await completed.Task.ConfigureAwait(false);
            }
        }

        internal static void ConfigureVoice(SpeechSynthesizer synthesizer, VoiceOption voice, int rate, int pitch)
        {
            synthesizer.Voice = voice.NativeVoice;
            synthesizer.Options.SpeakingRate = 0.94 + (rate * 0.07);
            synthesizer.Options.AudioPitch = 0.94 + (pitch * 0.045);
        }

        private static void LoadShowcaseGrammar(SpeechRecognitionEngine engine,CultureInfo culture,bool wake)
        {
            // Keep wake, verb and subject as independent grammar choices.
            // Materialising the cross product would allocate thousands of strings.
            var show = new GrammarBuilder { Culture=culture };
            if (wake)
                show.Append(new Choices(Lexicon.Greetings.Concat(VoicePolicy.ShortWake ?
                    new[] {RoninIdentity.Spoken} : new string[0]).ToArray()));
            show.Append(new Choices(Lexicon.Verbs));
            show.Append(new Choices("a","an","the","my","your"),0,1);
            show.Append(new Choices(Lexicon.Targets.Select(x=>x.Key).ToArray()));
            engine.LoadGrammar(new Grammar(show));
            // A continued phrase must compete with the complete request.
            // Its unmatched suffix is rejected by IsShowcase.
            if (!wake) return;
            show.AppendWildcard();
            engine.LoadGrammar(new Grammar(show));
        }

        private static void ConfigureRecognizer(SpeechRecognitionEngine engine, CultureInfo culture, bool wake, bool commandsOnly,
            string[] approvedApps, bool speaking, bool retryShort, bool openVowel)
        {
            // Only shorten standalone wake recognition. Keep time for an app
            // name after the greeting, and preserve the strict room preference.
            bool quickWake = wake && !speaking && !VoicePolicy.StrictWake && !VoicePolicy.Patient;
            engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(speaking ? 270 : quickWake ? 190 : wake ? 290 : SpeechEndpoint.EndSilenceMilliseconds);
            engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(speaking ? 430 : quickWake ? 340 : wake ? 450 : SpeechEndpoint.EndSilenceMilliseconds);
            if (wake)
            {
                var builder = new GrammarBuilder { Culture = culture };
                var phrases = !retryShort ? InterruptionCandidates : openVowel ? OpenVowelCandidates : ShortCandidates;
                var standby = VoicePolicy.ShortWake ? WakePhrases : new[] { RoninIdentity.FullWake };
                builder.Append(new Choices(speaking ? phrases : standby));
                engine.LoadGrammar(new Grammar(builder));
                if (speaking && !retryShort)
                {
                    // Recognise the entire addressed phrase. A grammar that only knows
                    // “stop” cannot pass the audio coverage check after a spoken name.
                    var addressed = new GrammarBuilder { Culture = culture };
                    addressed.Append(new Choices(AddressedInterruptions));
                    engine.LoadGrammar(new Grammar(addressed));
                    addressed.AppendWildcard();
                    engine.LoadGrammar(new Grammar(addressed));
                    var refuse = new GrammarBuilder { Culture = culture };
                    refuse.Append(new Choices(RoninIdentity.Spoken, RoninIdentity.FullWake), 0, 1);
                    refuse.Append(new Choices("don't", "do not", "never"));
                    refuse.Append(new Choices("stop", "hang on"));
                    engine.LoadGrammar(new Grammar(refuse));
                }
                if (!speaking)
                {
                    LoadWakeDistractors(engine, culture);
                    LoadShowcaseGrammar(engine,culture,true);
                    var action = new GrammarBuilder { Culture = culture };
                    action.Append(new Choices(standby));
                    action.Append(new Choices(WakeAppCommands.Concat(LocalIntents.SpokenCloseAlternatives).ToArray()));
                    engine.LoadGrammar(new Grammar(action));
                    // Let the recogniser hear a continuation, so a qualified command does
                    // not get mistaken for a complete launch request.
                    action.AppendWildcard();
                    engine.LoadGrammar(new Grammar(action));
                }
            }
            else
            {
                engine.InitialSilenceTimeout = TimeSpan.FromSeconds(5);
                engine.BabbleTimeout = TimeSpan.FromSeconds(4);
                // Give fixed local phrases their own grammar while retaining open dictation.
                var commands = new GrammarBuilder(new Choices(WindowsCommandRecognition.CopyCommands(approvedApps))) { Culture = culture };
                engine.LoadGrammar(new Grammar(commands) { Priority = 1 });
                LoadShowcaseGrammar(engine,culture,false);
                if (!commandsOnly)
                    engine.LoadGrammar(new DictationGrammar());
            }
        }

        internal static bool RetryFullWake(string text,float score)
        {
            return !VoicePolicy.StrictWake && score >= .45f && score < .90f &&
                string.Equals(text,RoninIdentity.FullWake,StringComparison.OrdinalIgnoreCase);
        }

        private static bool NeedsWakeCheck(RecognitionResult result)
        {
            if (result==null || result.Words.Count<2 || VoicePolicy.StrictWake) return false;
            if (RetryFullWake(result.Text,result.Confidence)) return true;
            // The desktop recogniser can supply a near word or invent a verb
            // under competing speech. Only recheck a plausible two-word onset.
            if (result.Confidence < .45f || result.Words[0].Confidence < .5f || result.Words[1].Confidence < .5f)
                return false;
            if (result.Words.Count==2) return string.Equals(result.Text,"hey running",StringComparison.OrdinalIgnoreCase);
            return result.Text.StartsWith(RoninIdentity.FullWake+" ",StringComparison.OrdinalIgnoreCase) &&
                result.Words.Skip(2).All(word=>word.Confidence < .08f);
        }

        internal static bool ConfirmedGreeting(string text)
        {
            return !VoicePolicy.StrictWake && text!=null && Regex.IsMatch(text,
                @"\Ahey[,\s]+ronin[.?!]*\z",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Do not turn an address embedded in a longer sentence into a
        // standalone greeting. Ignore only low-energy background audio.
        private static bool CoversAddress(RecognizedAudio phrase,RecognizedAudio address)
        {
            using (var stream = new MemoryStream())
            {
                phrase.WriteToWaveStream(stream);
                try
                {
                    // SAPI gives the parent audio its absolute capture position,
                    // but the word range starts relative to that parent.
                    return CoversSpeech(stream,address.AudioPosition,address.Duration,true);
                }
                finally {Array.Clear(stream.GetBuffer(),0,(int)stream.Length);}
            }
        }

        // A second, unprompted English pass distinguishes Ronin and Ronan.
        // Unlike the Talk command model, it has no bias towards the wake word.
        // No decoded text can become a command. Busy Room still checks the
        // original recording against the locally enrolled owner afterwards.
        private static async Task<bool> ConfirmNoisyGreeting(RecognizedAudio audio,CancellationToken token,bool trimmed)
        {
            using (var buffer = new MemoryStream())
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                audio.WriteToWaveStream(buffer);
                buffer.Position=0;
                byte[] wave=!trimmed && audio.Format.SamplesPerSecond==16000 && audio.Format.ChannelCount==1 &&
                    audio.Format.BitsPerSample==16 ? buffer.ToArray() : LocalSpeech.DictationWave(buffer);
                Array.Clear(buffer.GetBuffer(),0,(int)buffer.Length);
                try
                {
                    deadline.CancelAfter(2600);
                    var text=await LocalSpeech.DecodeComposer(wave,deadline.Token).ConfigureAwait(false);
                    deadline.Token.ThrowIfCancellationRequested();
                    return ConfirmedGreeting(text);
                }
                finally { Array.Clear(wave,0,wave.Length); }
            }
        }

        private static RecognizerInfo ChooseRecognizer()
        {
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
            return recognizers.FirstOrDefault(info => info.Culture.Name == "en-GB")
                ?? recognizers.FirstOrDefault(info => info.Culture.Equals(CultureInfo.CurrentUICulture))
                ?? recognizers.FirstOrDefault(info => info.Culture.TwoLetterISOLanguageName == "en");
        }

        private static AudioOutcome AcceptTranscript(RecognitionResult result)
        {
            if (result == null || string.IsNullOrWhiteSpace(result.Text))
                return new AudioOutcome(null, "I couldn't recognise that. Try “RAM usage” or type.");
            if (result.Confidence < DictationConfidence)
                return new AudioOutcome(null, "Windows wasn't sure what you said. Pause after the wake phrase, then try again or type.");
            string text = result.Text.Trim();
            if (text.Length > MaximumTranscript)
                return new AudioOutcome(null, "That was too long. Try one shorter request.");
            return new AudioOutcome(text, "Voice ready.");
        }

        private static async Task CancelRecognition(SpeechRecognitionEngine engine, Task completion)
        {
            // RecognizeAsyncCancel returns before SAPI releases its audio stream.
            try { engine.RecognizeAsyncCancel(); }
            catch (InvalidOperationException)
            {
                if (!completion.IsCompleted)
                    throw;
            }
            await Task.WhenAny(completion, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
        }

        private static TaskCompletionSource<T> Signal<T>()
        {
            return new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    internal sealed class VoiceOption
    {
        internal readonly VoiceInformation NativeVoice;
        internal readonly string Name;
        internal readonly string Language;
        internal readonly bool Male;

        internal VoiceOption(VoiceInformation nativeVoice)
        {
            NativeVoice = nativeVoice;
            Name = nativeVoice.DisplayName;
            Language = nativeVoice.Language;
            Male = nativeVoice.Gender == VoiceGender.Male;
        }
    }
}
