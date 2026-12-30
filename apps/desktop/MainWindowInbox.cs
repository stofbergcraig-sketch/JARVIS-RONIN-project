using System;
using System.Text.RegularExpressions;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private InboxEntry reviewingThought;
        private bool waitingForInboxNote, waitingForInboxTime, waitingForReminderTitle;
        private string inboxReminderTitle;
        private DateTime inboxProposedUtc, inboxReviewExpires;
        private CommandSource inboxProposedBy;

        private string PreviewInboxReminder(string day, int minute, CommandSource source)
        {
            var now = DateTime.UtcNow;
            inboxReviewExpires = DateTime.MinValue;
            if (!ReminderTime.TryResolve(day, minute, now, TimeZoneInfo.Local, out inboxProposedUtc))
                return "Which future day and time? Say “tomorrow at three pm” or “cancel.”";
            inboxReviewExpires = now.AddSeconds(90);
            inboxProposedBy = source;
            return "Set this reminder for " + inboxProposedUtc.ToLocalTime().ToString("dddd d MMM, HH:mm") +
                "? Say “save reminder,” give another day and time, or cancel.";
        }
        private bool InboxActive { get { return waitingForInboxNote || reviewingThought != null; } }
        private string NextInboxThought()
        {
            waitingForInboxTime = waitingForReminderTitle = false;
            inboxReminderTitle = null;
            inboxReviewExpires = DateTime.MinValue;
            reviewingThought = settings.FirstThought();
            return reviewingThought == null ? "Your thought inbox is empty." :
                "You captured: " + reviewingThought.Text + ". Say “dismiss,” “make it a reminder,” or “finish reviewing.”";
        }
        private bool HandleInbox(string text, CommandSource source, bool fromComposer)
        {
            string input = IntentRouter.CommandText(text);
            string phrase = input.ToLowerInvariant().TrimEnd('.', '!', '?');
            var capture = Regex.Match(input, @"^catch that\b[\s,:.!?—-]*(.*)$", RegexOptions.IgnoreCase);
            bool review = phrase == "empty my inbox" || phrase == "review my thoughts";
            if (!capture.Success && !review && reviewingThought == null && !waitingForInboxNote) return false;
            checkpoint.Cancel();
            workQuestion = null;
            string reply;
            try
            {
                if (settings == null) reply = "Your local thought inbox is unavailable.";
                else if ((waitingForInboxNote || reviewingThought != null) &&
                    (phrase == "cancel" || phrase == "finish reviewing" || phrase == "never mind" ||
                        (waitingForInboxTime && (phrase == "no" || phrase == "cancel reminder"))))
                {
                    reviewingThought = null;
                    waitingForInboxNote = waitingForInboxTime = waitingForReminderTitle = false;
                    inboxReminderTitle = null;
                    reply = "Inbox closed.";
                }
                else if (waitingForReminderTitle)
                {
                    if (text.Trim().Length > 150) reply = "Use up to 150 characters for the reminder, or say cancel.";
                    else
                    {
                        inboxReminderTitle = text.Trim();
                        waitingForReminderTitle = false;
                        waitingForInboxTime = true;
                        reply = PreviewInboxReminder("tomorrow", 9 * 60, source);
                    }
                }
                else if (waitingForInboxNote || capture.Success)
                {
                    string note = waitingForInboxNote ? text : capture.Groups[1].Value;
                    waitingForInboxNote = string.IsNullOrWhiteSpace(note);
                    reviewingThought = null;
                    waitingForInboxTime = false;
                    if (waitingForInboxNote) reply = "What should I catch?";
                    else if (settings.CaptureThought(note)) { ClearActionUndo(); reply = "Caught it. Say “empty my inbox” to review."; }
                    else reply = note.Length > 180 ? "Keep the thought under 181 characters." : "Your inbox is full. Review a thought to make room.";
                }
                else if (review) reply = NextInboxThought();
                else if (phrase == "dismiss" || phrase == "dismiss it")
                {
                    bool removed = settings.DismissThought(reviewingThought.Id);
                    if (removed) ClearActionUndo();
                    reply = (removed ? "Dismissed. " : "") + NextInboxThought();
                }
                else if (phrase == "make it a reminder" || phrase == "make a reminder" || phrase == "remind me")
                {
                    waitingForReminderTitle = reviewingThought.Text.Length > 150;
                    waitingForInboxTime = !waitingForReminderTitle;
                    inboxReminderTitle = null;
                    inboxReviewExpires = DateTime.MinValue;
                    reply = waitingForReminderTitle ? "What should the reminder say? Use up to 150 characters, or say cancel to keep the original thought." :
                        PreviewInboxReminder("tomorrow", 9 * 60, source);
                }
                else if (waitingForInboxTime)
                {
                    if (phrase == "save reminder" || phrase == "save the reminder" || phrase == "confirm reminder" ||
                        phrase == "save it" || phrase == "yes, save it" || phrase == "yes save it")
                    {
                        if (DateTime.UtcNow >= inboxReviewExpires || source != inboxProposedBy)
                            reply = "Please give the day and time again to review it. The thought is still in your inbox.";
                        else
                        {
                            inboxReviewExpires = DateTime.MinValue;
                            if (settings.ScheduleThought(reviewingThought, inboxProposedUtc, inboxReminderTitle))
                            {
                                ClearActionUndo();
                                reply = "Reminder set for " + inboxProposedUtc.ToLocalTime().ToString("ddd d MMM, HH:mm") + ". " + NextInboxThought();
                            }
                            else reply = "I couldn't schedule that thought. Review the inbox and try another time.";
                        }
                    }
                    else
                    {
                        string day, ignored;
                        int minute;
                        inboxReviewExpires = DateTime.MinValue;
                        reply = ReminderTime.TryParse("set a reminder for " + input.TrimEnd('.', '?', '!') + " to check note", out day, out minute, out ignored)
                            ? PreviewInboxReminder(day, minute, source)
                            : "Which day and time? Say “tomorrow at three pm” or “finish reviewing.”";
                    }
                }
                else reply = "Say “dismiss,” “make it a reminder,” or “finish reviewing.”";
            }
            catch (Exception error) { if (!Program.IsStorageError(error)) throw; reply = "The thought inbox is unavailable."; }
            if (fromComposer) command.Clear();
            Append("You", text, ink);
            ApplyVoiceSettings();
            if (reviewingThought != null && (reviewingThought.Text.StartsWith("File to revisit: ", StringComparison.Ordinal) ||
                reviewingThought.Text.StartsWith("Screenshot in Saved attachments: ", StringComparison.Ordinal)) &&
                reply.Contains(reviewingThought.Text))
            {
                ReportFileText(reply, ShouldReadAttachment(source));
                return true;
            }
            Append(HermesTheme.AssistantName, reply, ink);
            lastReply = reply;
            if (voice != null && !mute.Checked && (source == CommandSource.Voice || assistant.Preferences.ReadTypedReplies))
            {
                voice.ReadAnswer(reply);
                if (source == CommandSource.Voice && assistant.Preferences.HandsFree && !MicrophoneBlocked && (reviewingThought != null || waitingForInboxNote))
                    voice.ListenAfterReply();
            }
            UpdateActions();
            return true;
        }
    }
}
