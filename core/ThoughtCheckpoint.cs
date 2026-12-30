using System;
using System.Text.RegularExpressions;
using Hermes.Storage;

namespace Hermes.Core
{
    internal sealed class ThoughtCheckpoint
    {
        private string note, app, offered;
        internal bool AwaitingNote { get; private set; }
        internal bool Pending { get { return AwaitingNote || note != null; } }
        internal bool AwaitingReply { get { return Pending || offered != null; } }
        internal void Cancel() { AwaitingNote = false; note = app = offered = null; }

        internal string Handle(string text, SettingsStore store, Func<string> activeApp, out bool changed, out string reopen)
        {
            changed = false;
            reopen = null;
            string input = IntentRouter.CommandText(text);
            string phrase = input.TrimEnd('.', '!', '?').ToLowerInvariant();
            if (AwaitingReply && (phrase == "cancel" || phrase == "cancel thought" || phrase == "discard draft" || phrase == "never mind"))
            {
                Cancel();
                return "Cancelled.";
            }
            if (AwaitingNote)
                return Draft(text);
            if (note != null)
            {
                if (phrase != "save this note" && phrase != "save it" && phrase != "save thought" && phrase != "save that thought")
                    return "Say save this note to keep this note, or cancel.";
                if (store == null) return "Local storage is unavailable. Say cancel to discard the draft.";
                store.SaveCheckpoint(note, app);
                Cancel();
                changed = true;
                return "Thought saved. Ask where was I to recall it.";
            }
            if (phrase == "reopen that app" || phrase == "reopen the app")
            {
                reopen = offered;
                Cancel();
                return reopen == null ? "Ask where was I first." : "Review the application before opening it.";
            }
            offered = null;
            if (phrase == "where was i" || phrase == "recall my thought")
            {
                if (store == null) return "Local storage is unavailable.";
                var item = store.ReadCheckpoint();
                if (item == null) return "You have no saved thought.";
                offered = item[1];
                return "Your note: " + item[0] + (offered == null ? "" : " You were using " + offered + ". Say reopen that app to review it.");
            }
            if (phrase == "discard saved thought" || phrase == "forget my thought" || phrase == "discard that thought")
            {
                if (store == null) return "Local storage is unavailable.";
                changed = store.ClearCheckpoint();
                return changed ? "Saved thought discarded." : "You have no saved thought.";
            }
            var capture = Regex.Match(input, @"\Ahold that thought\b(?:[\s,:.!?\u2014-]*(.*))\z", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);
            if (!capture.Success) return null;
            if (store == null) return "Local storage is unavailable.";
            app = activeApp();
            AwaitingNote = true;
            return string.IsNullOrWhiteSpace(capture.Groups[1].Value) ? "What would you like to pick up later? Say your note, or cancel." : Draft(capture.Groups[1].Value);
        }

        private string Draft(string text)
        {
            text = text.Trim();
            if (text.Length == 0 || text.Length > CommandRequest.MaxTextLength)
                return "Use a note of up to 240 characters, or cancel.";
            note = text;
            AwaitingNote = false;
            return "Save this as your current thought" + (app == null ? "" : " with " + app) + "? Say save this note or cancel.";
        }
    }
}
