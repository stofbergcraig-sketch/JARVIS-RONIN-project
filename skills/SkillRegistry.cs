using System;
using System.Threading;

namespace Hermes.Core
{
    internal enum Capability
    {
        ReadPhysicalMemory = 0, Clock = 1, Cpu = 2, Gpu = 3, ProcessMemory = 4, App = 5, Website = 6,
        Folder = 7, VolumeRead = 8, VolumeWrite = 9, Timer = 10, Reminder = 11, Schedule = 12, CancelScheduled = 13,
        Reschedule = 14, PauseMedia = 15, ResumeMedia = 16, CloseApp = 17, ClearScreen = 18, RestoreScreen = 19
    }

    internal sealed class MemoryReading
    {
        internal readonly ulong TotalBytes;
        internal readonly ulong AvailableBytes;

        internal MemoryReading(ulong totalBytes, ulong availableBytes)
        {
            if (totalBytes == 0 || availableBytes > totalBytes)
                throw new ArgumentOutOfRangeException("availableBytes", "Invalid physical memory reading.");
            TotalBytes = totalBytes;
            AvailableBytes = availableBytes;
        }

        internal ulong UsedBytes { get { return TotalBytes - AvailableBytes; } }
    }

    internal interface IPhysicalMemory
    {
        MemoryReading Read();
    }

    internal sealed class SkillDefinition
    {
        internal readonly string Id;
        internal readonly int Version;
        internal readonly Capability Permission;
        internal readonly TimeSpan Deadline;
        internal readonly Func<ToolProposal, bool> Validate;

        internal SkillDefinition(string id, int version, Capability permission, TimeSpan deadline, Func<ToolProposal, bool> validate = null)
        {
            Id = id;
            Version = version;
            Permission = permission;
            Deadline = deadline;
            Validate = validate;
        }

        internal bool ValidArguments(ToolProposal proposal)
        {
            return proposal.Arguments != null && (Validate == null ? proposal.Arguments.Count == 0 : Validate(proposal));
        }
    }

    internal sealed class SkillRegistry
    {
        internal static readonly SkillDefinition Memory = new SkillDefinition(
            "system.memory.read", 1, Capability.ReadPhysicalMemory, TimeSpan.FromMilliseconds(1500));

        private readonly IPhysicalMemory adapter;
        internal static readonly SkillDefinition Snapshot = new SkillDefinition("system.snapshot.take", 1, Capability.ProcessMemory, TimeSpan.FromSeconds(4));
        internal static readonly SkillDefinition Changes = new SkillDefinition("system.snapshot.compare", 1, Capability.ProcessMemory, TimeSpan.FromSeconds(4));
        private Hermes.Platform.PcSnapshot snapshot;
        internal void ClearSnapshot() { System.Threading.Interlocked.Exchange(ref snapshot, null); }
        private readonly LocalTools local;
        internal bool CanResumeMedia { get { return local != null && local.CanResumeMedia; } }

        internal SkillRegistry(IPhysicalMemory adapter) : this(adapter, null) { }

        internal SkillRegistry(IPhysicalMemory adapter, LocalTools local)
        {
            this.adapter = adapter;
            this.local = local;
        }

        internal SkillDefinition Find(string id)
        {
            if (id == Snapshot.Id) return Snapshot;
            if (id == Changes.Id) return Changes;
            if (string.Equals(Memory.Id, id, StringComparison.Ordinal))
                return Memory;
            return local == null ? null : LocalTools.Find(id);
        }

        internal TurnResult Execute(CommandRequest request, ToolProposal proposal, PolicyDecision decision, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!decision.Allowed || decision.Skill != Find(proposal.ToolId) || !decision.Skill.ValidArguments(proposal))
                throw new InvalidOperationException("An authorised tool is required.");
            if (decision.Skill == Snapshot || decision.Skill == Changes)
            {
                var earlier = System.Threading.Volatile.Read(ref snapshot);
                if (decision.Skill == Changes && earlier == null)
                    return new TurnResult(request.Id, TurnState.Complete, "Say “take a PC snapshot” first.");
                var live = Hermes.Platform.PcSnapshot.Read(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (decision.Skill == Changes)
                    return new TurnResult(request.Id, TurnState.Complete, live.Compare(earlier, request.Locale));
                System.Threading.Interlocked.Exchange(ref snapshot, live);
                return new TurnResult(request.Id, TurnState.Complete, "PC snapshot taken. Later, ask “what changed on my PC?”");
            }
            if (decision.Skill != Memory)
                return local.Execute(request, proposal, decision.Skill.Permission, cancellation);

            var reading = Read(decision, cancellation);
            if (reading == null)
                return new TurnResult(request.Id, TurnState.Unavailable, "I couldn’t read memory usage.");
            const double giB = 1073741824.0;
            return new TurnResult(request.Id, TurnState.Complete, string.Format(request.Locale,
                "Windows is using {0:0.0} of {1:0.0} GiB of physical memory.",
                reading.UsedBytes / giB, reading.TotalBytes / giB), reading);
        }

        internal MemoryReading Read(PolicyDecision decision, CancellationToken cancellation)
        {
            if (!decision.Allowed || decision.Skill != Memory)
                throw new InvalidOperationException("A registered, authorised RAM read is required.");
            cancellation.ThrowIfCancellationRequested();
            return adapter.Read();
        }
    }
}
