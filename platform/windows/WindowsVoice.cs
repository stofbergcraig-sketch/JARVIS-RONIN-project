using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Hermes.Core;

namespace Hermes.Platform
{
    // The desktop thread owns intent. A worker owns at most one open audio stream.
    internal sealed class WindowsVoice : IDisposable
    {
        private readonly SynchronizationContext context;
        private readonly bool renderMuted;
        private readonly Func<CancellationToken, System.IO.Stream> interruptionFixture;
        private readonly Func<bool, CancellationToken, Task<AudioOutcome>> recognizeFixture;
        private readonly Queue<string> spoken = new Queue<string>();
        private Work running;
        private Work pending;
        private Work upcoming;
        private bool wake;
        private bool muted;
        private bool wakeSuspended;
        private bool wakePaused;
        private bool disposed;
        private bool commandsOnly;
        internal string[] ApprovedAppAliases { get; set; }
        internal BusyRoom Speaker { get; set; }
        private int replayEpoch;
        private bool replayEnabled;
        internal byte[] CurrentReplay {get;private set;}
        internal void RequestReplay(bool enabled)
        {
            replayEpoch++;replayEnabled=enabled;
            if ((running!=null && running.Recording!=null && running.Recording.IsReplay) ||
                (pending!=null && pending.Recording!=null && pending.Recording.IsReplay)) Stop();
        }
        private bool followUpRequested, lastSpeechSucceeded, streamFailed;
        private string recentReplyTail;
        private string incompleteSentence;
        private StringBuilder resumeReply;
        private bool resumeFull;
        private const int ReplyTextLimit = 16000;
        private string voiceName = DefaultVoice;
        private int rate;
        private int pitch;
        private int volume = 100;
        internal float PlaybackPulse { get { return outputLevel.Pulse; } }
        private readonly SpeechOutputLevel outputLevel = new SpeechOutputLevel();
        private int hudGeneration;
        private bool hudOutputFailed;

        // Sample only the current work on the desktop thread. Preview recordings
        // keep their own gain and meter. Queued synthesis is never playback.
        internal VoiceHudFrame ReadHud(bool busy)
        {
            var flags = (muted || microphoneMuted ? HudFlags.InputMuted : 0) |
                (muted || soundMuted || renderMuted ? HudFlags.OutputMuted : 0);
            if (busy) flags |= HudFlags.Busy;
            if (HasResume) flags |= HudFlags.Paused;
            if (wakePaused) flags |= HudFlags.InputFailed;
            if (hudOutputFailed) flags |= HudFlags.OutputFailed;
            var current = running;
            float signal = -1;
            HudCapture input = null;
            if (current != null && !current.Cancelled)
            {
                if (current.Mode == AudioMode.Capture) input = current.HudInput;
                else if (current.Mode == AudioMode.Wake)
                {
                    if (current.WakeListening) flags |= HudFlags.Standby;
                }
                else if ((current.PreviewVolume ?? volume) > 0 && (flags & HudFlags.OutputMuted) == 0)
                {
                    if ((current.PreviewLevel ?? outputLevel).TryReadPlayback(out signal))
                        flags |= HudFlags.Speaking;
                    else flags |= HudFlags.Busy;
                }
            }
            var result = VoiceHudFrame.Read(flags, input, signal, System.Diagnostics.Stopwatch.GetTimestamp());
            result.Generation = hudGeneration;
            return result;
        }
        private Guid trace;

        internal void BeginResponse(Guid request, bool spokenCommand)
        {
            streamFailed = false;
            DiscardResume();
            incompleteSentence = null;
            Guid next = request == Guid.Empty ? Guid.NewGuid() : request;
            if (spokenCommand) InteractionTiming.Bind(trace, next);
            trace = next;
            InteractionTiming.Mark(Stage.Dispatch, trace);
        }

        internal void SetVolume(int level)
        {
            volume = Math.Max(0, Math.Min(100, level));
            outputLevel.Set(volume);
        }

        internal WindowsVoice(SynchronizationContext context, bool renderMuted = false,
            Func<bool, CancellationToken, Task<AudioOutcome>> recognizeFixture = null,
            Func<CancellationToken, System.IO.Stream> interruptionFixture = null)
        {
            if (context == null)
                throw new ArgumentNullException("context");
            this.context = context;
            this.renderMuted = renderMuted;
            this.recognizeFixture = recognizeFixture;
            // The real desktop starts closed, including the interval before
            // preferences are applied. Synthetic audio fixtures set their own state.
            if (VoicePolicy.Isolated || (!renderMuted && recognizeFixture == null))
                soundMuted = microphoneMuted = true;
            if (interruptionFixture != null && (!renderMuted || recognizeFixture == null))
                throw new ArgumentException("Interruption fixtures require isolated input and muted playback.");
            this.interruptionFixture = interruptionFixture;
        }

        internal event Action<string> Transcript;
        internal event Action<string> Caption;
        internal event Action<string> Status;
        internal event Action<int> InputLevel;
        internal event Action ReplyInterrupted;
        internal string LastInterruption { get; private set; }
        private bool interruptionsAllowed = true;

        internal void SetReplyInterruptions(bool enabled)
        {
            if (disposed || interruptionsAllowed == enabled) return;
            interruptionsAllowed = enabled;
            UpdateInterruptionPermission();
        }

        private bool cutInRequested;
        private void UpdateCutIn()
        {
            bool enable = !disposed && !muted && !microphoneMuted && !soundMuted && interruptionsAllowed &&
                (!VoicePolicy.PrivateReview || interruptionFixture != null) && (!renderMuted || interruptionFixture != null) &&
                ReplyInterruption.HasEchoCancellation;
            if (cutInRequested == enable) return;
            cutInRequested = enable;
            if (enable) CutInRecognizer.Prime();
            else CutInRecognizer.Release(briefMute: !disposed && interruptionsAllowed);
        }

        private void UpdateInterruptionPermission()
        {
            UpdateCutIn();
            bool enabled = !microphoneMuted && interruptionsAllowed;
            if (pending != null) pending.SetInterruptionEnabled(enabled);
            if (running != null) running.SetInterruptionEnabled(enabled);
        }
        internal event Action<Guid, string, int> ClipStarted;
        internal event Action GreetingStarted;
        private bool allowReplyInterruptions;

        internal static bool HasOfflineRecognizer
        {
            get { return HasOfflineDictation || WindowsCommandRecognition.IsAvailable; }
        }

        internal static bool HasOfflineDictation
        {
            get { return LocalSpeech.HasDictation || WindowsSpeech.HasRecognizer; }
        }

        // Never let a previous profile, a preview, or an empty setting select
        // another synthesizer. The stored offline ID remains rollback-compatible.
        internal static string DefaultVoice { get { return RvcSpeech.Name; } }
        internal static string LockedProfile(string name) { return DefaultVoice; }
        internal static IList<string> GetAvailableVoices()
        {
            return Array.AsReadOnly(new[] { DefaultVoice });
        }

