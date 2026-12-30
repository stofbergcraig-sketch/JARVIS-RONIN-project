using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private CancellationTokenSource planWork;
        private string planStage, deferredPlan;
        private Func<bool> validPlan;
        private bool viewPlanning;
        private void FlushSessionPlan()
        {
            if (hasTurn || deferredPlan == null || IsDisposed || closing) return;
            var body = deferredPlan;
            var valid = validPlan;
            deferredPlan=null;
            validPlan=null;
            if (OptionalAdapters.PlanningAllowed(assistant.Preferences.LocalPlanning) && valid!=null && valid())
                AppendCore(HermesTheme.AssistantName, body, ink, false);
        }

        private void CancelSessionPlan()
        {
            deferredPlan=null;
            validPlan=null;
            viewPlanning=false;
            var pending = planWork;
            planWork = null;
            planStage = null;
            if (pending != null) pending.Cancel();
        }

        private bool TryPlanSession(string phrase, string text, CommandSource source)
        {
            if (Regex.IsMatch(phrase, @"\A(?:cancel|stop) (?:my |the )?(?:session plan|planner|planning)\z"))
            {
                Append("You", text, ink);
                bool active = planWork != null;
                CancelSessionPlan();
                ReportLocalReply(active ? "Planning stopped. No tasks were started." : "No session plan running.", source);
                return true;
            }
            if (phrase == "planner status" || phrase == "session plan status")
            {
                Append("You", text, ink);
                ReportLocalReply(planStage ?? "No session plan running.", source);
                return true;
            }
            if (!phrase.StartsWith("plan ", StringComparison.Ordinal)) return false;
            if(TryWalkthrough(phrase,text,source))return true;
            var input = Calculator.NormalizeNumberWords(phrase);
            var m = Regex.Match(input, @"\Aplan (?:out )?(?:(?:my|the|our|a) )?(?:next )?(?:(?:(?:work |project )?session for )?([0-9]{1,4}) (?:minutes?|mins?)(?: of work)?|(?:work |project )?session)\z");
            if (!m.Success) return false;
            int minutes = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 45;
            Append("You", text, ink);
            if (minutes < 10 || minutes > 180)
            {
                ReportLocalReply("How long shall we allow? Choose between 10 and 180 minutes.", source);
                return true;
            }
            if (planWork != null)
            {
                ReportLocalReply(planStage + ". Say “Stop planning” before requesting another plan.", source);
                return true;
            }

            var saved = ProjectContext.Load(assistant.DataDirectory);
            var brief = ProjectContext.ForChat(assistant.DataDirectory, "project");
            bool useAgent = brief != null && OptionalAdapters.PlanningAllowed(assistant.Preferences.LocalPlanning);
            int edge = Math.Max(2, minutes / 6);
            var focus = saved.Next.Length > 0 ? saved.Next : saved.Goal;
            string outline = String.Format("{0} minutes · {1}\n{2} min   Prepare a working copy and note the starting point.\n{3} min   {4}\n{2} min   Check the result against the starting point and save a next step.",
                minutes, saved.Goal.Length == 0 ? "Work session" : saved.Goal, edge, minutes - 2 * edge,
                focus.Length == 0 ? "Work on one measurable outcome." : focus);
            if (saved.Constraints.Length > 0) outline += "\nKeep in mind · " + String.Join(" · ", saved.Constraints.Take(3));
            if (brief == null) outline += "\nSay “Set my project goal to…” to personalise the next plan.";
            ReportLocalReply(outline, source, String.Format("Allow {0} minutes to prepare, {1} for the work and {0} to check it. No timer started.", edge, minutes - 2 * edge));
            LocalRouting.Note(new RoutePlan(useAgent ? ReplyTier.Agent : ReplyTier.Direct,
                useAgent ? "Local plan with optional refinement." : "Timed local outline."));
            if (useAgent) SuggestSession(brief, minutes, LocalSessionPlanner.Plan);
            return true;
        }

        // The outline belongs to the user turn. The optional refinement is an
        // independent, display-only job. It never takes over a later voice turn.
        private void SuggestSession(string brief, int minutes,
            Func<string,int,Action<string>,CancellationToken,bool,Task<string>> plan)
        {
            BeginSuggestion(brief,minutes,plan,()=>ProjectContext.ForChat(assistant.DataDirectory,"project")==brief,false);
        }

        private async void BeginSuggestion(string brief,int minutes,
            Func<string,int,Action<string>,CancellationToken,bool,Task<string>> plan, Func<bool> valid, bool walkthrough)
        {
            using (var owner = new CancellationTokenSource())
            {
                viewPlanning=walkthrough;
                planWork = owner;
                planStage = "Preparing local plan";
                ShowState(planStage);
                UpdateActions();
                var progress = new Progress<string>(s => {
                    if (planWork != owner || closing || IsDisposed) return;
                    planStage = s;
                    if (!hasTurn && !VoiceIsActive) ShowState(s);
                });
                string result = null;
                try
                {
                    result = await plan(brief, minutes, ((IProgress<string>)progress).Report, owner.Token, assistant.Preferences.LocalPlanning);
                }
                catch (OperationCanceledException) { }
                catch (InvalidOperationException) { }
                catch (ProviderException) { }
                finally
                {
                    if (owner == planWork && !IsDisposed && !closing)
                    {
                        planWork = null;
                        planStage = null;
                        viewPlanning=false;
                        bool current = OptionalAdapters.PlanningAllowed(assistant.Preferences.LocalPlanning) && valid();
                        if (current)
                        {
                            string body = String.IsNullOrWhiteSpace(result)
                                ? "Local suggestions unavailable. The timed outline is ready."
                                : (walkthrough?"Walkthrough suggestion · ":"Project suggestion · ") + minutes + " minutes\n" + result.Trim();
                            if (hasTurn) { deferredPlan = body; validPlan=valid; }
                            else AppendCore(HermesTheme.AssistantName, body, ink, false);
                        }
                        if (!hasTurn && !VoiceIsActive) ShowState(current ? "Session plan ready" : "Context changed · plan discarded");
                        UpdateActions();
                    }
                }
            }
        }
    }
}
