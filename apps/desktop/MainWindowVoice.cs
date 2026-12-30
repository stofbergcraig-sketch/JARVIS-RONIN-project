using System;
using System.Text;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private WindowsVoice voice;
        private ToolStripItem talk;
        private Label voiceStatus;
        private VoiceCaption voiceCaption;
        private string captionText;
        private bool captioning, dictateToBox, wakeAcknowledged;
        private const int MaxHandsFreeFollowUps = 6;
        private CheckBox mute, microphoneMute;
        private bool MicrophoneBlocked { get { return minimized || (microphoneMute != null && microphoneMute.Checked); } }
        private int spokenSegments;
        private bool wakeEnabled, speakTurn, queuedAudio, speechCapReached, readFinalAfterMute;
        private string deferredTranscript;
        private VoiceSettingsDialog openVoiceDialog;
        private int followUps;
        private bool currentVoiceTurn, startFollowUpsOnTranscript, conversationInvitation;
        private readonly StringBuilder spokenRemainder = new StringBuilder();
        private readonly StringBuilder streamingAudioText = new StringBuilder();

        private bool VoiceIsActive { get { return voice != null && voice.IsActive; } }

        private bool startupGreetingPending = true;

        private void StartVoice()
        {
            if (assistant == null || voice != null)
                return;
            voice = new WindowsVoice(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext(),VoicePolicy.Isolated);
            voice.Speaker = new BusyRoom(assistant.DataDirectory);
            ApplyInterruptPreferences();
            core.ReadPulse = () => voice == null ? -1 : voice.PlaybackPulse;
            voice.ReplyInterrupted += () =>
            {
                if(studio!=null && studio.Ready && studio.Timeline.Narrating)studio.Action("pause");
                voice.IncludeUnqueuedReply(spokenRemainder.ToString());
                core.InterruptRipple();
                if (closing) return;
                string cue = voice.LastInterruption;
                if (cue == "stop")
                {
                    // Stop is final until the user explicitly asks to resume.
                    // Do not listen for an approval or feed later stream chunks
                    // back to the player. Keep independent work intact.
                    PausePilot();
                    PauseTurnAudio();
                    FinishReveal();
                    UpdateActions();
                    voiceStatus.Text = voice.HasResume ? ResumeHint : "Speech stopped.";
                    return;
                }
                if (ReplyInterruption.CancelPhrase(cue) || ReplyInterruption.PageRevision(cue, true) > 0)
                {
                    PauseTurnAudio();
                    Submit(cue, CommandSource.Voice);
                    return;
                }
                BeginTalk(fromSpokenInterruption: true);
            };
            voice.ClipStarted += PaceClip;
            voice.GreetingStarted += () => BeginIntro(false);
            voice.InputLevel += level =>
            {
                if (hearingTest != null && !hearingTest.IsDisposed && !MicrophoneBlocked) hearingTest.MeasureInput(level);
                else if (!closing && captioning && !MicrophoneBlocked) core.SetSignal(level / 100f);
            };
            voice.Caption += message =>
            {
                if (closing || !Visible || !captioning || hearingTest != null || string.IsNullOrWhiteSpace(message)) return;
                captionText = SpokenAddress.Correct(message.Trim());
                if (captionText.Length > 180) captionText = "…" + captionText.Substring(captionText.Length - 179);
                if (openVoiceDialog != null && !openVoiceDialog.IsDisposed)
                    openVoiceDialog.ShowVoiceResult("Hearing: " + captionText);
                else
                    PlaceVoiceCaption();
            };
            LocationChanged += (_, __) => PlaceVoiceCaption();
            voice.Status += PresentVoiceStatus;
            voice.Transcript += message =>
            {
                if (closing || !Visible || changingShortcut || MicrophoneBlocked || hearingTest != null)
                    return;
                message = SpokenAddress.Correct(message);
                if (openVoiceDialog != null)
                {
                    if (!openVoiceDialog.IsDisposed)
                        openVoiceDialog.ShowVoiceResult("Heard: " + message);
                    return;
                }
                if (dictateToBox)
                {
                    dictateToBox = false;
                    message=learned.Apply(message);
                    string current = command.Text.TrimEnd();
                    string draft = current.Length == 0 ? message : current + " " + message;
                    if (draft.Length > command.MaxLength)
                    {
                        ShowState("Draft is full");
                        voiceStatus.Text = "Shorten the draft and dictate again.";
                        return;
                    }
                    command.Text = draft;
                    command.SelectionStart = draft.Length;
                    command.Focus();
                    voiceStatus.Text = "Draft ready · edit or send.";
                    ShowState("Dictation ready");
                    return;
                }
                if(ObserveHeardPhrase(message))return;
                if (hasTurn && IsInterruptionCommand(message))
                    Submit(message, CommandSource.Voice);
                else if (RoutineActive && IntentRouter.IsStop(message))
                    StopTurn();
                else if (hasTurn && !RoutineActive)
                    deferredTranscript = message;
                else if (!hasTurn)
                    SubmitVoiceTranscript(message);
            };
            RefreshVoiceAliases();
            ApplyMicrophoneState();
            PlayStartupGreeting();
            UpdateActions();
        }

        private void PlayStartupGreeting()
        {
            if (!startupGreetingPending || closing || voice == null || QuietSpeech) return;
            startupGreetingPending = false;
            // Never replace a live request, a capture or an answer already under way.
            if (hasTurn || voice.IsTurnActive || orbVolume.Level == 0) return;
            if (assistant == null || assistant.Preferences.StartupMode == 2) return;
            try
            {
                var recording = assistant.OpeningVoice(assistant.Preferences.StartupMode);
                if (recording != null) voice.SpeakRecording(recording);
                else voiceStatus.Text = "The startup clip is unavailable. Check Voice settings.";
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                voiceStatus.Text = "The startup recording couldn't be verified. Check the HERMES voice pack.";
            }
            UpdateActions();
        }

        private void PresentVoiceStatus(string message)
        {
            if(VoiceIsActive)DiscardDraft(false);
            if (closing) return;
            bool cueUpdate = message == "Preparing speech…" || message == "Speaking.";
            bool capture = IsVoiceListening(message) || message.StartsWith("Recording ·", StringComparison.Ordinal);
            bool woke = message == "Wake detected.";
            if (MicrophoneBlocked && (woke || capture || message.StartsWith("Speaking · mic active", StringComparison.Ordinal) ||
                message.StartsWith("Wake listening", StringComparison.Ordinal)))
                message = microphoneMute.Checked ? "Microphone muted." : "Microphone paused while minimised.";
            wakeAcknowledged = !MicrophoneBlocked && (woke || (wakeAcknowledged && cueUpdate));
            if (woke && wakeAcknowledged)
            {
                ExitDream();
                core.EndIntro();
                dictateToBox = false;
                startFollowUpsOnTranscript = true;
            }

            if (message == "Wake listening · microphone active.")
                message = voice != null && voice.Speaker != null && voice.Speaker.Enabled ?
                    "Busy Room · mic active · say “Hey " + RoninIdentity.Spoken + "” clearly" :
                    assistant != null && assistant.Preferences.ShortWake ?
                    "Local standby · mic active · say “" + RoninIdentity.Spoken + "” or “Hey " + RoninIdentity.Spoken + "”" : "Local standby · mic active · say “Hey " + RoninIdentity.Spoken + "”";
            voiceStatus.Text = wakeAcknowledged ? "Wake detected · get ready to speak." : message;
            captioning = !MicrophoneBlocked && capture;
            if (!captioning)
            {
                core.SetSignal(0);
                if (!message.StartsWith("Transcribing", StringComparison.Ordinal)) ClearVoiceCaption();
            }
            if (openVoiceDialog != null && !openVoiceDialog.IsDisposed)
                openVoiceDialog.ShowVoiceResult(voiceStatus.Text);
            if (hearingTest != null && !hearingTest.IsDisposed)
                hearingTest.UpdateCaptureStatus(voiceStatus.Text);
            UpdateCoreActivity();
            UpdateActions();
        }

        private static bool IsVoiceListening(string message)
        {
            return message.StartsWith("Listening ·", StringComparison.Ordinal) ||
                message.StartsWith("Listening for a local command ·", StringComparison.Ordinal);
        }

        private void PlaceVoiceCaption()
        {
            if (closing || !Visible || string.IsNullOrEmpty(captionText) || openVoiceDialog != null) return;
            if (voiceCaption == null || voiceCaption.IsDisposed)
                voiceCaption = new VoiceCaption(ink, surface);
            voiceCaption.UpdateCaption(this, captionText, ScalePixels(350), ScalePixels(55), ScalePixels(8));
        }

        private void ClearVoiceCaption()
        {
            captioning = false;
            captionText = null;
            if (voiceCaption != null && !voiceCaption.IsDisposed) voiceCaption.Hide();
        }

        private void RefreshVoiceAliases()
        {
            if (assistant == null || voice == null) return;
            try { voice.ApprovedAppAliases = assistant.Store.ListGrants(Capability.App).Select(pair => pair.Key).ToArray(); }
            catch (Exception error) { if (!Program.IsStorageError(error)) throw; voice.ApprovedAppAliases = null; }
        }

        private CancellationTokenSource chatWarmup;
        private DateTime lastWarmup;

        private async void PrepareChat()
        {
            if (closing || VoicePolicy.Isolated || assistant == null || !assistant.Preferences.AutoChat || hasTurn ||
                assistant.Preferences.CommandsOnly || chatWarmup != null || !Visible ||
                (MicrophoneBlocked && QuietSpeech) || DateTime.UtcNow - lastWarmup < TimeSpan.FromMinutes(4)) return;
            using (var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(60)))
            {
                chatWarmup = lifetime;
                try
                {
                    // Only speculative work waits. Real turns can use chat immediately.
                    // Avoid two large model loads fighting for RAM on first unmute.
                    while (RvcSpeech.Warming || hasTurn)
                    {
                        await System.Threading.Tasks.Task.Delay(250, lifetime.Token);
                        if (closing || !Visible || (MicrophoneBlocked && QuietSpeech) ||
                            assistant.Preferences.CommandsOnly || !assistant.Preferences.AutoChat) return;
                    }
                    if (await assistant.Chat.PrepareLocalAsync(true, lifetime.Token))
                        lastWarmup = DateTime.UtcNow;
                }
                catch (OperationCanceledException) { }
                finally { chatWarmup = null; }
            }
        }

        private void ChangeSoundMute()
        {
            if(!QuietSpeech) DismissReplyCaption();
            if (voice == null) return;
            voice.SetSoundMuted(QuietSpeech);
            if (!QuietSpeech) { PlayStartupGreeting(); PrepareChat(); OfferAutomaticBriefing(); }
            else { CancelBriefing(); core.EndIntro(); }
            if (QuietSpeech) paceSpeech = false;
            if (speakTurn)
            {
                ClearSpokenStream();
                readFinalAfterMute = true;
            }
        }

        private void ApplyVoiceSettings()
        {
            if(wakeEnabled || orbActive || MicrophoneBlocked)DiscardDraft(false);
            if (voice == null)
                return;
            voice.SetSoundMuted(QuietSpeech);
            var options = assistant.Preferences;
            orbVolume.Level = options.VoiceVolume;
            RefreshGain();
            bool standby=(wakeEnabled || orbActive) && Visible && !MicrophoneBlocked;
            if(standby && ComposerHasInput)
            {
                // A user entering Minimalist can request standby whilst the
                // previous draft is still closing its input device.
                draft.RestoreStandby=true;
                standby=false;
            }
            voice.Configure(options.Voice, options.VoiceRate, standby,
                false, options.VoicePitch, options.CommandsOnly && !orbActive && !checkpoint.AwaitingNote &&
                !waitingForInboxNote && !waitingForInboxTime && !waitingForReminderTitle, options.VoiceVolume);
            if (MicrophoneBlocked)
                voiceStatus.Text = microphoneMute.Checked ? "Microphone muted." : "Microphone paused while minimised.";
        }

        private void ApplyMicrophoneState()
        {
            if(MicrophoneBlocked && finishMeter!=null)finishMeter();
            if(MicrophoneBlocked)DiscardDraft(false);
            if (voice == null) return;
            if (MicrophoneBlocked)
            {
                if (hearingTest != null) hearingTest.Close();
                wakeAcknowledged = false;
                core.SetSignal(0);
                followUps = 0;
                dictateToBox = false;
                startFollowUpsOnTranscript = false;
                deferredTranscript = null;
                ClearVoiceCaption();
            }
            voice.SetMicrophoneMuted(MicrophoneBlocked);
            if (!MicrophoneBlocked) PrepareChat();
            ApplyVoiceSettings();
            UpdateCoreActivity();
        }

        private void BeginTalk(bool fromSpokenInterruption = false)
        {
            if(!ReleaseComposerForTalk())return;
            if (fromSpokenInterruption) PausePilot();
            // F8 may silence a reply even while the microphone is deliberately off.
            // Never open the mic or stop an independent task in this branch.
            if (MicrophoneBlocked)
            {
                if (voice != null && (voice.IsTurnActive || speakTurn))
                {
                    StopSpeakingOnly();
                    UpdateActions();
                }
                voiceStatus.Text = voice != null && voice.HasResume
                    ? "Microphone muted. Type “Go on” to continue the reply."
                    : "Microphone muted. Unmute it to talk.";
                return;
            }
            if (VoiceLaunchReview && voice != null && !MicrophoneBlocked)
            {
                voice.ListenOnce();
                return;
            }
            StartVoiceCapture(false, saveReply: !fromSpokenInterruption, preserveTask: fromSpokenInterruption || voice != null && voice.SpeechInFlight);
        }

        private bool BeginOrbVoiceCapture()
        {
            return ReleaseComposerForTalk() && StartVoiceCapture(false, held: true, saveReply: true);
        }

        private void EndOrbVoiceCapture()
        {
            if (voice != null) voice.FinishHeldCapture();
        }

        private void BeginDictation()
        {
            if(!ReleaseComposerForTalk() || MicrophoneBlocked)return;
            if (orbActive) minimalBox.Checked = false;
            StartVoiceCapture(true);
        }

        private bool StartVoiceCapture(bool draft, bool held = false, bool saveReply = false, bool preserveTask = false)
        {
            FinishReveal();
            if (voice == null || closing || !Visible || MicrophoneBlocked || hearingTest != null || launchRequest != null || changingShortcut)
                return false;
            if (saveReply) voice.BookmarkManualInterruption(spokenRemainder.ToString());
            if (preserveTask) PauseTurnAudio();
            // This is the user-controlled interrupt even while synthesis or a cloud request is active.
            speakTurn = false;
            wakeAcknowledged = false;
            dictateToBox = draft;
            startFollowUpsOnTranscript = !draft && !held;
            if (held) followUps = 0;
            deferredTranscript = null;
            ClearSpokenStream();
            voice.SuspendWake(true);
            if (hasTurn && !preserveTask)
            {
                if (RoutineActive) CancelRoutine();
                CancelAttachmentWork();
                session.Stop();
                HidePreview();
            }
            voiceStatus.Text = "Listening · opening microphone…";
            UpdateCoreActivity();
            RefreshVoiceAliases();
            bool listening = voice.ListenOnce(held);
            voice.SuspendWake(false);
            UpdateActions();
            return listening;
        }

        private void BeginTurnVoice(CommandSource source, Guid requestId = default(Guid))
        {
            pausedStream = null;
            if (voice == null)
                return;
            ClearSpokenStream();
            currentVoiceTurn = source == CommandSource.Voice;
            voice.BeginResponse(requestId, currentVoiceTurn);
            if (!currentVoiceTurn)
            {
                followUps = 0;
                startFollowUpsOnTranscript = false;
            }
            if (source == CommandSource.Desktop && voice.IsActive)
            {
                voice.Stop();
                voice.SuspendWake(true);
                ApplyVoiceSettings();
            }
            else
                voice.SuspendWake(true);
            attachmentSpeech = attachmentWork != null;
            // Expiring or removing the image must not change the destination
            // of a chunk already in transit from local inference.
            imageSpeech = assistant != null && assistant.Engine.Images.HasImage;
            speakTurn = !ScreenInUse && !(attachmentSpeech && OnlineSpeech) &&
                (source == CommandSource.Voice || assistant.Preferences.ReadTypedReplies);
            readFinalAfterMute = QuietSpeech;
        }

        private void QueueSpokenChunk(string text)
        {
            if (voice == null || !speakTurn || QuietSpeech || readFinalAfterMute || speechCapReached)
                return;
            // A visual answer is only identified on completion. Keep partial
            // text on the PC until we know where it came from.
            if (OnlineSpeech && (attachmentSpeech || imageSpeech || assistant.Engine.Images.HasImage)) return;
            streamingAudioText.Append(text);
            spokenRemainder.Append(text);
            while (spokenRemainder.Length > 0)
            {
                // Group later sentences to avoid exhausting the bounded playback queue.
                int boundary = spokenSegments < 2 ? SpokenBoundary(spokenRemainder, firstChunk: !queuedAudio) :
                    SpokenReply.Boundary(spokenRemainder, 190, 420);
                if (boundary == 0)
                    break;
                string sentence = spokenRemainder.ToString(0, boundary).Trim();
                spokenRemainder.Remove(0, boundary);
                if (sentence.Length != 0 && !QueueSpeech(sentence))
                    break;
            }
        }

        private bool QueueSpeech(string text)
        {
            bool accepted = voice.EnqueueSpeech(text);
            if (accepted)
            {
                if (spokenSegments == 0 && paceSpeech) nextPair = revealClock.ElapsedMilliseconds;
                spokenSegments++;
            }
            queuedAudio |= accepted;
            speechCapReached |= !accepted;
            if (!accepted)
                spokenRemainder.Clear();
            return accepted;
        }

        internal static int SpokenBoundary(StringBuilder text, bool firstChunk = false)
        {
            // Short, substantive opening sentences are already safe to synthesise.
            // Keep conversational acknowledgements attached to their explanation.
            if (firstChunk && text.Length >= 10)
            {
                int early = SpokenReply.Boundary(text, 8, 250);
                if (early > 0 && early <= 18)
                {
                    var opening = text.ToString(0, early).Trim();
                    if (opening.Contains(" ") && !System.Text.RegularExpressions.Regex.IsMatch(opening,
                        @"(?i)\b(sir|certainly|of course|sure|indeed|absolutely|good question|very well|all right)\b"))
                        return early;
                }
            }
            int boundary = SpokenReply.Boundary(text, firstChunk ? 18 : 58, 250);
            if (!firstChunk || boundary > 0 || text.Length < 66) return boundary;
            // A long opening sentence may take seconds to finish. Start synthesis
            // at a natural clause break, never inside a word or thousands separator.
            for (int i = 64; i + 1 < text.Length; i++)
                if ((text[i] == ',' || text[i] == ';' || text[i] == '—') && char.IsWhiteSpace(text[i + 1]))
                    return i + 1;
            return 0;
        }

        // Local commands bypass the conversation engine but share its audio and follow-up budget.
        private string localDisplay, localSpeech;
        private void ReportLocalReply(string message, CommandSource source, string spoken = null, bool saveFullText = false)
        {
            localDisplay=spoken==null ? null : message;
            localSpeech=spoken;
            workQuestion = null;
            if (spoken!=null && !saveFullText)
            {
                // Only the acknowledgement may be restored and read aloud in a later session.
                AppendCore(HermesTheme.AssistantName,message,ink,false);
                SaveMessage(HermesTheme.AssistantName,spoken);
                lastReply=message;
                ShowState(OrbFileCount>0 ? "Attachment ready" : "Ready");
                UpdateActions();
            }
            else ReportAttachment(message, false);
            if (voice == null || assistant == null) return;
            var id = Guid.NewGuid();
            BeginTurnVoice(source, id);
            CompleteTurnVoice(new TurnResult(id, TurnState.Complete, spoken ?? message));
        }

        private void CompleteTurnVoice(TurnResult result)
        {
            if (voice == null)
                return;
            bool privateText = attachmentSpeech || result.VisualContext;
            attachmentSpeech = imageSpeech = false;
            if (privateText && OnlineSpeech)
            {
                speakTurn = false;
                pausedStream = null;
                if (result.State == TurnState.Complete && !QuietSpeech &&
                    (currentVoiceTurn || assistant.Preferences.ReadTypedReplies))
                    ExplainPrivateSpeech(ReplyOrigin);
            }
            if (pausedStream != null && voice.HasResume && result.State == TurnState.Complete &&
                result.Message != null && result.Message.StartsWith(pausedStream, StringComparison.Ordinal))
                voice.IncludeUnqueuedReply(result.Message.Substring(pausedStream.Length));
            pausedStream = null;
            bool voiceReview = VoiceLaunchReview && !MicrophoneBlocked;
            if (voiceReview)
            {
                if (!QuietSpeech && assistant.Preferences.VoiceVolume > 0)
                {
                    string prompt = launchRequest.BraveAddress != null || launchCandidate.Alias == LaunchTargets.TuneAlias
                        ? result.Message : "I found " + launchCandidate.Alias + ".";
                    voice.ReadAnswer(prompt + " " + SpokenLaunchPrompt, interruptible: false);
                    voice.ListenAfterReply();
                }
                else voice.ListenOnce();
            }
            else if (speakTurn && !QuietSpeech && result.State != TurnState.Stopped)
            {
                if (result.CompletedAction == Capability.App)
                    voice.ReadAnswer(VoicePolicy.NeutralAddress ? "Right away." : "Right away, sir.");
                else if (result.State == TurnState.Complete && streamingAudioText.Length > 0)
                {
                    string streamed = streamingAudioText.ToString();
                    if (!speechCapReached && result.Message.StartsWith(streamed, StringComparison.Ordinal) && result.Message.Length > streamed.Length)
                        QueueSpokenChunk(result.Message.Substring(streamed.Length));
                    if (!speechCapReached && spokenRemainder.Length > 0)
                        QueueSpeech(spokenRemainder.ToString().Trim());
                    if (!queuedAudio)
                        voice.ReadAnswer(result.Message);
                }
                else
                    voice.ReadAnswer(result.Message);
            }
            if (speakTurn && currentVoiceTurn && followUps > 0 && assistant.Preferences.VoiceVolume > 0 && !QuietSpeech && !MicrophoneBlocked &&
                result.State == TurnState.Complete && (assistant.Preferences.HandsFree || result.ProviderContext || conversationInvitation))
            {
                followUps--;
                voice.ListenAfterReply();
            }
            else
                followUps = 0;
            speakTurn = false;
            currentVoiceTurn = false;
            conversationInvitation = false;
            ClearSpokenStream();
            voice.SuspendWake(launchRequest != null);
            string next = deferredTranscript;
            deferredTranscript = null;
            if (next != null)
                BeginInvoke(new Action(() => SubmitVoiceTranscript(next)));
        }

        private void ClearSpokenStream()
        {
            spokenRemainder.Clear();
            streamingAudioText.Clear();
            queuedAudio = false;
            spokenSegments = 0;
            speechCapReached = false;
        }

        private void CancelVoice(bool keepResume = false)
        {
            DiscardDraft(false);
            if (hearingTest != null) hearingTest.Close();
            speakTurn = false;
            wakeAcknowledged = false;
            followUps = 0;
            dictateToBox = false;
            currentVoiceTurn = false;
            startFollowUpsOnTranscript = false;
            conversationInvitation = false;
            deferredTranscript = null;
            ClearSpokenStream();
            if (voice != null)
            {
                if (keepResume) voice.StopWithBookmark();
                else voice.Stop();
            }
        }

        private void SubmitVoiceTranscript(string transcript)
        {
            if (closing || !Visible || MicrophoneBlocked)
                return;
            transcript = SpokenAddress.ForCommand(transcript);
            string answer = IntentRouter.CommandText(transcript).TrimEnd('.', '!', '?').ToLowerInvariant();
            bool confirmLaunch = answer == "open it once" || answer == "open once";
            if (launchRequest != null)
            {
                if (!VoiceLaunchReview) return;
                if (confirmLaunch) ApproveLaunch(false);
                else if (answer == "cancel" || answer == "stop") FinishLaunchReview(true);
                else voiceStatus.Text = SpokenLaunchPrompt + " Press F8 to try again.";
                return;
            }
            if (confirmLaunch) return;
            // Follow-up capture can hear a new greeting before the wake grammar
            // has rearmed. Use the same local recording instead of asking chat.
            if (!RoutineActive && !InboxActive && voice != null && voice.TryFollowUpGreeting(transcript)) return;
            transcript = LocalIntents.CollapseRepeatedLaunch(transcript);
            if (startFollowUpsOnTranscript)
            {
                startFollowUpsOnTranscript = false;
                followUps = assistant.Preferences.HandsFree ? MaxHandsFreeFollowUps : 0;
            }
            var phrase = transcript.Trim().TrimEnd('.', '?', '!').Replace('’', '\'').ToLowerInvariant();
            conversationInvitation = phrase == "let's talk" || phrase == "let us talk";
            if (conversationInvitation) followUps = MaxHandsFreeFollowUps;
            if (phrase == "that's all" || phrase == "that is all")
                followUps = 0;
            Submit(transcript, CommandSource.Voice);
        }

        private string ResumeHint
        {
            get
            {
                if (MicrophoneBlocked || !(wakeEnabled || orbActive))
                    return "Speech paused. Type “Go on” to resume.";
                return "Speech paused. Say “Hey " + RoninIdentity.Spoken + ", go on” to resume.";
            }
        }

        private bool TryResumeSpeech(string text, CommandSource source, bool fromComposer)
        {
            if (TryInterruptionCommand(text, source, fromComposer)) return true;
            string phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text)
                .TrimEnd('.', '!', '?', ',', ' ').ToLowerInvariant());
            if (!System.Text.RegularExpressions.Regex.IsMatch(phrase,
                @"\A(?:(?:hey )?" + RoninIdentity.Key + @"[, ]+)?(?:please[, ]+)?(?:go on|continue speaking|continue your reply|finish what you were saying)\z",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant)) return false;
            if (RoutineActive || InboxActive || checkpoint.Pending || launchRequest != null) return false;
            if (fromComposer) command.Clear();
            Append("You", text, ink);
            if (hasTurn)
            {
                Append(HermesTheme.AssistantName, "I’ll finish the current request first.", ink);
                return true;
            }
            if (voice == null || !voice.HasResume)
            {
                ReportAttachment("There isn’t an interrupted reply to continue.", ShouldReadAttachment(source));
                return true;
            }
            if (QuietSpeech || orbVolume.Level <= 0 || !voice.ResumeSpeech())
            {
                ReportAttachment("Turn on " + RoninIdentity.Display + " speech, then say “Go on” to continue.", false);
                return true;
            }
            ShowState("Ready");
            UpdateActions();
            return true;
        }

        private void OpenVoiceSettings(object sender, EventArgs args)
        {
            ShowVoiceSettings(null);
        }

        private async void ShowVoiceSettings(SettingLink link)
        {
            voice.Stop();
            voice.SuspendWake(true);
            try
            {
                using (var dialog = new VoiceSettingsDialog(assistant, wakeEnabled, (name, rate, pitch, volume) =>
                {
                    if (QuietSpeech || volume == 0)
                    {
                        openVoiceDialog.ShowVoiceResult(QuietSpeech ? "Turn off Mute sound in " + RoninIdentity.Spoken + " to preview." :
                            "Raise " + RoninIdentity.Spoken + " volume above zero to preview.");
                        return;
                    }
                    voice.Configure(name, rate, false, false, pitch, volume: volume);
                    voice.Speak((VoicePolicy.NeutralAddress ? "Good evening. " : "Good evening, sir. ") + RoninIdentity.Spoken + " is ready when you are.");
                }, commandsOnly =>
                {
                    if (MicrophoneBlocked)
                    {
                        if (openVoiceDialog != null) openVoiceDialog.ShowVoiceResult("Unmute the microphone in " + RoninIdentity.Spoken + " before testing.");
                        return;
                    }
                    if(ComposerHasInput)
                    {
                        if(openVoiceDialog!=null)openVoiceDialog.ShowVoiceResult(ReleaseDraftInput);
                        return;
                    }
                    var options = assistant.Preferences;
                    voice.Configure(options.Voice, options.VoiceRate, false, false, options.VoicePitch, commandsOnly, options.VoiceVolume);
                    RefreshVoiceAliases();
                    voice.ListenOnce();
                }, (recording, volume) =>
                {
                    if (QuietSpeech || volume == 0)
                        openVoiceDialog.ShowVoiceResult(QuietSpeech ? "Turn off Mute sound in " + RoninIdentity.Spoken + " to preview." :
                            "Raise " + RoninIdentity.Spoken + " volume above zero to preview.");
                    else voice.SpeakRecording(recording, volume);
                }, voice))
                {
                    openVoiceDialog = dialog;
                    if (link != null) link.SelectPage(dialog);
                    if (await ShowInlineSheet(dialog,"Voice settings") == DialogResult.OK && !closing && !IsDisposed)
                    {
                        wakeEnabled = dialog.WakeEnabled;
                        SavePlayerOptions();
                        SyncInlineSettings();
                    }
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error))
                    throw;
                voiceStatus.Text = "Voice settings are unavailable.";
            }
            finally
            {
                openVoiceDialog = null;
                if(!closing && !IsDisposed)
                {
                    voice.Stop();
                    ApplyVoiceSettings();
                    SyncReadReplies();
                    voice.SuspendWake(false);
                    UpdateActions();
                }
            }
        }
    }
}