        internal static string ActiveProfile(string name)
        {
            string source = LockedProfile(name);
            if (!LocalSpeech.Available(source))
                return RvcSpeech.Unavailable(source);
            string device = RvcSpeech.Device;
            return "HERMES · local source" +
                (RvcSpeech.Warming ? " · warming up" : device == null ? "" : " · " + device);
        }

        internal bool IsActive { get { return pending != null || running != null; } }
        internal bool IsTurnActive
        {
            get { return (pending != null && pending.Mode != AudioMode.Wake) ||
                (running != null && running.Mode != AudioMode.Wake && !running.Cancelled); }
        }
        private bool soundMuted;
        private bool microphoneMuted;

        internal void SetMicrophoneMuted(bool value)
        {
            if (disposed || microphoneMuted == value) return;
            microphoneMuted = value;
            // Prefetch is synthesis only. StartPending applies the current mic
            // permission before a prepared clip can open an interruption stream.
            followUpRequested = lastSpeechSucceeded = false;
            UpdateInterruptionPermission();
            if (value)
            {
                if (pending != null && pending.Mode != AudioMode.Speak) ClearPending();
                if (running != null && !running.Cancelled)
                {
                    if (running.Mode != AudioMode.Speak) CancelRunning();
                }
                Report("Microphone muted.");
            }
            else
            {
                wakePaused = false;
                if (!IsActive) Report("Voice ready.");
                ArmWake();
            }
        }

        internal void SetSoundMuted(bool value)
        {
            if (disposed || soundMuted == value) return;
            soundMuted = value;
            UpdateCutIn();
            if (!value)
            {
                if (!renderMuted && ShouldWarm(voiceName, muted, soundMuted, VoicePolicy.PrivateReview))
                    RvcSpeech.Warm(voiceName);
                if (!IsActive || (running != null && running.Mode == AudioMode.Speak && running.Cancelled))
                    Report("Voice ready.");
                return;
            }
            followUpRequested = lastSpeechSucceeded = false;
            ClearSpeech();
            // Cancel queued and running speech before retiring the converter.
            // Otherwise an outstanding renderer could restart it after mute.
            if ((pending != null && pending.Mode == AudioMode.WakeCue) ||
                (running != null && running.Mode == AudioMode.WakeCue && !running.Cancelled))
            {
                Queue(AudioMode.Capture, null);
            }
            else
            {
                if (pending != null && pending.Mode == AudioMode.Speak) ClearPending();
                if (running != null && running.Mode == AudioMode.Speak)
                {
                    CancelRunning();
                    Report("Sound muted.");
                }
            }
            if (RvcSpeech.Trained(voiceName)) RvcSpeech.Shutdown();
        }

        internal bool IsMuted { get { return muted; } }
        internal bool OnlineSpeech { get { return false; } }

        internal static bool ShouldWarm(string name, bool mute, bool quiet, bool isolated)
        {
            return !mute && !quiet && !isolated && RvcSpeech.Trained(name);
        }

        internal void Configure(string voiceName, int rate, bool wake, bool mute, int pitch = 0, bool commandsOnly = false,
            int volume = 100)
        {
            if (disposed)
                return;
            string previous = this.voiceName;
            // Muted test fixtures can deliberately exercise raw source engines.
            // No user setting, including an old saved voice, enables that path.
            this.voiceName = renderMuted && !string.IsNullOrWhiteSpace(voiceName) && !RvcSpeech.Trained(voiceName)
                ? voiceName : LockedProfile(voiceName);
            this.rate = Math.Max(-5, Math.Min(5, rate));
            this.pitch = Math.Max(-5, Math.Min(5, pitch));
            if (upcoming != null && (upcoming.Voice != this.voiceName || upcoming.Rate != this.rate ||
                upcoming.Pitch != this.pitch)) DiscardUpcoming();
            if (VoicePolicy.Isolated) { mute=true; wake=false; }
            if (!mute)
            {
                if (!renderMuted && ShouldWarm(this.voiceName, mute, soundMuted, VoicePolicy.PrivateReview)) RvcSpeech.Warm(this.voiceName);
                else if (RvcSpeech.Trained(previous)) RvcSpeech.Shutdown();
            }
            SetVolume(volume);
            this.commandsOnly = commandsOnly;
            this.wake = wake;
            bool wasMuted = muted;
            muted = mute;
            UpdateCutIn();
            wakePaused = false;

            if (muted)
            {
                followUpRequested = lastSpeechSucceeded = false;
                ClearSpeech();
                ClearPending();
                CancelRunning();
                if (RvcSpeech.Trained(previous)) RvcSpeech.Shutdown();
                Report("Voice muted.");
                return;
            }
            if (!wake)
                InterruptWake();
            if (wasMuted && running != null)
                Report("Voice ready.");
            if (running == null && pending == null)
            {
                Report("Voice ready.");
                ArmWake();
            }
        }

        internal void SuspendWake(bool suspended)
        {
            if (disposed)
                return;
            wakeSuspended = suspended;
            if (suspended)
                InterruptWake();
            else
                ArmWake();
        }

        internal bool ListenOnce(bool held = false)
        {
            if (disposed) return false;
            if (muted)
            {
                Report("Unmute voice to use Talk.");
                return false;
            }
            if (microphoneMuted || (!held && IsCaptureRequested())) return false;
            wakePaused = false;
            followUpRequested = lastSpeechSucceeded = false;
            ClearSpeech();
            trace = Guid.NewGuid();
            Queue(AudioMode.Capture, null, held: held);
            return true;
        }

        internal void FinishHeldCapture()
        {
            var capture = pending != null && pending.Release != null ? pending : running;
            if (capture != null && capture.Release != null)
                capture.Release.TrySetResult(true);
        }

        internal bool ListenForDiagnostic(Action<AudioOutcome> completed)
        {
            if (completed == null) throw new ArgumentNullException("completed");
            if (disposed || muted || microphoneMuted || IsCaptureRequested()) return false;
            followUpRequested = lastSpeechSucceeded = false;
            ClearSpeech();
            Queue(AudioMode.Capture, null, diagnostic: completed);
            return true;
        }

        internal bool MeasureLevel(MicrophoneMeter meter,Action<AudioOutcome> completed)
        {
            if(meter==null || completed==null || disposed || muted || microphoneMuted || IsTurnActive)return false;
            followUpRequested=lastSpeechSucceeded=false;
            Queue(AudioMode.Capture,null,diagnostic:completed,meter:meter);
            return true;
        }

