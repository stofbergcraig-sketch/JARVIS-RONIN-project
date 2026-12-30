using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private const string RoutineHelp = "Create routine movie night: open Netflix; set volume to 25; set a timer for 30 minutes. " +
            "When speaking, say “with steps” after the name and “then” between actions. Say “preview routine movie night” to see the steps, then “run routine movie night” to confirm. " +
            "Say “stop” to cancel the remaining steps.";
        private static readonly Regex NewRoutine = new Regex(
            @"\A(?:create|save) routine\s+(.+?)(?::|\s+with steps\b)\s*(.*)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex NamedRoutine = new Regex(
            @"\A(preview|run|delete) (?:the )?routine\s+(.+)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private RoutinePlan previewedRoutine;
        private RoutineExecution routine;

        private bool RoutineActive { get { return routine != null; } }

        private void AddRoutineMenu(ToolStripDropDown menu)
        {
            var items = new ToolStripMenuItem("Routines") { DropDown = HermesTheme.Menu() };
            items.DropDownItems.Add("Show saved routines", null, delegate { Submit("list routines"); });
            items.DropDownItems.Add("How to build a routine", null, delegate { Submit("routine help"); });
            var run = items.DropDownItems.Add("Run previewed routine", null, delegate
            {
                if (previewedRoutine != null) Submit("run routine " + previewedRoutine.Name);
            });
            items.DropDownOpening += delegate { run.Enabled = previewedRoutine != null && !RoutineActive && !hasTurn; };
            menu.Items.Add(items);
        }

        private async Task<bool> HandleRoutineAsync(string text, CommandSource source, bool fromComposer)
        {
            if (RoutineActive)
            {
                if (fromComposer) command.Clear();
                SayRoutine(launchRequest == null ? "The routine is running. Say “stop” to cancel the remaining steps." :
                    "Review this step on screen, or say “stop” to cancel the remaining steps.", source);
                return true;
            }

            RoutinePlan batch;
            string batchError;
            try
            {
                if (RoutinePlan.TryAppBatch(text, source, alias => {
                    if (settings == null || !storageAvailable) return false;
                    return settings.FindGrant(Capability.App, alias) != null;
                }, out batch, out batchError))
                {
                    if (fromComposer) command.Clear();
                    Append("You", text, ink);
                    if (batchError != null) SayRoutine(batchError, source);
                    else if (launchRequest != null)
                        SayRoutine("Please finish the open app review first.", source);
                    else
                    {
                        if (!SanityCheck.ReviewLaunches(this,batch)) { SayRoutine("No apps opened.",source); return true; }
                        previewedRoutine = null;
                        routine = new RoutineExecution(batch);
                        await AdvanceRoutineAsync(routine, source, null);
                    }
                    return true;
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                CancelRoutine();
                SayRoutine("I couldn't check app permissions. I've stopped here.", source);
                return true;
            }

            string normalized = IntentRouter.CommandText(text).TrimEnd('.', '!', '?');
            Match create = NewRoutine.Match(normalized), named = NamedRoutine.Match(normalized);
            var phrase = normalized.ToLowerInvariant().Replace('’', '\'');
            bool explain = phrase == "show me what you're about to do" || phrase == "show me what you are about to do";
            bool list = phrase == "list routines" || phrase == "show routines";
            bool help = phrase == "routine help" || phrase == "create routine";
            if (!create.Success && !named.Success && !explain && !list && !help) return false;

            if (fromComposer) command.Clear();
            Append("You", text, ink);
            if (help)
            {
                SayRoutine(RoutineHelp, source);
                return true;
            }
            if (!storageAvailable || settings == null)
            {
                SayRoutine("Routine storage is unavailable. Restart " + RoninIdentity.Spoken + " and try again.", source);
                return true;
            }

            try
            {
                if (list)
                {
                    var names = settings.RoutineNames();
                    SayRoutine(names.Count == 0 ? "You have no saved routines. Say “routine help” to make one." :
                        "Saved routines: " + string.Join(", ", names) + ". Say “preview routine” followed by its name.", source);
                }
                else if (create.Success)
                {
                    string error;
                    var steps = Regex.Split(create.Groups[2].Value, @"\s*;\s*|\s*,?\s+then\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    var plan = RoutinePlan.Create(create.Groups[1].Value, steps, out error);
                    if (plan == null) SayRoutine(error, source);
                    else if (settings.RoutineNames().Contains(plan.Name) && !SanityCheck.Confirm(this, "Replace routine",
                        "Replacing “" + plan.Name + "” removes its previous steps.",
                        "Cancel and save the new routine under a different name to keep both versions."))
                        SayRoutine("I kept your existing routine.",source);
                    else if (!settings.SaveRoutine(plan)) SayRoutine("Delete a saved routine before creating another.", source);
                    else PreviewRoutine(plan, source, "Saved routine ");
                }
                else if (explain)
                {
                    if (previewedRoutine == null) SayRoutine("Say “preview routine” followed by a saved routine's name.", source);
                    else PreviewRoutine(previewedRoutine, source, "Routine ");
                }
                else
                {
                    string name = RoutinePlan.NameFrom(named.Groups[2].Value);
                    if (name == null) SayRoutine("Use the name of a saved routine.", source);
                    else if (named.Groups[1].Value.Equals("run", StringComparison.OrdinalIgnoreCase))
                    {
                        if (previewedRoutine == null || previewedRoutine.Name != name)
                            SayRoutine("Preview routine " + name + " first so you can review its steps.", source);
                        else if (launchRequest != null)
                            SayRoutine("Finish or cancel the open app review before starting a routine.", source);
                        else
                        {
                            if (!SanityCheck.ReviewLaunches(this,previewedRoutine)) { SayRoutine("No steps run.",source); return true; }
                            var run = new RoutineExecution(previewedRoutine);
                            previewedRoutine = null;
                            routine = run;
                            await AdvanceRoutineAsync(run, source, null);
                        }
                    }
                    else if (named.Groups[1].Value.Equals("delete", StringComparison.OrdinalIgnoreCase))
                    {
                        if (settings.RoutineNames().Contains(name) && !SanityCheck.Confirm(this,"Delete routine",
                            "Deleting “" + name + "” permanently removes its saved steps. The apps themselves are unaffected.",
                            "Cancel and ask me to preview the routine first.")) { SayRoutine("I kept your routine.",source); return true; }
                        if (previewedRoutine != null && previewedRoutine.Name == name) previewedRoutine = null;
                        SayRoutine(settings.DeleteRoutine(name) ? "Routine deleted." : "No routine is saved under that name.", source);
                    }
                    else
                    {
                        var plan = settings.LoadRoutine(name);
                        if (plan == null) SayRoutine("No routine is saved under that name.", source);
                        else PreviewRoutine(plan, source, "Routine ");
                    }
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                SayRoutine("Routine storage is unavailable. Restart " + RoninIdentity.Spoken + " and try again.", source);
            }
            return true;
        }

        private void PreviewRoutine(RoutinePlan plan, CommandSource source, string introduction)
        {
            previewedRoutine = plan;
            string[] steps = plan.Steps.Select((step, index) => (index + 1) + ". " + step.Command).ToArray();
            SayRoutine(introduction + plan.Name + Environment.NewLine +
                string.Join(Environment.NewLine, steps) + Environment.NewLine +
                "Say “run routine " + plan.Name + "” to confirm, or “stop” to clear the preview.", source);
        }

        private async Task AdvanceRoutineAsync(RoutineExecution run, CommandSource source, CommandRequest approved)
        {
            while (!closing && ReferenceEquals(routine, run) && run.Current != null)
            {
                var step = run.Current;
                int number = run.Completed + 1;
                string progress = "Step " + number + " of " + run.Plan.Steps.Count;
                var request = approved ?? new CommandRequest(Guid.NewGuid(), source, CommandScope.LocalSystem,
                    step.Command, CultureInfo.GetCultureInfo("en-GB"));
                if (approved == null)
                {
                    if (!run.Start(request.Id)) return;
                    Append(HermesTheme.AssistantName, progress + " · " + step.Command, ink);
                }
                else if (!OwnsRoutineReview(request.Id)) return;
                approved = null;
                hasTurn = true;
                ShowState(progress);
                UpdateActions();
                Record(request.Id, LogEvent.Started);
                TurnResult result;
                try { result = await session.RunAsync(request, allowed, delegate { }, routineStep: step); }
                finally { hasTurn = false; }
                if (closing) return;
                if (!ReferenceEquals(routine, run))
                {
                    ShowState("Stopped");
                    if (result.State == TurnState.Stopped)
                        Append(HermesTheme.AssistantName, result.Message, ink);
                    UpdateActions();
                    return;
                }
                if (!run.Accept(result)) return;
                Record(request.Id, EventFor(result.State));
                if (result.State == TurnState.NeedsApproval)
                {
                    ShowState("Approval needed");
                    Append(HermesTheme.AssistantName, result.Message, ink);
                    ShowLaunchReview(request, result.Launch);
                    UpdateActions();
                    return;
                }
                if (result.State != TurnState.Complete)
                {
                    routine = null;
                    ShowState("Stopped");
                    SayRoutine(progress + " stopped the routine. " + result.Message, source);
                    return;
                }

                if (request.Consent != null && request.Consent.Always && result.CompletedAction == Capability.App)
                    RefreshVoiceAliases();
                if (TurnSession.HasEffect(result.CompletedAction)) undoMedia = false;
                Append(HermesTheme.AssistantName, progress + " complete. " + result.Message, ink);
                if (scheduleTimer != null && scheduleTimer.Enabled) RefreshSchedule(this, EventArgs.Empty);
            }
            if (closing || !ReferenceEquals(routine, run)) return;
            routine = null;
            ShowState("Ready");
            if (run.Plan.IsAppBatch)
                SayRoutine("Windows accepted " + (run.Completed == 1 ? "the launch request" : "all " + run.Completed + " launch requests") + ".", source);
            else SayRoutine("Routine " + run.Plan.Name + " complete. Finished " + run.Completed + " steps.", source);
        }

        private bool OwnsRoutineReview(Guid id) { return routine != null && routine.Pending == id; }

        private async void ContinueRoutineReview(CommandRequest request)
        {
            var run = routine;
            if (run != null && OwnsRoutineReview(request.Id))
                await AdvanceRoutineAsync(run, request.Source, request);
        }

        private void CancelRoutine()
        {
            previewedRoutine = null;
            if (routine == null) return;
            routine.Stop();
            routine = null;
            if (!closing) Append(HermesTheme.AssistantName, "Routine stopped. Completed steps still apply.", ink);
        }

        private void SayRoutine(string reply, CommandSource source)
        {
            Append(HermesTheme.AssistantName, reply, ink);
            lastReply = reply;
            if (assistant != null && voice != null && !QuietSpeech &&
                (source == CommandSource.Voice || assistant.Preferences.ReadTypedReplies))
                voice.ReadAnswer(reply);
            UpdateActions();
        }
    }
}
