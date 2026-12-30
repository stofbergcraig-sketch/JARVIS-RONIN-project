using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private void OpenDayPlanner(object sender, EventArgs args)
        {
            ShowPlannerWindow(() => new DayPlanner(settings, DateTime.Today));
        }

        private void OpenNotebook(object sender, EventArgs args)
        {
            ShowPlannerWindow(() => new NotebookWindow(settings, NotebookSection.Personal));
        }

        private void OpenWorkUpdates(object sender, EventArgs args)
        {
            try { ShowPlannerWindow(() => new WorkUpdatesWindow(settings)); }
            finally
            {
                workSourcesChecked = DateTime.MinValue;
                PollResponsibilities();
            }
        }

        private void ShowPlannerWindow(Func<Form> makeWindow)
        {
            if (settings == null || hasTurn || launchRequest != null) return;
            CancelVoice();
            if (voice != null) voice.SuspendWake(true);
            try
            {
                using (var window = makeWindow())
                {
                    window.ShowDialog(this);
                    var notebook = window as NotebookWindow;
                    if (notebook != null && notebook.PersonalChanged && assistant != null)
                    {
                        assistant.Engine.ClearContext(keepAttachments: true);
                        assistant.LastAnswer = null;
                        assistant.LastQuestion = null;
                        lastReply = null;
                    }
                }
            }
            finally
            {
                if (voice != null && !closing)
                {
                    ApplyVoiceSettings();
                    if (!hasTurn) voice.SuspendWake(false);
                }
            }
        }

        internal static string NotebookReply(SettingsStore store, string phrase, string previous)
        {
            var query = Regex.Match(phrase, @"\A(?:show|find|read|what is) (?:my )?saved fact (?:about |for )?(.{1,48})\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            bool source = Regex.IsMatch(phrase, @"\A(?:how do you know(?: that)?|where did you (?:get|learn) that)\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!query.Success && !source) return null;
            if (store == null) return "Your personal wiki is unavailable.";
            var facts = store.ReadNotebook(NotebookSection.Personal);
            if (query.Success)
            {
                string topic = query.Groups[1].Value.Trim();
                var fact = facts.FirstOrDefault(row => row.Topic.Equals(topic,StringComparison.OrdinalIgnoreCase));
                return fact == null ? "I can't find that title in your personal wiki." : "Your saved fact: “" + fact.Line + "”";
            }
            // Only attribute a verbatim quotation, never infer provenance from a shared subject.
            if (String.IsNullOrEmpty(previous)) return null;
            var matches = facts.Where(row => previous.Contains("“" + row.Line + "”")).ToArray();
            if (matches.Length != 0) return String.Join(Environment.NewLine, matches.Select(row => row.Topic + " · " + row.Origin));
            if (store.ReadLedger().Split('\n').Any(line => line.Length > 0 && previous.Contains("“" + line + "”")))
                return "You saved that wording in your local Memory ledger. Open the ledger to check or change it.";
            return null;
        }

        private bool TryPlannerAndNotebook(string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            string phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).Trim().TrimEnd('.', '?', '!'));
            if (Regex.IsMatch(phrase, @"\A(?:(?:show|open|view) (?:my |the )?)?(?:daily planner|day planner|workout planner|plan my workout)\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                OpenDayPlanner(null, EventArgs.Empty);
                return true;
            }
            var notes = Regex.Match(phrase, @"\A(?:show|open|view) (?:my |the )?(?:(?<personal>personal wiki|notebook)|(?<project>project notes)|(?<working>working notes))(?: for (?<folder>.{1,48}))?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (notes.Success)
            {
                var section = notes.Groups["project"].Success ? NotebookSection.Project :
                    notes.Groups["working"].Success ? NotebookSection.Working : NotebookSection.Personal;
                ShowPlannerWindow(() => new NotebookWindow(settings, section, notes.Groups["folder"].Value.Trim()));
                return true;
            }
            string reply;
            try { reply = NotebookReply(settings, phrase, lastReply); }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                reply = "Your personal wiki is unavailable.";
            }
            if (reply == null) return false;
            Append("You",text,ink);
            workQuestion = null;
            ReportAttachment(reply, false);
            return true;
        }
    }
}