        internal void StopLevel(MicrophoneMeter meter)
        {
            if(disposed || meter==null)return;
            if(pending!=null && pending.Meter==meter)ClearPending();
            if(running!=null && running.Meter==meter)CancelRunning();
            ArmWake();
        }

        // Only the modal microphone check can request this fixed line. The result
        // goes back to that window, never to the command or resume paths.
        internal string RehearseInterruption(Action<AudioOutcome> completed)
        {
            if (completed == null) throw new ArgumentNullException("completed");
            if (disposed || !wakeSuspended || IsTurnActive) return "Finish the current voice turn first.";
            if (muted || microphoneMuted) return "Unmute the microphone to run this check.";
            if (soundMuted || volume == 0) return "Unmute sound and raise the voice volume first.";
            if (!interruptionsAllowed) return "Enable voice interruptions first.";
            if (!ReplyInterruption.HasEchoCancellation || (renderMuted && interruptionFixture == null))
                return "The echo cancellation component is unavailable.";
            followUpRequested = lastSpeechSucceeded = false;
            ClearSpeech();
            allowReplyInterruptions = true;
            Queue(AudioMode.Speak, "At first light the river catches the sun, the city begins to stir and the morning train crosses the bridge.",
                diagnostic:completed);
            return null;
        }

        internal bool EnrolSpeaker(Action<float[], string> completed)
        {
            if (completed == null || Speaker == null || disposed || muted || microphoneMuted ||
                !wakeSuspended || IsActive) return false;
            Queue(AudioMode.Capture, null, enrol: completed);
            return true;
        }

        internal void Speak(string text, bool interruptible = false)
        {
            if (disposed || muted || soundMuted || volume == 0 || string.IsNullOrWhiteSpace(text))
                return;
            // A complete new reading (including Read aloud) owns its own queue.
            streamFailed = false;
            followUpRequested = lastSpeechSucceeded = false;
            DiscardResume();
            ClearSpeech();
            allowReplyInterruptions = interruptible;
            Queue(AudioMode.Speak, WindowsSpeech.BoundedReply(text));
        }

        internal void ReadAnswer(string text, bool interruptible = true)
        {
            if (disposed || muted || soundMuted || volume == 0 || string.IsNullOrWhiteSpace(text)) return;
            string rest = text.Substring(0, Math.Min(text.Length, ReplyTextLimit)).Trim();
            bool first = true;
            const int maximum = 440;
            while (rest.Length > 0)
            {
                int count = rest.Length <= maximum ? rest.Length :
                    SpokenReply.Boundary(new StringBuilder(rest.Substring(0, maximum + 1)), 130, maximum);
                string part = rest.Substring(0, count).Trim();
                rest = rest.Substring(count).TrimStart();
                if (first) { Speak(part, interruptible); first = false; }
                else QueueNextClip(part);
            }
        }

        // A presentation can stop only its own short utterance. A later answer,
        // timer, microphone turn or manual reading has a different work item.
        internal object ReadCue(string text)
        {
            if (disposed || IsTurnActive || muted || soundMuted || volume==0 || String.IsNullOrWhiteSpace(text) ||
                text.Length>400) return null;
            Speak(text,true);
            return CurrentCue;
        }
        private object CurrentCue
        {
            get { return pending!=null && pending.Mode==AudioMode.Speak ? pending :
                running!=null && running.Mode==AudioMode.Speak && !running.Cancelled ? running : null; }
        }
        internal bool PlayingCue(object lease) { return lease!=null && Object.ReferenceEquals(CurrentCue,lease); }
        internal void EndCue(object lease)
        {
            if (!PlayingCue(lease)) return;
            PauseSpeech("");
            DiscardResume();
        }

        internal bool HasResume { get { return resumeReply != null && resumeReply.Length > 0; } }

        internal bool SpeechInFlight
        {
            get { return (pending != null && pending.Mode == AudioMode.Speak) ||
                    (running != null && running.Mode == AudioMode.Speak && !running.Cancelled); }
        }

        // Leave the microphone, wake preference and any independent action alone.
        internal void PauseSpeech(string unqueued)
        {
            if (disposed || !SpeechInFlight) return;
            BookmarkManualInterruption(unqueued);
            followUpRequested = lastSpeechSucceeded = false;
            ClearSpeech();
            if (pending != null && pending.Mode == AudioMode.Speak) ClearPending();
            if (running != null && running.Mode == AudioMode.Speak) CancelRunning();
            Report(HasResume ? "Speech paused. Say “Go on” to continue." : "Speech stopped.");
        }

        internal bool BookmarkManualInterruption(string unqueued)
        {
            var clip = pending != null && pending.Mode == AudioMode.Speak ? pending : running;
            if (clip == null || clip.Mode != AudioMode.Speak || clip.Cancelled || string.IsNullOrWhiteSpace(clip.QueuedText))
                return false;
            RememberInterruptedReply(clip);
            IncludeUnqueuedReply(unqueued);
            return HasResume;
        }

        internal void DiscardResume()
        {
            resumeReply = null;
            resumeFull = false;
        }

        internal void IncludeUnqueuedReply(string text)
        {
            if (HasResume) AppendResumeText(text);
        }

        internal bool ResumeSpeech()
        {
            if (!HasResume || disposed || muted || soundMuted || volume <= 0) return false;
            string text = resumeReply.ToString();
            DiscardResume();
            ReadAnswer(text);
            return true;
        }

        private void RememberInterruptedReply(Work work)
        {
            if (string.IsNullOrWhiteSpace(work.QueuedText)) return;
            DiscardResume();
            resumeReply = new StringBuilder();
            int offset = work.Cursor == null ? 0 : work.Cursor.ResumeOffset(work.Text);
            if (offset == 0 && incompleteSentence != null && incompleteSentence.Length + work.QueuedText.Length + 1 <= ReplyTextLimit)
                AppendResumeText(incompleteSentence);
            // Offsets refer to the raw caption. Keep any renderer overflow
            // after that caption plus every still-queued fragment.
            AppendResumeText(work.QueuedText.Substring(offset));
            foreach (var queued in spoken) AppendResumeText(queued);
        }

