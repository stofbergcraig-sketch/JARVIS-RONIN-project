using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed class RoutinePlan
    {
        internal const int MaximumRoutines = 20;
        private static readonly Regex NamePattern = new Regex(
            @"\A[a-z0-9][a-z0-9 -]{0,29}\z", RegexOptions.CultureInvariant);

        internal readonly string Name;
        internal readonly ReadOnlyCollection<RoutineStep> Steps;
        internal bool IsAppBatch { get { return Name == null; } }

        private static readonly Regex OpenVerb = new Regex(
            @"\A(?:open|launch|start|bring up|pull up|fire up|load) ", RegexOptions.CultureInvariant);
        private static readonly Regex AppSeparator = new Regex(
            @" *, *(?:and )?(?:then )?| *& *| (?:and then|and|then) ", RegexOptions.CultureInvariant);

        // A recogniser may omit commas between consecutive PC control names.
        // Use the longest exact built-in names only, with no fuzzy/custom expansion.
        private static IEnumerable<string> SeparateApps(string name, CommandSource source, Func<string, bool> approved)
        {
            var full = RoutineStep.Create("open " + name, source);
            if (full != null && full.AppAlias != null &&
                (LocalIntents.SpokenDestinations.Contains(full.AppAlias) || approved(full.AppAlias)))
                return new[] { name };
            if (name.Length > CommandRequest.MaxTextLength || !name.Contains(" ")) return new[] { name };
            string[] words = name.Split(' ');
            var split = new List<string>();
            int at = 0;
            while (at < words.Length)
            {
                // The longest built-in names are three words, e.g. Amazon Prime Video.
                int length = Math.Min(3, words.Length - at);
                for (; length > 0; --length)
                {
                    string candidate = string.Join(" ", words, at, length);
                    var step = RoutineStep.Create("open " + candidate, source);
                    if (step == null || !LocalIntents.SpokenDestinations.Contains(step.AppAlias)) continue;
                    split.Add(candidate);
                    break;
                }
                if (length == 0) return new[] { name };
                at += length;
                if (split.Count > 4) return split;
            }
            return split;
        }

        // Validate the entire list before submitting any steps. Each step still
        // goes through the normal policy, target discovery and approval checks.
        internal static bool TryAppBatch(string text, CommandSource source, Func<string, bool> approved,
            out RoutinePlan plan, out string error)
        {
            plan = null;
            error = null;
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            string phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text)
                .TrimEnd('.', '?', '!').ToLowerInvariant());
            var verb = OpenVerb.Match(phrase);
            if (!verb.Success) return false;
            string list = phrase.Substring(verb.Length);
            bool separated = AppSeparator.IsMatch(list);
            if (!separated && (source != CommandSource.Voice || !list.Contains(" "))) return false;
            // Leave compound timer durations and previously approved full names alone.
            if (phrase.StartsWith("start ", StringComparison.Ordinal) && Regex.IsMatch(list, @"\btimer\b")) return false;
            if (list.Length <= 40 && LocalTools.ValidAlias(list) && approved(list)) return false;
            if (list.StartsWith("both ", StringComparison.Ordinal)) list = list.Substring(5);
            bool unsafeText = text.Length > CommandRequest.MaxTextLength || text.Any(char.IsControl);
            if (unsafeText && !separated) return false;
            var names = unsafeText ? new string[0] : AppSeparator.Split(list)
                .SelectMany(name => SeparateApps(OpenVerb.Replace(name, "", 1), source, approved)).Take(5).ToArray();
            if (!separated && names.Length < 2) return false;
            if (unsafeText || names.Length > 4)
            {
                error = "Please name up to four apps in a single line. Nothing was opened.";
                return true;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var steps = new List<RoutineStep>();
            foreach (var name in names)
            {
                string command = "open " + name;
                var step = RoutineStep.Create(command, source);
                string alias = step == null ? null : step.AppAlias;
                if (alias == null || (!LocalIntents.SpokenDestinations.Contains(alias) && !approved(alias)))
                {
                    error = "I couldn't verify app " + (steps.Count + 1) +
                        ". Use a PC control or an approved app name. Nothing was opened.";
                    return true;
                }
                if (seen.Add(alias)) steps.Add(step);
            }
            plan = new RoutinePlan(null, steps);
            return true;
        }

        private RoutinePlan(string name, IList<RoutineStep> steps)
        {
            Name = name;
            Steps = new ReadOnlyCollection<RoutineStep>(steps);
        }

        internal static string NameFrom(string value)
        {
            var name = Regex.Replace((value ?? "").Trim(), @" +", " ").ToLowerInvariant();
            return NamePattern.IsMatch(name) ? name : null;
        }

        internal static RoutinePlan Create(string name, IEnumerable<string> commands, out string error)
        {
            error = null;
            name = NameFrom(name);
            if (name == null)
            {
                error = "Give the routine a name using up to 30 letters, numbers, spaces or hyphens.";
                return null;
            }
            var items = commands.Take(6).Select(command => command.Trim()).ToArray();
            if (items.Length < 2 || items.Length > 5)
            {
                error = "Use two to five steps, separated by semicolons or the word then.";
                return null;
            }

            var steps = new List<RoutineStep>();
            foreach (var item in items)
            {
                var step = RoutineStep.Create(item);
                if (step == null)
                {
                    error = "Step " + (steps.Count + 1) + " must open an app or supported site, set Windows volume, or set a timer or reminder.";
                    return null;
                }
                steps.Add(step);
            }
            return new RoutinePlan(name, steps);
        }
    }

    internal sealed class RoutineStep
    {
        private readonly ToolProposal proposal;
        internal readonly string Command;

        private RoutineStep(string command, ToolProposal proposal)
        {
            Command = command;
            this.proposal = proposal;
        }

        internal string AppAlias
        {
            get { return proposal.ToolId == LocalTools.Id(Capability.App) ? (string)proposal.Arguments["alias"] : null; }
        }

        internal static RoutineStep Create(string command, CommandSource source = CommandSource.Desktop)
        {
            if (command.Length < 1 || command.Length > CommandRequest.MaxTextLength || command.Any(char.IsControl))
                return null;
            var request = new CommandRequest(Guid.Empty, source, CommandScope.LocalSystem, command,
                CultureInfo.InvariantCulture);
            var proposal = IntentRouter.Route(request);
            var skill = proposal == null ? null : LocalTools.Find(proposal.ToolId);
            if (skill == null || !skill.ValidArguments(proposal)) return null;
            switch (skill.Permission)
            {
                case Capability.App:
                case Capability.Website:
                case Capability.VolumeWrite:
                case Capability.Timer:
                case Capability.Reminder:
                    return new RoutineStep(command, proposal);
                default:
                    return null;
            }
        }

        internal ToolProposal Bind(CommandRequest request)
        {
            if (!string.Equals(Command, request.Text, StringComparison.Ordinal)) return null;
            return new ToolProposal(request.Id, proposal.ToolId, proposal.Arguments);
        }
    }

    internal sealed class RoutineExecution
    {
        internal readonly RoutinePlan Plan;
        internal int Completed { get; private set; }
        internal Guid? Pending { get; private set; }
        internal bool Stopped { get; private set; }

        internal RoutineExecution(RoutinePlan plan) { Plan = plan; }

        internal RoutineStep Current
        {
            get { return Stopped || Completed == Plan.Steps.Count ? null : Plan.Steps[Completed]; }
        }

        internal bool Start(Guid id)
        {
            if (Pending.HasValue || Current == null) return false;
            Pending = id;
            return true;
        }

        internal bool Accept(TurnResult result)
        {
            if (Stopped || !Pending.HasValue || Pending.Value != result.TaskId) return false;
            if (result.State == TurnState.NeedsApproval) return true;
            Pending = null;
            if (result.State == TurnState.Complete) Completed++;
            else Stop();
            return true;
        }

        internal void Stop()
        {
            Stopped = true;
            Pending = null;
        }
    }
}
