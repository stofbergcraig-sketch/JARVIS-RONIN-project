using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class ConversationEngine
    {
        // Two short facts at most. Never copy a provider answer, document, chat
        // transcript, reminder title or an unsuccessful request into plaintext.
        private readonly Queue<string> projectFacts = new Queue<string>();

        private readonly Queue<string> milestones = new Queue<string>();
        internal bool HasSessionProgress { get { lock(gate) return milestones.Count+projectFacts.Count>0; } }

        internal void ProjectUpdate(string fact, bool automatic=false)
        {
            lock (gate)
            {
                var queue = automatic ? projectFacts : milestones;
                if (queue.Contains(fact)) return;
                if (queue.Count == 2) queue.Dequeue();
                queue.Enqueue(fact);
            }
        }

        private void ProjectActivity(CommandRequest request, TurnResult result)
        {
            if (result.State!=TurnState.Complete || result.VisualContext || request.Source==CommandSource.Other) return;
            switch (result.CompletedAction)
            {
                case Capability.Timer: ProjectUpdate("Started a timer.",true); return;
                case Capability.Reminder: ProjectUpdate("Set a reminder in the " + RoninIdentity.Display + " calendar.",true); return;
                case Capability.Schedule: ProjectUpdate("Checked the " + RoninIdentity.Display + " calendar.",true); return;
                case Capability.Reschedule: ProjectUpdate("Updated a scheduled item.",true); return;
                case Capability.ReadPhysicalMemory: ProjectUpdate("Checked memory usage.",true); return;
            }
            if (result.Number.HasValue || result.Quantity!=null)
                ProjectUpdate("Worked through a calculation.",true);
            else if (result.ProviderContext && Regex.IsMatch(request.Text,@"\b(?:project|constraints?|next steps?|plan)\b",RegexOptions.IgnoreCase))
                ProjectUpdate("Discussed the project plan.",true);
        }

        internal string Bookmark(ProjectContext project)
        {
            string[] progress;
            lock (gate) progress=milestones.Concat(projectFacts.Reverse()).Distinct().Take(2).ToArray();
            string first=progress.Length>0 ? progress[0] :
                project.Goal.Length>0 ? "Goal · "+project.Goal : "No confirmed milestones this session.";
            string second=progress.Length>1 ? progress[1] :
                progress.Length>0 && project.Goal.Length>0 ? "Goal · "+project.Goal :
                project.Constraints.Length>0 ? "Keep in mind · "+project.Constraints[0] :
                project.Folders.Length>0 ? "Check the working folders in project context." :
                "No further updates recorded.";
            string next=project.Next.Length>0 ? project.Next :
                project.Goal.Length>0 ? "Pick the first unchecked step towards “"+project.Goal+"”." :
                "Say “Edit project context” to set a goal and the next task.";
            return "• "+first+"\r\n• "+second+"\r\n• Next · "+next;
        }
    }
}