        private void AppendResumeText(string text)
        {
            if (resumeFull || string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            if (text.Length + resumeReply.Length + (resumeReply.Length > 0 ? 1 : 0) > ReplyTextLimit)
            {
                resumeFull = true;
                return;
            }
            if (resumeReply.Length > 0) resumeReply.Append(' ');
            resumeReply.Append(text);
        }

        internal void SpeakRecording(RecordedVoice recording, int? previewVolume = null)
        {
            if (disposed || muted || soundMuted || (previewVolume ?? volume) <= 0 || recording == null)
                return;
            followUpRequested = lastSpeechSucceeded = false;
            DiscardResume();
            ClearSpeech();
            Queue(AudioMode.Speak, null, recording, playbackVolume: previewVolume);
        }

        internal bool EnqueueSpeech(string text)
        {
            if (disposed || streamFailed || muted || soundMuted || volume == 0 || string.IsNullOrWhiteSpace(text) || IsCaptureRequested())
                return false;
            lastSpeechSucceeded = false;
            allowReplyInterruptions = true;
            string bounded = WindowsSpeech.BoundedReply(text);
            if ((running != null && running.Mode == AudioMode.Speak && !running.Cancelled) || pending != null)
            {
                // A fast stream can deliver the entire reply during the first clip.
                // Bound pending *text* like ReadAnswer. Only the next clip is rendered ahead.
                if (spoken.Count >= 96 || spoken.Sum(part => part.Length) + bounded.Length > ReplyTextLimit)
                    return false;
                QueueNextClip(bounded);
                PrepareNextSegment();
            }
            else
                Queue(AudioMode.Speak, bounded);
            return true;
        }

        internal void ListenAfterReply()
        {
            if (disposed || muted || microphoneMuted || IsCaptureRequested())
                return;
            if ((running != null && running.Mode == AudioMode.Speak && !running.Cancelled) ||
                (pending != null && pending.Mode == AudioMode.Speak))
                followUpRequested = true;
            else if (running == null && pending == null && lastSpeechSucceeded)
            {
                lastSpeechSucceeded = false;
                trace = Guid.NewGuid();
                Queue(AudioMode.Capture, null, previousSpeech: recentReplyTail);
            }
        }

        internal void Stop()
        {
            StopAudio(false);
        }

        internal void StopWithBookmark()
        {
            StopAudio(true);
        }

        private void StopAudio(bool keepResume)
        {
            if (disposed)
                return;
            wakePaused = true;
            followUpRequested = lastSpeechSucceeded = false;
            if (!keepResume) DiscardResume();
            ClearSpeech();
            ClearPending();
            CancelRunning();
            Report(wake && !muted ? "Voice stopped. Wake paused until you use Talk or Voice settings." :
                muted ? "Voice muted." : "Voice stopped.");
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            UpdateCutIn();
            DiscardResume();
            ClearSpeech();
            ClearPending();
            CancelRunning();
            if (RvcSpeech.Trained(voiceName)) RvcSpeech.Shutdown();
            if (Speaker != null) Speaker.Dispose();
        }

        internal bool TryFollowUpGreeting(string transcript)
        {
            if (disposed || muted || microphoneMuted || !wake || wakePaused || wakeSuspended ||
                IsActive || VoicePolicy.StrictWake || (Speaker != null && Speaker.Enabled) ||
                !IntentRouter.IsStandaloneAddress(transcript)) return false;
            if (!VoicePolicy.ShortWake && !transcript.StartsWith("Hey ", StringComparison.OrdinalIgnoreCase)) return false;
            Report("Wake detected.");
            Queue(soundMuted || volume == 0 ? AudioMode.Capture : AudioMode.WakeCue, null);
            return true;
        }

        private void ArmWake()
        {
            if (!disposed && wake && !muted && !microphoneMuted && !wakePaused && !wakeSuspended && running == null && pending == null)
                Queue(AudioMode.Wake, null);
        }

        private bool IsCaptureRequested()
        {
            return (pending != null && pending.Mode == AudioMode.Capture) ||
                (running != null && running.Mode == AudioMode.Capture && !running.Token.IsCancellationRequested);
        }

        private void QueueNextClip(string text)
        {
            spoken.Enqueue(text);
            var first = pending ?? running;
            if (first != null && first.Join != null) first.Join.More = true;
        }

        private void ClearSpeech()
        {
            recentReplyTail = null;
            incompleteSentence = null;
            spoken.Clear();
            DiscardUpcoming();
        }

        private void DiscardUpcoming()
        {
            var abandoned = upcoming;
            if (abandoned == null) return;
            upcoming = null;
            abandoned.Cancel();
            abandoned.Prepared.ContinueWith(t => {
                if (t.IsFaulted) t.Exception.Handle(_ => true);
                abandoned.Dispose();
            }, TaskScheduler.Default);
        }

        // Start the next synthesis when this clip is ready, including the time
        // Windows spends opening the playback device. A prepared clip cannot play
        // itself and has its own cancellation token, separate from the renderer.
        private void PrepareNextSegment()
        {
            if (upcoming != null || pending != null || running == null ||
                (running.Continuation == null && spoken.Count == 0) ||
                (!running.Playing && !running.AudioReady) || running.Cancelled || running.Mode != AudioMode.Speak ||
                !LocalSpeech.UsesLocalRenderer(voiceName) || !LocalSpeech.Available(voiceName)) return;
            var next = CreateWork(AudioMode.Speak, running.Continuation ?? spoken.Peek(), null, null, null, false);
            next.Prepared = Task.Run(() => WindowsSpeech.RenderSpeech(next.Text, next.Voice, next.Rate, next.Token));
            upcoming = next;
        }

        private Work CreateWork(AudioMode mode, string text, RecordedVoice recording, Action<AudioOutcome> diagnostic,
            int? playbackVolume, bool held)
        {
            var work = new Work(mode, text, voiceName, rate, pitch, commandsOnly, recording,
                (mode == AudioMode.Speak || mode == AudioMode.WakeCue) && (!renderMuted || interruptionFixture != null) &&
                    ReplyInterruption.HasEchoCancellation, diagnostic, playbackVolume, held, trace);
            // Acknowledgements, previews and approval prompts must never turn
            // an interruption into a follow-up or an answer to the prompt.
            work.StopOnly = mode == AudioMode.WakeCue || recording != null || !allowReplyInterruptions;
            return work;
        }

        private void Queue(AudioMode mode, string text, RecordedVoice recording = null, Action<AudioOutcome> diagnostic = null,
            int? playbackVolume = null, bool held = false, string previousSpeech = null, Action<float[], string> enrol = null,
            MicrophoneMeter meter = null)
        {
            if (microphoneMuted && mode != AudioMode.Speak) return;
            ClearPending();
            if (mode == AudioMode.Wake || trace == Guid.Empty) trace = Guid.NewGuid();
            if (upcoming != null && mode == AudioMode.Speak && upcoming.Trace == trace && upcoming.QueuedText == text)
            {
                pending = upcoming;
                upcoming = null;
            }
            else
            {
                DiscardUpcoming();
                pending = CreateWork(mode, text, recording, diagnostic, playbackVolume, held);
                pending.Enrol = enrol;
                pending.Meter = meter;
            }
            // Wake hands straight over to command capture. Finish a Stop already
            // in progress before opening a new microphone session, as between clips.
            if (pending.Join != null) pending.Join.More = mode == AudioMode.WakeCue ||
                pending.Continuation != null || spoken.Count != 0;
            if (pending.AllowReplyInterruptions)
                pending.EchoContext = ReplyInterruption.EchoContext(previousSpeech, pending.Text);
            if (mode == AudioMode.Capture) pending.EchoContext = previousSpeech;
            CancelRunning();
            StartPending();
        }

        private void InterruptWake()
        {
            if (pending != null && pending.Mode == AudioMode.Wake)
                ClearPending();
            if (running != null && running.Mode == AudioMode.Wake && !running.Token.IsCancellationRequested)
            {
                CancelRunning();
                Report("Wake listening paused.");
            }
        }

        private void ClearPending()
        {
            var previous=pending;
            pending = null;
            if(previous==null)return;
            previous.Dispose();
            if(!disposed && previous.Meter!=null)previous.Diagnostic(null);
        }

        private void CancelRunning()
        {
            if (running != null)
                running.Cancel();
        }

        private void StartPending()
        {
            if (disposed || running != null || pending == null)
                return;
            var work = pending;
            pending = null;
            running = work;
            hudGeneration++;
            if(work.Mode==AudioMode.Capture && work.Diagnostic==null && work.Enrol==null && replayEnabled)
                work.PreviewEpoch=replayEpoch;
            if(work.Mode==AudioMode.Speak && work.Diagnostic!=null)work.Timing=new ReplyInterruption.StopTiming();
            if (work.Mode == AudioMode.Speak) hudOutputFailed = false;
            work.SetInterruptionEnabled(!microphoneMuted && interruptionsAllowed);
            RunAsync(work);
        }

        private async void RunAsync(Work work)
        {
            AudioOutcome outcome;
            try
            {
                outcome = await Task.Run(() => RunWork(work)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                outcome = null;
            }
            catch (MicrophoneChangedException)
            {
                outcome = AudioOutcome.DefaultMicrophoneChanged();
            }
            catch(SelectedMicrophoneException)
            {
                outcome=new AudioOutcome(null,"Selected microphone unavailable. Choose an input in Microphone calibration.",true);
            }
            catch (Exception error)
            {
                if (error is OutOfMemoryException || error is StackOverflowException || error is AccessViolationException)
                    throw;
                outcome = new AudioOutcome(null, work.Mode == AudioMode.Speak || work.Mode == AudioMode.WakeCue
                    ? "Windows audio output is unavailable. Read the answer on screen."
                    : "Windows microphone or speech recognition is unavailable. Use Talk to reconnect or type instead.",
                    work.Mode != AudioMode.Speak && work.Mode != AudioMode.WakeCue);
            }
            // Release the worker token even if the desktop is shutting down and drops this post.
            bool cancelled = work.Complete();
            Post(() => {
                try
                {
                    if(!cancelled && !work.Cancelled && !disposed && !microphoneMuted && replayEnabled &&
                        ReferenceEquals(running,work) && work.PreviewEpoch==replayEpoch)
                        CurrentReplay=work.PreviewWave;
                    Finish(work, outcome, cancelled);
                }
                finally
                {
                    CurrentReplay=null;
                    if(work.PreviewWave!=null)Array.Clear(work.PreviewWave,0,work.PreviewWave.Length);
                    work.PreviewWave=null;
                }
            });
        }

        private Task<AudioOutcome> RunWork(Work work)
        {
            if(work.Meter!=null)
                return work.Meter.Capture(work.Token,(value,speak)=>Post(()=>{
                    var update=work.Meter.Progress;
                    if(!disposed && !microphoneMuted && running==work && !work.Cancelled && update!=null)
                        update(value,speak);
                }));
            if (work.Release != null && work.Release.Task.IsCompleted)
                return Task.FromResult(new AudioOutcome(null, "Hold the orb while you speak."));
            Action<string> status = message => Publish(work, message);
            var liveLevel = work.PreviewLevel ?? outputLevel;
            Func<CancellationToken, Action<string>, Task<AudioOutcome>> play = null;
            if (work.Recording!=null && work.Recording.IsReplay)
            {
                if (!replayEnabled || !work.Recording.CanReplay || VoicePolicy.PrivateReview)
                    return Task.FromResult(new AudioOutcome(null,"Recording no longer available."));
                play = (token, update) => WindowsSpeech.ReplayMyCapture(work.Recording,token,update,
                    work.PreviewVolume??volume, liveLevel);
            }
            else if (work.Recording != null)
                play = (token, update) => WindowsSpeech.SpeakRecording(work.Recording, token, update, renderMuted,
                    work.PreviewVolume ?? 100, liveLevel);
            else if (work.Mode == AudioMode.WakeCue)
                play = (token, update) => PlayWakeCue(work, token, update);
            else if (work.Mode == AudioMode.Speak)
            {
                if (work.Prepared == null && LocalSpeech.Available(work.Voice))
                    work.Prepared = WindowsSpeech.RenderSpeech(work.Text, work.Voice, work.Rate, work.Token);
                if (work.Prepared != null)
                    work.Prepared.ContinueWith(_ => Post(() => {
                        if (disposed || running != work || work.Cancelled) return;
                        work.AudioReady = true;
                        PrepareNextSegment();
                    }), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                play = (token, update) => WindowsSpeech.Speak(work.Text, work.Voice, work.Rate, work.Pitch, token, update, renderMuted,
                    outputLevel: outputLevel, trace: work.Trace, prepared: work.Prepared,
                    playbackRateApplied: value => work.RealisedRate = value, cursor: work.Cursor);
            }
            if (play != null)
            {
                if (!work.AllowReplyInterruptions) return play(work.Token, status);
                // The local detector owns the first complete word while it warms.
                // Avoid spinning up a second decoder in competition with it.
                if (work.InterruptionPermission().Enabled && !CutInRecognizer.Ready && CutInRecognizer.PendingPrimary == null)
                    WindowsSpeech.PrimeInterruptions();
                return ReplyInterruption.Play(play,
                    (token, update, interrupt) => ListenWhileSpeaking(work, token, update, interrupt),
                    work.Token, status, work.Join, work.Timing);
            }
            if (work.Enrol != null) return RecordSpeaker(work, status);
            if (recognizeFixture != null)
                return recognizeFixture(work.Mode == AudioMode.Wake, work.Token);
            if (work.Diagnostic != null)
                return LocalSpeech.Recognize(null, work.Token, status, level => PublishInputLevel(work, level));
            return WindowsSpeech.Recognize(work.Mode == AudioMode.Wake, work.Token, status,
                commandsOnly: work.CommandsOnly, approvedApps: ApprovedAppAliases, inputLevel: level => PublishInputLevel(work, level),
                release: work.Release == null ? null : work.Release.Task, trace: work.Trace,
                preview:work.PreviewEpoch==0?null:new Action<byte[]>(wave=>{
                    if(wave!=null && wave.Length>44 && wave.Length<=610000 && !work.Token.IsCancellationRequested)
                        work.PreviewWave=(byte[])wave.Clone();
                }),
                speaker: Speaker, caption: text => Post(() =>
                {
                    var update = Caption;
                    if (update != null && !disposed && ReferenceEquals(running, work) && !work.Cancelled)
                        update(text);
                }));
        }

        private async Task<AudioOutcome> RecordSpeaker(Work work, Action<string> status)
        {
            try
            {
                status("Preparing the local voice filter…");
                Speaker.Prepare(work.Token);
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(work.Token))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(12));
                    var audio = await SpeechMicrophone.Record(limit.Token, status, level => PublishInputLevel(work, level),
                        delegate { }, delegate { }).ConfigureAwait(false);
                    if (audio == null) return new AudioOutcome(null, "I didn't hear clear speech. Try that line again.");
                    try
                    {
                        status("Checking the sample locally…");
                        work.Sample = Speaker.EnrolSample(audio, limit.Token);
                        return new AudioOutcome(null, work.Sample == null ? "Speak clearly for a few seconds, then pause." : "Sample ready.");
                    }
                    finally { Array.Clear(audio, 0, audio.Length); }
                }
            }
            catch (OperationCanceledException)
            {
                work.Token.ThrowIfCancellationRequested();
                return new AudioOutcome(null, "Recording timed out. Try a shorter reading.");
            }
            catch (Exception error)
            {
                if (!BusyRoom.Recoverable(error)) throw;
                return new AudioOutcome(null, "Check the local Busy Room installation and microphone.");
            }
        }

