namespace Hermes.Core
{
    internal sealed class PolicyDecision
    {
        internal readonly SkillDefinition Skill;
        internal readonly string Reason;
        internal bool Allowed { get { return Skill != null; } }

        internal PolicyDecision(SkillDefinition skill, string reason)
        {
            Skill = skill;
            Reason = reason;
        }
    }

    internal static class LocalPolicy
    {
        internal static PolicyDecision Evaluate(
            CommandRequest request, ToolProposal proposal, SkillDefinition skill, bool allowRam)
        {
            if ((request.Source != CommandSource.Desktop && request.Source != CommandSource.Voice) ||
                request.Scope != CommandScope.LocalSystem ||
                proposal.TaskId != request.Id || skill == null ||
                !skill.ValidArguments(proposal))
                return new PolicyDecision(null, "That action is outside the allowed local tools.");

            if (!allowRam && (skill.Permission == Capability.ReadPhysicalMemory || skill.Permission == Capability.ProcessMemory))
                return new PolicyDecision(null, "RAM readings are disabled. Enable them to check memory usage.");
            if (skill.Permission == Capability.ClearScreen || skill.Permission == Capability.RestoreScreen)
            {
                var explicitScreen = IntentRouter.Route(request);
                if (explicitScreen == null || explicitScreen.ToolId != skill.Id)
                    return new PolicyDecision(null, "Say “Clear my screen” or “Restore my screen” as a separate command.");
            }
            if (skill.Permission == Capability.CloseApp)
            {
                var explicitClose = IntentRouter.Route(request);
                if (explicitClose == null || explicitClose.ToolId != skill.Id ||
                    !object.Equals(explicitClose.Arguments["alias"], proposal.Arguments["alias"]))
                    return new PolicyDecision(null, "Name the exact app you want to close.");
            }
            return new PolicyDecision(skill, null);
        }
    }
}
