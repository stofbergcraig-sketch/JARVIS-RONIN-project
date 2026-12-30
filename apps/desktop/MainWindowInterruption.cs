using System;
using System.Threading;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private string pausedStream;
        private PageChange pageChange;
        private string currentFileQuestion;

        private sealed class PageChange
        {
            internal CancellationTokenSource Operation;
            internal AttachedFile File;
            internal int Page;
            internal CommandSource Source;
            internal string Question;
        }

        private void ApplyInterruptPreferences()
        {
            if (voice != null) voice.SetReplyInterruptions(controlOptions.AllowInterruption);
        }

        private void PauseTurnAudio()
        {
            if (speakTurn && hasTurn) pausedStream = streamingAudioText.ToString();
            speakTurn = false;
            paceSpeech = false;
            followUps = 0;
            ClearSpokenStream();
        }

        // SpeakTurn may still be waiting for the first answer, even on a
        // muted turn. From the first accepted clip onwards the button
        // stays on speech through pauses between streaming segments.
        private bool SpeechToStop { get { return (voice != null && voice.SpeechInFlight) || (speakTurn && queuedAudio); } }

        private void StopSpeakingOnly()
        {
            bool speaking = speakTurn || SpeechToStop;
            if(studio!=null && !studio.IsDisposed)studio.Action("silent");
            if (speaking)
            {
                if (voice != null) voice.PauseSpeech(spokenRemainder.ToString());
                PauseTurnAudio();
                core.InterruptRipple();
                FinishReveal();
                UpdateActions();
            }
            voiceStatus.Text = voice != null && voice.HasResume ? ResumeHint :
                speaking ? "Speech stopped." : "No speech is playing.";
        }

        private void ResumeLastTask()
        {
            if (voice != null && voice.HasResume)
            {
                if (!TryResumeSpeech("Go on", CommandSource.Desktop, false))
                    voiceStatus.Text = "Finish the current review before resuming speech.";
            }
            else if (!hasTurn && launchRequest == null && !checkpoint.Pending && !RoutineActive && !InboxActive &&
                     focusCountdown.Kind != CountdownKind.None && focusCountdown.Paused)
                ControlCountdown("Resume");
            else
                voiceStatus.Text = "No paused speech or countdown to resume.";
        }

        private void CancelPendingTask(bool taskOnly=true)
        {
            pageChange = null;
            string action = launchRequest != null ? "app approval" :
                waitingForReminderTitle ? "reminder draft" :
                RoutineActive ? "routine" : InboxActive ? "inbox request" :
                checkpoint.Pending ? "checkpoint prompt" : BriefingPending ? "briefing" :
                attachmentWork != null ? "file request" : downloadWait != null ? "download wait" :
                multiWork != null ? "multi-step request" : planWork != null ? "planner" : hasTurn ? "current request" : null;
            if (action != null)
            {
                bool running = hasTurn || multiWork != null || attachmentWork != null;
                StopTurn();
                if (voice != null) ApplyVoiceSettings();
                string note = running ? "Cancellation requested for the " + action + "." : "Cancelled the " + action + ".";
                voiceStatus.Text = note;
                Append(HermesTheme.AssistantName, note, ink);
            }
            else if (!taskOnly && SceneTransport("cancel")) return;
            else if (CancelWorkshopJob()) return;
            else if (watch.Running) HandleMemoryCheck("cancel ram check", false);
            else if (focusCountdown.Kind != CountdownKind.None) ControlCountdown("Cancel");
            else
            {
                const string note = "Nothing is pending. Completed actions haven’t been undone.";
                voiceStatus.Text = note;
                Append(HermesTheme.AssistantName, note, ink);
            }
        }

        private static string ControlPhrase(string input)
        {
            return IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(input)
                .TrimEnd('.', '!', '?', ',', ' ').ToLowerInvariant());
        }

        private static bool IsInterruptionCommand(string input)
        {
            string phrase = ControlPhrase(input);
            string cue = ReplyInterruption.CanonicalCue(phrase);
            return cue == "stop" || cue == "oi" || cue == "oy" || cue == "hang on" || cue == "hold on" || cue == "wait" ||
                ReplyInterruption.PageRevision(phrase, false) > 0 || ReplyInterruption.CancelPhrase(phrase) ||
                ClearDeckRequest(phrase) || phrase == "cancel" || phrase == "cancel task" || phrase == "cancel current task" ||
                phrase == "pause speech" || phrase == "resume last task";
        }

        private bool TryInterruptionCommand(string text, CommandSource source, bool fromComposer)
        {
            if (!IsInterruptionCommand(text)) return false;
            string phrase = ControlPhrase(text);
            // A typed or dictated Stop during a silent request belongs to
            // the task. Read-replies can be selected while sound is muted.
            // Explicit "stop speaking" always stays on the audio route.
            if (IntentRouter.IsStop(text) && !SpeechToStop) return false;
            int page = ReplyInterruption.PageRevision(phrase, false);
            if (fromComposer) command.Clear();
            if(ClearDeckRequest(phrase)){ClearDeck();return true;}
            if(phrase=="cancel" && launchRequest!=null){FinishLaunchReview(true);return true;}
            if (phrase == "resume last task") { ResumeLastTask(); return true; }
            if (page > 0)
            {
                StopSpeakingOnly();
                Append("You", text, ink);
                if (OrbFileCount != 1 || hasTurn && currentFileQuestion == null || launchRequest != null ||
                    checkpoint.Pending || RoutineActive || InboxActive)
                {
                    string explanation = OrbFileCount != 1 ? "Leave one PDF on the orb so I know which page to read." :
                        "Finish the current request before asking for a page.";
                    Append(HermesTheme.AssistantName, explanation, ink);
                    voiceStatus.Text = explanation;
                    return true;
                }
                var change = new PageChange { Operation = attachmentWork, File = ActiveOrbFile, Page = page,
                    Source = source, Question = currentFileQuestion };
                if (attachmentWork != null)
                {
                    pageChange = change;
                    attachmentWork.Cancel();
                    HidePreview();
                    ShowState("Switching to page " + page);
                }
                else ShowPageRevision(change);
                return true;
            }
            if (phrase.StartsWith("cancel", StringComparison.Ordinal))
            {
                Append("You", text, ink);
                CancelPendingTask(phrase.EndsWith(" task",StringComparison.Ordinal));
            }
            else StopSpeakingOnly();
            return true;
        }

        private bool FinishPageRevision(CancellationTokenSource operation)
        {
            var change = pageChange;
            if (change == null || change.Operation != operation) return false;
            pageChange = null;
            HidePreview();
            ClosePreviewInput();
            CompleteTurnVoice(new TurnResult(Guid.Empty, TurnState.Stopped, ""));
            if (!closing && change.File == ActiveOrbFile && OrbFileCount == 1) ShowPageRevision(change);
            return true;
        }

        internal static string PageText(AttachedFile file, int page)
        {
            if (file == null || file.Text == null || page <= 0 ||
                !file.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return null;
            string[] pages = file.Text.Split('\f');
            return page > pages.Length || string.IsNullOrWhiteSpace(pages[page-1]) ? null : pages[page-1].Trim();
        }

        private async void ShowPageRevision(PageChange change)
        {
            if (voice != null) voice.DiscardResume();
            string page = PageText(change.File, change.Page);
            string label = "Page " + change.Page;
            if (page == null)
            {
                ReportAttachment("I can’t verify page " + change.Page + " in the loaded text. Attach a PDF containing that page.",
                    ShouldReadAttachment(change.Source));
                return;
            }
            if (change.Question == null)
            {
                string excerpt = OrbAttachment.Excerpt(page, 1800);
                ReportFileText(label + ". " + excerpt + (excerpt.Length < page.Length ? " (Excerpt.)" : ""), ShouldReadAttachment(change.Source));
                return;
            }
            var scoped = new AttachedFile(change.File.Name, null, page, label + " only.", null);
            await AskAttachmentAsync(label + " only", change.Question, change.Source, new[] { scoped });
        }
    }
}