        private void PublishInputLevel(Work work, int level)
        {
            if (work.HudInput != null) work.HudInput.Measure(level, System.Diagnostics.Stopwatch.GetTimestamp());
            Post(() =>
            {
                var update = InputLevel;
                if (update != null && !disposed && ReferenceEquals(running, work) && !work.Cancelled)
                    update(level);
            });
        }

        private async Task<AudioOutcome> PlayWakeCue(Work work, CancellationToken output, Action<string> status)
        {
            output.ThrowIfCancellationRequested();
            // Never play unproven user-directory recordings. Skip the cue and
            // allow the command immediately if the model is still being verified.
            if (!renderMuted && !RvcSpeech.Verified) return null;
            bool neutral = VoicePolicy.NeutralAddress;
            byte[] recording = neutral ? OpeningAudio.NeutralCue() : OpeningAudio.YesCue();
            if (neutral && recording == null) return null;
            if (recording != null)
                return await WindowsSpeech.PlayWakeRecording(recording, output, status, renderMuted,
                    outputLevel, work.Trace).ConfigureAwait(false);
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(output))
            {
                // If no acknowledgement has been cached yet, go straight to capture.
                // Model initialisation continues independently of this short deadline.
                deadline.CancelAfter(TimeSpan.FromMilliseconds(2200));
                try
                {
                    Task<byte[]> prepared = null;
                    if (RvcSpeech.Trained(work.Voice))
                    {
                        prepared = RvcSpeech.Render("Yes, sir.", true, work.Voice, deadline.Token);
                        if (await Task.WhenAny(prepared, Task.Delay(180, deadline.Token)).ConfigureAwait(false) != prepared)
                        {
                            deadline.Cancel();
                            output.ThrowIfCancellationRequested();
                            return null;
                        }
                    }
                    return await WindowsSpeech.Speak("Yes, sir.", work.Voice, work.Rate, work.Pitch, deadline.Token, status,
                        renderMuted, wakeCue: true, outputLevel: outputLevel, trace: work.Trace, prepared: prepared).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    output.ThrowIfCancellationRequested();
                    return null;
                }
            }
        }

