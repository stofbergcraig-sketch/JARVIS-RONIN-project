using System;
using System.Text.RegularExpressions;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // Never ask the planning model to interpret a file, DOM string or URL.
        // Only send controlled text and counts from an already validated view.
        internal sealed class ReviewOutline
        {
            internal readonly string Subject, Prepare, Inspect, Verify;
            internal ReviewOutline(string subject,string prepare,string inspect,string verify)
            {
                Subject=subject;Prepare=prepare;Inspect=inspect;Verify=verify;
            }
            internal string Brief()
            {
                return ScenePlan.Encode(new {
                    goal="Plan a walkthrough. "+Subject+". "+Prepare, nextStep=Inspect,
                    constraints=new[]{Verify,"Review only. Do not change the model or open a link."}
                });
            }
            internal static ReviewOutline From(ScenePlan plan)
            {
                if(plan==null)return null;
                int count=plan.Parts.Count;
                switch(plan.Kind)
                {
                    case "assembly":
                        return new ReviewOutline(count==1?"One solid":count+" parts",
                            "Rotate the assembled model. Identify the main body.",
                            count==1?"Inspect a face and trace its edges from two angles.":
                                "Select a part. Explode the assembly and trace how that part fits.",
                            count==1?"Reset the view and note one dimension to confirm.":
                                "Reassemble and compare the part positions. Check dimensions before relying on fit.");
                    case "comparison":
                        return new ReviewOutline(count+" comparison entries",
                            "Pick one measure that matters to the decision.",
                            "Compare the values in the same units. Flag missing data.",
                            "Check the original sources for dates and comparable conditions.");
                    case "diagram":
                        return new ReviewOutline(count+" concepts",
                            "Identify the starting point and the outcome.",
                            "Trace one path through the diagram. Explain each connection.",
                            "Go back one step. Check what would change if that link failed.");
                    case "earth":
                        return new ReviewOutline("Globe review",
                            "Zoom out to place the subject in its region.",
                            "Inspect the area at a closer scale and check the labels.",
                            "Separate geographic facts from illustrative routes. Check the source.");
                    default:return null;
                }
            }
        }

        private bool TryWalkthrough(string phrase,string text,CommandSource source)
        {
            if(!Regex.IsMatch(phrase,@"\Aplan (?:(?:my|a|the|this) )?(?:walkthrough|walk through|inspection)(?: of this)?\z"))return false;
            Append("You",text,ink);
            if(planWork!=null)
            {
                ReportLocalReply(planStage+". Say “Stop planning” before requesting another plan.",source);
                return true;
            }
            ReviewOutline outline=null;
            Func<bool> current=null;
            var tour=siteView;
            if(tour!=null && !tour.IsDisposed && tour.Guiding && tour.CurrentStep!=null &&
                (lastPresentation==tour || !(ShowingStudio||ShowingResearch)))
            {
                var step=tour.CurrentStep;
                outline=new ReviewOutline("Page guide · "+step.count+" "+(step.role=="link"?"links":"headings"),
                    "Check the page address and who published it.",
                    "Read the section around the highlight. Find the evidence for one claim.",
                    "Check the date and separate the source’s wording from your conclusion.");
                current=()=>tour==siteView && !tour.IsDisposed && tour.Guiding && tour.CurrentStep==step;
            }
            else if(ResearchInFront && researchCardCount>0)
            {
                var owner=topicWindow;
                outline=new ReviewOutline(researchCardCount==1?"One source card":researchCardCount+" source cards",
                    "Choose the claim you want to check.",
                    "Compare the claim with the cited source. Check the date, units and scope.",
                    "Write down one supported finding and one remaining uncertainty.");
                current=()=>ResearchInFront && topicWindow==owner;
            }
            else if(ShowingStudio && studio.Ready)
            {
                var plan=studio.Plan;
                outline=ReviewOutline.From(plan);
                current=()=>ShowingStudio && studio.Ready && studio.Plan==plan && !ResearchInFront;
            }
            if(outline==null)
            {
                ReportLocalReply("Which view shall we review? Open a model, globe, diagram, comparison, source card or page guide first.",source);
                return true;
            }
            const int minutes=15;
            string answer=outline.Subject+"\n2 min   "+outline.Prepare+"\n11 min   "+outline.Inspect+"\n2 min   "+outline.Verify;
            ReportLocalReply(answer,source,"For a fifteen-minute walkthrough, "+Char.ToLowerInvariant(outline.Prepare[0])+outline.Prepare.Substring(1)+" "+outline.Inspect);
            bool allowed=OptionalAdapters.PlanningAllowed(assistant.Preferences.LocalPlanning);
            LocalRouting.Note(new RoutePlan(allowed?ReplyTier.Agent:ReplyTier.Direct,
                allowed?"Local walkthrough using the type and count only.":"Review outline from the current view."));
            if(allowed)BeginSuggestion(outline.Brief(),minutes,LocalSessionPlanner.Plan,current,true);
            return true;
        }
    }
}
