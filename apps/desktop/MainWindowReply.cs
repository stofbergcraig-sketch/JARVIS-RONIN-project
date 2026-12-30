using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // The UI owns a single in-progress line. Only the final answer is persisted.
        private readonly Timer revealTimer = new Timer { Interval = 30 };
        private readonly Stopwatch revealClock = new Stopwatch();
        private string revealText = "";
        private Guid revealTurn;
        private int revealed, spokenThrough;
        private long nextPair;
        private int pairInterval;
        private bool revealFinal, paceSpeech;
        private TranscriptStyle revealStyle;

        internal static int PairEnd(string text, int start, int limit, bool complete)
        {
            int end = start;
            for (int word = 0; word < 2; word++)
            {
                while (end < limit && char.IsWhiteSpace(text[end])) end++;
                while (end < limit && !char.IsWhiteSpace(text[end])) end++;
                if (end == limit) return complete ? end : start;
            }
            return end;
        }

        private void StartReveal(Guid id)
        {
            FinishReveal();
            revealTurn = id;
            paceSpeech = speakTurn && !QuietSpeech && !readFinalAfterMute && assistant.Preferences.VoiceVolume > 0;
            pairInterval = 105;
            revealClock.Restart();
            revealTimer.Start();
        }

        private void PaceClip(Guid id, string phrase, int milliseconds)
        {
            if (!paceSpeech || id != revealTurn || string.IsNullOrWhiteSpace(phrase)) return;
            int at = revealText.IndexOf(phrase, spokenThrough, StringComparison.Ordinal);
            if (at < 0) { paceSpeech = false; return; }
            int end = at + phrase.Length;
            int pairs = 0;
            for (int i = revealed; i < end; i = PairEnd(revealText, i, end, true)) pairs++;
            spokenThrough = end;
            pairInterval = Math.Max(70, Math.Min(760, milliseconds / Math.Max(1, pairs)));
            // If the opening pair was previewed, hold it for its spoken share.
            if (at == 0 && revealed > 0)
            {
                pairInterval = Math.Max(70, Math.Min(760, milliseconds / (pairs + 1)));
                nextPair = revealClock.ElapsedMilliseconds + pairInterval;
            }
            else
            {
                nextPair = revealClock.ElapsedMilliseconds;
                RevealPair();
            }
        }

        private void RevealPair()
        {
            if (closing || revealTurn == Guid.Empty || revealed >= revealText.Length) return;
            long now = revealClock.ElapsedMilliseconds;
            if (now < nextPair) return;
            // A slow first sentence can still be in generation or conversion. Show
            // just its opening pair while waiting, then resume on the audio clock.
            bool active = voice != null && voice.IsTurnActive;
            long wait = now - nextPair;
            // A cold voice can still be converting after 24 seconds. Let the
            // controller signal failure or completion before releasing the caption.
            bool waitingForSentence = !revealFinal && !active && !speechCapReached;
            if (paceSpeech && (QuietSpeech || (!active && revealFinal) || (!active && !waitingForSentence && wait > 24000)))
                paceSpeech = false;
            bool preview = paceSpeech && revealed == 0 && spokenThrough == 0 && wait > 1200;
            int limit = paceSpeech && !preview ? spokenThrough : revealText.Length;
            if (limit <= revealed) return;
            int end = PairEnd(revealText, revealed, limit, (paceSpeech && !preview) || revealFinal);
            if (end == revealed) return;
            string part = revealText.Substring(revealed, end - revealed);
            if (revealStyle == null)
            {
                RenderMessage(HermesTheme.AssistantName, part, ink, true, !revealFinal);
                revealStyle = transcriptStyles.Last();
            }
            else ExtendReveal(part);
            revealed = end;
            if (!preview)
            {
                // Stay on the clip timeline. Scheduling from the actual paint time
                // adds every late timer tick to all following pairs. After a stall
                // keep at least half a beat between pairs so they remain readable.
                int beat = paceSpeech ? pairInterval : 105;
                nextPair = Math.Max(nextPair + beat, now + beat / 2);
            }
            if (revealFinal && revealed == revealText.Length) FinishReveal();
        }

        private void ExtendReveal(string part)
        {
            if (part.Length == 0) return;
            int length = conversation.TextLength;
            bool follow = conversation.SelectionLength==0 && conversation.IsFollowingLatest;
            Point scroll = follow ? Point.Empty : conversation.ScrollPosition;
            int start = conversation.SelectionStart, selection = conversation.SelectionLength;
            // RichEdit exposes line breaks as one character, regardless of CRLF input.
            conversation.Select(length - 2, 0);
            conversation.SelectionFont = transcriptBody;
            conversation.SelectionColor = ink;
            conversation.SelectedText = part;
            revealStyle.Length += conversation.TextLength - length;
            conversation.ShowSegment(revealStyle,length-2,follow);
            conversation.ClearUndo();
            RestoreTranscriptPosition(follow, scroll, start, selection);
        }

        private void FinishReveal()
        {
            if (revealTurn == Guid.Empty) return;
            revealTimer.Stop();
            revealClock.Reset();
            if (revealFinal)
            {
                if (revealStyle == null) DisplayMessage(HermesTheme.AssistantName, revealText, ink);
                else ExtendReveal(revealText.Substring(revealed));
            }
            else if (revealStyle != null)
            {
                conversation.FinishAnimation();
                bool follow=conversation.SelectionLength==0 && conversation.IsFollowingLatest;
                Point scroll=conversation.ScrollPosition;
                int start=conversation.SelectionStart, selection=conversation.SelectionLength;
                // Remove an uncommitted draft on Stop, failure or a different final answer.
                int length = revealStyle.Length;
                var keep = transcriptStyles.Take(transcriptStyles.Count - 1).ToArray();
                transcriptStyles.Clear();
                foreach (var item in keep) transcriptStyles.Enqueue(item);
                conversation.ReadOnly = false;
                try
                {
                    conversation.Select(conversation.TextLength - length, length);
                    conversation.SelectedText = "";
                }
                finally { conversation.ReadOnly = true; }
                conversation.ClearUndo();
                start=Math.Min(start,conversation.TextLength);
                RestoreTranscriptPosition(follow,scroll,start,Math.Min(selection,conversation.TextLength-start));
                conversation.Invalidate();
            }
            revealStyle = null;
            revealed = spokenThrough = 0;
            nextPair = 0;
            revealText = "";
            revealFinal = paceSpeech = false;
            revealTurn = Guid.Empty;
        }

        private void PresentReply(Guid id, string text, bool complete)
        {
            PresentReplyCore(id, text, complete, true);
        }

        private void PresentReplyCore(Guid id, string text, bool complete, bool retain)
        {
            bool animate = complete && !string.IsNullOrWhiteSpace(text) && text.Length <= 6000 &&
                assistant != null && !assistant.Preferences.ReduceMotion &&
                (revealTurn == id || (speakTurn && !QuietSpeech && PairEnd(text, 0, text.Length, true) < text.Length));
            if (!animate || (revealed > 0 && !text.StartsWith(revealText.Substring(0, revealed), StringComparison.Ordinal)))
            {
                AppendCore(HermesTheme.AssistantName, text, ink, retain);
                return;
            }
            if (revealTurn != id) StartReveal(id);
            revealText = text;
            spokenThrough = Math.Min(spokenThrough, text.Length);
            revealFinal = true;
            AcceptPreview();
            if (retain) CaptionAnswer(text);
            if (retain) SaveMessage(HermesTheme.AssistantName, text);
            if (revealed == text.Length) FinishReveal();
        }
    }
}