        internal static async Task<AudioOutcome> ListenForInterruption(CancellationToken token, Action<string> status,
            Action interrupt = null, bool holdUntilPlaybackStops = false, string reply = null, Action<string,string> observed = null,
            bool stopOnly = false, ReplyInterruption.ClipJoin join = null, ReplyInterruption.StopTiming timing = null)
        {
            token.ThrowIfCancellationRequested();
            using (var echo = new EchoCapture(token, !ReplyInterruption.AcceptPhrase("stop", reply)))
            {
                var heard = await ReplyInterruption.ListenMeasured(echo.Stream, echo.Token, status, interrupt, reply, observed, stopOnly, echo.Evidence, join,timing).ConfigureAwait(false);
                if (heard.Woke && holdUntilPlaybackStops)
                {
                    // Play cancels the monitor after it has stopped output. Keep the devices owned
                    // until that signal so follow-up dictation cannot race the old playback.
                    try { await Task.Delay(Timeout.Infinite, echo.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                }
                return heard;
            }
        }

        private async Task<AudioOutcome> ListenWhileSpeaking(Work work, CancellationToken playback, Action<string> status,
            Action interrupt)
        {
            // Each mute invalidates the current capture. A later unmute arms a fresh
            // stream only after that device has closed, without replaying speech.
            while (!playback.IsCancellationRequested)
            {
                var permission = work.InterruptionPermission();
                using (var microphone = CancellationTokenSource.CreateLinkedTokenSource(playback, permission.Token))
                {
                    if (!permission.Enabled)
                    {
                        try { await Task.Delay(Timeout.Infinite, microphone.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) { }
                        continue;
                    }
                    try
                    {
                        microphone.Token.ThrowIfCancellationRequested();
                        string cue = null;
                        Action<string,string> remember = (_, phrase) => cue = phrase;
                        Action accepted = () => {
                            if (microphone.IsCancellationRequested) return;
                            work.AcceptedCue = cue;
                            interrupt();
                        };
                        AudioOutcome result;
                        if (interruptionFixture == null)
                            result = await ListenForInterruption(microphone.Token, status, accepted, true, work.EchoContext, remember, work.StopOnly, work.Join,work.Timing).ConfigureAwait(false);
                        else
                            using (var audio = interruptionFixture(microphone.Token))
                                result = await ReplyInterruption.ListenMeasured(audio, microphone.Token, status, accepted, work.EchoContext, remember, work.StopOnly, null, work.Join,work.Timing).ConfigureAwait(false);
                        if (!microphone.IsCancellationRequested) return result;
                    }
                    catch (OperationCanceledException) { if (!microphone.IsCancellationRequested) throw; }
                }
            }
            return null;
        }

        private void Publish(Work work, string status)
        {
            if (work.Mode == AudioMode.Wake) work.WakeListening = status == "Wake listening · microphone active.";
            if (work.HudInput != null)
            {
                if (status.StartsWith("Listening", StringComparison.Ordinal) || status.StartsWith("Recording", StringComparison.Ordinal))
                    work.HudInput.Start(System.Diagnostics.Stopwatch.GetTimestamp());
                else if (status.StartsWith("Transcribing", StringComparison.Ordinal) || status.StartsWith("Checking", StringComparison.Ordinal) ||
                    status.StartsWith("Busy Room", StringComparison.Ordinal)) work.HudInput.End();
            }
            if (work.Mode == AudioMode.Capture && work.EchoContext != null)
            {
                // Time the capture callbacks on the worker, independent of UI
                // dispatch delays. A deliberate pause opts out of echo filtering.
                if (status.StartsWith("Listening", StringComparison.Ordinal))
                    work.ListeningAt = System.Diagnostics.Stopwatch.GetTimestamp();
                else if (status.StartsWith("Recording", StringComparison.Ordinal) && work.ListeningAt > 0)
                    work.ImmediateSpeech = System.Diagnostics.Stopwatch.GetTimestamp() - work.ListeningAt <
                        System.Diagnostics.Stopwatch.Frequency * 350L / 1000;
            }
            Post(() =>
            {
                if (!disposed && ReferenceEquals(running, work) && !work.Cancelled)
                {
                    if (status == "Speaking.")
                    {
                        work.Playing = true;
                        PrepareNextSegment();
                        var greeting = GreetingStarted;
                        if (work.Recording != null && !work.PreviewVolume.HasValue && greeting != null) greeting();
                        var started = ClipStarted;
                        if (started != null && work.Mode == AudioMode.Speak && work.Text != null && work.Diagnostic == null)
                        {
                            int duration = work.Text.Length * 62;
                            if (work.Prepared != null && work.Prepared.Status == TaskStatus.RanToCompletion)
                                using (var wave = new NAudio.Wave.WaveFileReader(new System.IO.MemoryStream(work.Prepared.Result, false)))
                                    duration = (int)wave.TotalTime.TotalMilliseconds;
                            started(work.Trace, work.Text, (int)Math.Round(duration / work.RealisedRate));
                        }
                    }
                    Report(status);
                }
            });
        }

        private void Post(Action callback)
        {
            try { context.Post(_ => callback(), null); }
            catch (ObjectDisposedException) { }
            catch (InvalidAsynchronousStateException) { }
        }

        private void Finish(Work work, AudioOutcome outcome, bool cancelled)
        {
            if (!ReferenceEquals(running, work))
                return;
            running = null;
            if (work.Mode == AudioMode.Speak && !cancelled && !work.Cancelled && outcome != null && !outcome.InterruptedReply)
            {
                hudOutputFailed = outcome.Status != "Voice ready.";
                // Clearing buffered clips below cannot stop later deltas from
                // the model. Never restart part-way through a failed answer.
                if (hudOutputFailed && work.Trace == trace && !work.StopOnly && work.Diagnostic == null)
                    streamFailed = true;
            }
            if (work.Enrol != null)
            {
                if (disposed || cancelled || work.Cancelled || microphoneMuted || outcome == null)
                {
                    if (work.Sample != null) Array.Clear(work.Sample, 0, work.Sample.Length);
                    if (!disposed) work.Enrol(null, "Recording cancelled.");
                }
                else work.Enrol(work.Sample, outcome.Status);
                if (!disposed) StartPending();
                return;
            }
            if (disposed)
                return;
            if (work.Diagnostic != null)
            {
                if(work.Meter!=null)
                {
                    work.Diagnostic(cancelled || work.Cancelled || microphoneMuted?null:outcome);
                    StartPending();
                    ArmWake();
                    return;
                }
                if (work.Mode == AudioMode.Speak)
                {
                    if (cancelled || work.Cancelled || microphoneMuted || soundMuted)
                        work.Diagnostic(null);
                    else if (outcome != null && outcome.InterruptedReply)
                        work.Diagnostic(new AudioOutcome(ReplyInterruption.CanonicalCue(work.AcceptedCue),
                            "Sample interrupted.", interruptedReply:true){Timing=work.Timing});
                    else work.Diagnostic(outcome);
                }
                else if (!cancelled && !work.Cancelled && !microphoneMuted)
                    work.Diagnostic(outcome);
                StartPending();
                return;
            }
            if (!cancelled && !work.Cancelled && outcome != null && outcome.InterruptedReply)
            {
                if (!work.StopOnly) RememberInterruptedReply(work);
                ClearSpeech();
                followUpRequested = lastSpeechSucceeded = false;
                InteractionTiming.Mark(Stage.Interrupted, work.Trace);
                LastInterruption = ReplyInterruption.CanonicalCue(work.AcceptedCue);
                var interrupted = ReplyInterrupted;
                if (interrupted != null) interrupted();
                ArmWake();
                return;
            }
            if (work.Mode == AudioMode.Speak)
            {
                incompleteSentence = !cancelled && !work.Cancelled && outcome != null &&
                    outcome.Status == "Voice ready." && !string.IsNullOrWhiteSpace(work.Text)
                    ? SpokenReply.UnfinishedSentence(incompleteSentence, work.Text)
                    : null;
                if (incompleteSentence != null && incompleteSentence.Length > ReplyTextLimit) incompleteSentence = null;
            }
            if (pending != null)
            {
                StartPending();
                return;
            }
            if (work.Mode == AudioMode.WakeCue && !cancelled && !work.Cancelled && !muted && wake && !wakeSuspended && !wakePaused)
            {
                Queue(AudioMode.Capture, null);
                return;
            }
            if (work.Continuation != null || spoken.Count != 0)
            {
                if (work.Mode == AudioMode.Speak && !cancelled && !work.Cancelled && !muted &&
                    outcome != null && outcome.Status == "Voice ready.")
                {
                    Queue(AudioMode.Speak, work.Continuation ?? spoken.Dequeue(), previousSpeech: work.Text);
                    return;
                }
                ClearSpeech();
            }
            if (work.Mode == AudioMode.Speak)
            {
                lastSpeechSucceeded = !cancelled && !work.Cancelled && !muted &&
                    outcome != null && outcome.Status == "Voice ready.";
                recentReplyTail = lastSpeechSucceeded && work.Text != null
                    ? work.Text.Substring(Math.Max(0, work.Text.Length - 120)) : null;
                if (followUpRequested)
                {
                    followUpRequested = false;
                    if (lastSpeechSucceeded)
                    {
                        lastSpeechSucceeded = false;
                        trace = Guid.NewGuid();
                        Queue(AudioMode.Capture, null, previousSpeech: recentReplyTail);
                        return;
                    }
                }
            }
            if (!cancelled && !work.Cancelled && !muted && outcome != null)
            {
                if (work.ImmediateSpeech && ReplyInterruption.IsReplyTail(work.EchoContext, outcome.Transcript))
                {
                    // One clean follow-up without recursion or automatic action.
                    Queue(AudioMode.Capture, null);
                    return;
                }
                if (outcome.Woke) InteractionTiming.Mark(Stage.Wake, work.Trace);
                if (outcome.Transcript != null) InteractionTiming.Mark(Stage.Transcript, work.Trace);
                if (outcome.MicrophoneFailed)
                    wakePaused = true;
                if (outcome.Status != null)
                    Report(outcome.Status);
                if (outcome.Woke && !wakeSuspended && wake && !wakePaused)
                {
                    if (outcome.Transcript != null)
                    {
                        var command = Transcript;
                        if (command != null) command(outcome.Transcript);
                        ArmWake();
                    }
                    else Queue(soundMuted || volume == 0 ? AudioMode.Capture : AudioMode.WakeCue, null);
                    return;
                }
                var accepted = Transcript;
                if (accepted != null && outcome.Transcript != null)
                    accepted(outcome.Transcript);
            }
            ArmWake();
        }

        private void Report(string message)
        {
            var update = Status;
            if (update != null)
                update(message);
        }

        private enum AudioMode { Wake, WakeCue, Capture, Speak }

        private sealed class Work : IDisposable
        {
            internal readonly AudioMode Mode;
            internal readonly Guid Trace;
            internal bool Playing;
            internal double RealisedRate = 1;
            internal Task<byte[]> Prepared;
            internal readonly string QueuedText;
            internal readonly string Text;
            internal readonly string Continuation;
            internal readonly WindowsSpeech.ReplyCursor Cursor;
            internal readonly string Voice;
            internal readonly int Rate;
            internal readonly int Pitch;
            internal readonly int? PreviewVolume;
            internal readonly SpeechOutputLevel PreviewLevel;
            internal readonly HudCapture HudInput;
            internal volatile bool WakeListening;
            internal readonly bool CommandsOnly;
            internal readonly RecordedVoice Recording;
            internal bool AudioReady;
            internal readonly bool AllowReplyInterruptions;
            internal readonly ReplyInterruption.ClipJoin Join;
            internal volatile string AcceptedCue;
            internal ReplyInterruption.StopTiming Timing;
            internal int PreviewEpoch;
            internal byte[] PreviewWave;
            internal bool StopOnly;
            internal string EchoContext;
            internal long ListeningAt;
            internal bool ImmediateSpeech;
            internal readonly Action<AudioOutcome> Diagnostic;
            internal MicrophoneMeter Meter;
            internal Action<float[], string> Enrol;
            internal float[] Sample;
            internal readonly CancellationToken Token;
            internal sealed class Permission
            {
                internal readonly bool Enabled;
                private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
                internal readonly CancellationToken Token;

                internal Permission(bool enabled) { Enabled = enabled; Token = lifetime.Token; }
                internal void End() { lifetime.Cancel(); lifetime.Dispose(); }
            }
            internal readonly TaskCompletionSource<bool> Release;
            private readonly object gate = new object();
            private CancellationTokenSource source;
            private Permission interruption;
            private int cancellationRequested;

            internal bool Cancelled { get { return Volatile.Read(ref cancellationRequested) != 0; } }

            internal Work(AudioMode mode, string text, string voice, int rate, int pitch, bool commandsOnly,
                RecordedVoice recording, bool allowReplyInterruptions, Action<AudioOutcome> diagnostic, int? previewVolume, bool held, Guid trace)
            {
                Mode = mode;
                Trace = trace;
                QueuedText = text;
                Text = text;
                // A short numeric caption can expand beyond the renderer limit.
                // Keep any remainder with this work so cancellation discards it,
                // without consuming another slot in the bounded stream queue.
                if (mode == AudioMode.Speak && text != null && RvcSpeech.Trained(voice))
                {
                    int cut = WindowsSpeech.ReadoutBoundary(text);
                    if (cut < text.Length)
                    {
                        Text = text.Substring(0, cut).TrimEnd();
                        Continuation = text.Substring(cut).TrimStart();
                    }
                }
                if (mode == AudioMode.Speak && Text != null && LocalSpeech.UsesLocalRenderer(voice) &&
                    SpokenReply.Boundary(new StringBuilder(Text), 0, Text.Length + 1) > 0)
                    Cursor = new WindowsSpeech.ReplyCursor();
                Voice = voice;
                Rate = rate;
                Pitch = pitch;
                PreviewVolume = previewVolume;
                if (previewVolume.HasValue)
                {
                    PreviewLevel = new SpeechOutputLevel();
                    PreviewLevel.Set(previewVolume.Value);
                }
                if (mode == AudioMode.Capture) HudInput = new HudCapture();
                CommandsOnly = commandsOnly;
                Recording = recording;
                AllowReplyInterruptions = allowReplyInterruptions;
                if (allowReplyInterruptions && (mode == AudioMode.Speak || mode == AudioMode.WakeCue))
                    Join = new ReplyInterruption.ClipJoin();
                Diagnostic = diagnostic;
                if (held) Release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                source = new CancellationTokenSource();
                Token = source.Token;
            }

            internal Permission InterruptionPermission()
            {
                lock (gate) return interruption;
            }

            internal void SetInterruptionEnabled(bool value)
            {
                if (!AllowReplyInterruptions) return;
                Permission previous;
                lock (gate)
                {
                    if (source == null || (interruption != null && interruption.Enabled == value)) return;
                    previous = interruption;
                    interruption = new Permission(value);
                }
                if (previous != null) previous.End();
            }

            internal void Cancel()
            {
                Interlocked.Exchange(ref cancellationRequested, 1);
                lock (gate)
                {
                    if (source != null && !Token.IsCancellationRequested)
                        source.Cancel();
                }
            }

            internal bool Complete()
            {
                lock (gate)
                {
                    bool cancelled = Cancelled;
                    if (source != null)
                    {
                        source.Dispose();
                        source = null;
                    }
                    if (interruption != null)
                    {
                        interruption.End();
                        interruption = null;
                    }
                    return cancelled;
                }
            }

            public void Dispose()
            {
                Complete();
            }
        }
    }

    internal sealed class AudioOutcome
    {
        internal ReplyInterruption.StopTiming Timing;
        internal readonly string Transcript;
        internal readonly string Status;
        internal readonly bool MicrophoneFailed;
        internal readonly bool Woke;
        internal readonly bool InterruptedReply;
        internal readonly bool MicrophoneChanged;

        internal AudioOutcome(string transcript, string status, bool microphoneFailed = false, bool woke = false,
            bool interruptedReply = false, bool microphoneChanged = false)
        {
            Transcript = transcript;
            Status = status;
            MicrophoneFailed = microphoneFailed;
            Woke = woke;
            InterruptedReply = interruptedReply;
            MicrophoneChanged = microphoneChanged;
        }

        internal static AudioOutcome DefaultMicrophoneChanged()
        {
            return new AudioOutcome(null, "Windows changed the default microphone. Press Talk to use the new input.",
                microphoneFailed: true, microphoneChanged: true);
        }
    }
}
