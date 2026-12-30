using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Core
{
    internal sealed class TurnSession
    {
        private readonly object gate = new object();
        private readonly SkillRegistry registry;
        private readonly Func<CommandRequest, ToolProposal> route;
        private readonly TimeSpan? testDeadline;
        private readonly ConversationEngine conversation;
        private CancellationTokenSource active;
        private Task<TurnResult> pendingRead;
        private Capability? pendingCapability;
        private ScheduledItem recentSchedule;
        private ScheduledItem undoCreation;
        internal ScheduledItem UndoCreation
        {
            get { lock (gate) return undoCreation != null && undoCreation.DueUtc > DateTime.UtcNow ? undoCreation : null; }
        }

        internal void ForgetUndo() { lock (gate) undoCreation = null; }
        internal void ClearSnapshot() { registry.ClearSnapshot(); }
        internal bool CanResumeMedia { get { return registry.CanResumeMedia; } }

        internal static bool IsUndoRequest(string text)
        {
            string phrase = IntentRouter.CommandText(text).TrimEnd('.', '!', '?').ToLowerInvariant();
            return phrase == "undo" || phrase == "undo that" || phrase == "undo last action";
        }
        private DateTime recentScheduleExpiresUtc;
        private DateTime recentRamExpiresUtc, calendarUntil;
        private bool readingCalendar;
        private string calendarPeriod;
        private int? calendarGapMinutes;
        private bool calendarFirstGap;

        internal TurnSession(SkillRegistry registry, Func<CommandRequest, ToolProposal> route, TimeSpan? testDeadline = null)
            : this(registry, route, testDeadline, null) { }

        internal TurnSession(SkillRegistry registry, Func<CommandRequest, ToolProposal> route, TimeSpan? testDeadline,
            ConversationEngine conversation)
        {
            this.registry = registry;
            this.route = route;
            this.testDeadline = testDeadline;
            this.conversation = conversation;
        }

        internal TurnSession MemoryReader()
        {
            return new TurnSession(registry, IntentRouter.Route);
        }

        internal void Stop()
        {
            lock (gate)
                if (active != null)
                    active.Cancel();
        }

        internal async Task<TurnResult> RunAsync(CommandRequest request, bool allowRam, Action<TurnState> observe,
            Action<string> stream = null, RoutineStep routineStep = null)
        {
            CancellationTokenSource lifetime;
            lock (gate)
            {
                if (active != null || (pendingRead != null && !pendingRead.IsCompleted))
                    return new TurnResult(request.Id, TurnState.Busy, "A Windows operation is still finishing. Try again in a moment.");
                readingCalendar = false;
                pendingRead = null;
                pendingCapability = null;
                lifetime = new CancellationTokenSource();
                active = lifetime;
            }

            try
            {
                TurnResult result = await RouteAndReadAsync(request, allowRam, observe, stream, lifetime.Token, routineStep);
                lock (gate)
                {
                    if (lifetime.IsCancellationRequested)
                        result = new TurnResult(request.Id, TurnState.Stopped, HasEffect(pendingCapability)
                            ? "Stopped waiting. Check whether the Windows or scheduled action finished before retrying."
                            : "Stopped.");
                    // A wake-only turn does not replace the read scope or extend its lifetime.
                    if (result.State != TurnState.Complete || !IntentRouter.IsStandaloneAddress(request.Text))
                    {
                        calendarUntil = readingCalendar && result.State == TurnState.Complete && result.CompletedAction == Capability.Schedule
                            ? DateTime.UtcNow.AddMinutes(2) : DateTime.MinValue;
                        if (calendarUntil == DateTime.MinValue) { calendarPeriod = null; calendarGapMinutes = null; calendarFirstGap = false; }
                        recentSchedule = result.Scheduled;
                        recentScheduleExpiresUtc = DateTime.UtcNow.AddMinutes(2);
                        recentRamExpiresUtc = result.State == TurnState.Complete && result.Reading != null
                            ? DateTime.UtcNow.AddMinutes(2) : DateTime.MinValue;
                    }
                    if (HasEffect(result.CompletedAction))
                        undoCreation = result.CompletedAction == Capability.Timer || result.CompletedAction == Capability.Reminder
                            ? result.Scheduled : null;
                    if (conversation != null)
                        conversation.Accept(request, result);
                    active = null;
                }
                return result;
            }
            finally
            {
                lock (gate)
                {
                    if (active == lifetime)
                        active = null;
                }
                lifetime.Cancel();
                lifetime.Dispose();
            }
        }

        private async Task<TurnResult> RouteAndReadAsync(
            CommandRequest request, bool allowRam, Action<TurnState> observe, Action<string> stream, CancellationToken cancellation,
            RoutineStep routineStep)
        {
            observe(TurnState.Routing);
            if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > CommandRequest.MaxTextLength)
                return new TurnResult(request.Id, TurnState.Unsupported, "Enter a local command of 240 characters or less.");

            if (routineStep == null && conversation != null && conversation.WaitingForPuzzle && request.Scope == CommandScope.LocalSystem &&
                (request.Source == CommandSource.Desktop || request.Source == CommandSource.Voice))
                return await RunConversationAsync(request, observe, stream, cancellation);
            var proposal = routineStep == null ? route(request) : routineStep.Bind(request);
            if (routineStep != null && proposal == null)
                return new TurnResult(request.Id, TurnState.Denied, "This request did not match the previewed routine step.");
            if (IsUndoRequest(request.Text))
            {
                var item = UndoCreation;
                if (item == null)
                    return new TurnResult(request.Id, TurnState.Unsupported, "There is no new timer or reminder to undo.");
                proposal = new ToolProposal(request.Id, LocalTools.Id(Capability.CancelScheduled),
                    new Dictionary<string, object> { { "id", item.Id } });
            }
            if (proposal == null && DateTime.UtcNow < calendarUntil && request.Scope == CommandScope.LocalSystem &&
                (request.Source == CommandSource.Desktop || request.Source == CommandSource.Voice))
            {
                string when = ReminderTime.FollowUpPeriod(request.Text, calendarPeriod);
                if (calendarGapMinutes.HasValue)
                    proposal = CalendarGaps.FollowUp(request, when, calendarPeriod, calendarGapMinutes.Value, calendarFirstGap);
                else if (when != null)
                    proposal = LocalIntents.Route(request, "check my calendar " + when);
            }
            if (proposal == null && DateTime.UtcNow < recentRamExpiresUtc &&
                Regex.IsMatch(IntentRouter.CommandText(request.Text), @"\A(?:what(?:'s|’s| is) using (?:the )?most of it|what(?:'s|’s| is) using all that)[?.!]?\z",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                proposal = new ToolProposal(request.Id, LocalTools.Id(Capability.ProcessMemory), new Dictionary<string, object>());
            if (proposal == null && TryCorrection(request, out proposal) && proposal == null)
                return new TurnResult(request.Id, TurnState.Unsupported,
                    "Which timer or reminder did you mean? Say the full request or use “List reminders.”");
            if (proposal == null && LocalIntents.IsScheduleRequest(IntentRouter.CommandText(request.Text)))
                return new TurnResult(request.Id, TurnState.Unsupported,
                    "Give me a time and a task. Try “Remind me tomorrow at 3 pm to check Teams,” “Set a timer for 5 minutes,” or “Cancel reminder 2.”");
            if (proposal == null && IntentRouter.CommandText(request.Text).StartsWith("close ", StringComparison.OrdinalIgnoreCase))
                return new TurnResult(request.Id, TurnState.Unsupported,
                    "Name one app to close. For an approved shortcut, say “Close app” followed by its exact name.");
            if (proposal == null && conversation != null &&
                (request.Source == CommandSource.Desktop || request.Source == CommandSource.Voice) &&
                request.Scope == CommandScope.LocalSystem)
                return await RunConversationAsync(request, observe, stream, cancellation);
            if (proposal == null)
                return new TurnResult(request.Id, TurnState.Unsupported,
                    "I can check Windows RAM usage. Ask “How much RAM am I using?” Open Local tools to manage approvals.");

            var decision = LocalPolicy.Evaluate(request, proposal, registry.Find(proposal.ToolId), allowRam);
            if (!decision.Allowed)
                return new TurnResult(request.Id, TurnState.Denied, decision.Reason);

            observe(TurnState.Executing);
            Task<TurnResult> read;
            lock (gate)
            {
                if (cancellation.IsCancellationRequested)
                    return new TurnResult(request.Id, TurnState.Stopped, "Stopped.");
                pendingCapability = decision.Skill.Permission;
                object kind;
                readingCalendar = pendingCapability == Capability.Schedule &&
                    proposal.Arguments.TryGetValue("kind", out kind) && object.Equals(kind, "reminders");
                object period;
                calendarPeriod = readingCalendar && proposal.Arguments.TryGetValue("period", out period)
                    ? period as string : null;
                object minutes;
                calendarGapMinutes = readingCalendar && proposal.Arguments.TryGetValue("gapMinutes", out minutes)
                    ? (int?)minutes : null;
                calendarFirstGap = calendarGapMinutes.HasValue && proposal.Arguments.ContainsKey("firstGap");
                read = Task.Run(() => {
                    InteractionTiming.Mark(Stage.ToolStart, request.Id);
                    try { return TryExecute(request, proposal, decision, cancellation); }
                    finally
                    {
                        InteractionTiming.Mark(Stage.ToolEnd, request.Id);
                        LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Local tool · "+decision.Skill.Permission.ToString()));
                    }
                });
                pendingRead = read;
            }

            var deadline = Task.Delay(testDeadline ?? decision.Skill.Deadline, cancellation);
            if (await Task.WhenAny(read, deadline) != read)
                return new TurnResult(request.Id, TurnState.TimedOut, "The Windows operation timed out. Check its state before retrying.");
            return await read;
        }

        private async Task<TurnResult> RunConversationAsync(CommandRequest request, Action<TurnState> observe,
            Action<string> stream, CancellationToken cancellation)
        {
            observe(TurnState.Thinking);
            Task<TurnResult> work;
            lock (gate)
            {
                if (cancellation.IsCancellationRequested)
                    return new TurnResult(request.Id, TurnState.Stopped, "Stopped.");
                work = Task.Run(async () =>
                {
                    try
                    {
                        int first = 0;
                        return await conversation.ReplyAsync(request, chunk =>
                        {
                            if (!cancellation.IsCancellationRequested && !string.IsNullOrWhiteSpace(chunk) &&
                                Interlocked.Exchange(ref first, 1) == 0) InteractionTiming.Mark(Stage.ModelChunk, request.Id);
                            if (stream != null && !cancellation.IsCancellationRequested)
                                stream(chunk);
                        }, cancellation).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return new TurnResult(request.Id, TurnState.Stopped, "Stopped.");
                    }
                    catch (Exception error)
                    {
                        if (!(error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                            error is ArgumentException || error is InvalidOperationException ||
                            error is System.Security.Cryptography.CryptographicException))
                            throw;
                        return new TurnResult(request.Id, TurnState.Unavailable,
                            "Conversation is temporarily unavailable. Local commands still work.");
                    }
                });
                pendingRead = work;
            }
            var timeout = Task.Delay(testDeadline ?? TimeSpan.FromSeconds(150), cancellation);
            if (await Task.WhenAny(work, timeout) != work)
                return new TurnResult(request.Id, TurnState.TimedOut, "The conversation timed out. Local commands still work.");
            return await work;
        }

        private bool TryCorrection(CommandRequest request, out ToolProposal proposal)
        {
            proposal = null;
            var match = Regex.Match(IntentRouter.CommandText(request.Text), @"^actually[, ]+([0-9]{1,5}|[a-z -]{1,24}?)(?: +(seconds?|minutes?|hours?))?[.!?]?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success)
                return false;
            int value;
            string spoken = match.Groups[1].Value.ToLowerInvariant();
            if (!LocalIntents.TrySpokenNumber(spoken, out value))
                return false;
            if (value < 1 || recentSchedule == null || DateTime.UtcNow > recentScheduleExpiresUtc)
                return true;
            string unit = match.Groups[2].Value.ToLowerInvariant();
            long seconds = value * (unit.StartsWith("second", StringComparison.Ordinal) ? 1L :
                unit.StartsWith("hour", StringComparison.Ordinal) ? 3600L : 60L);
            proposal = new ToolProposal(request.Id, LocalTools.Id(Capability.Reschedule), new Dictionary<string, object>
            {
                { "id", recentSchedule.Id }, { "seconds", seconds }
            });
            return true;
        }

        internal static bool HasEffect(Capability? capability)
        {
            return capability == Capability.App || capability == Capability.Website || capability == Capability.VolumeWrite ||
                capability == Capability.Timer || capability == Capability.Reminder || capability == Capability.CancelScheduled ||
                capability == Capability.Reschedule || capability == Capability.PauseMedia || capability == Capability.ResumeMedia ||
                capability == Capability.CloseApp || capability == Capability.ClearScreen || capability == Capability.RestoreScreen;
        }

        private TurnResult TryExecute(CommandRequest request, ToolProposal proposal, PolicyDecision decision, CancellationToken cancellation)
        {
            try
            {
                return registry.Execute(request, proposal, decision, cancellation);
            }
            catch (OperationCanceledException)
            {
                return new TurnResult(request.Id, TurnState.Stopped, "Stopped.");
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                    error is Win32Exception || error is ExternalException || error is InvalidOperationException ||
                    error is ArgumentException || error is NotSupportedException || error is System.Security.SecurityException))
                    throw;
                return new TurnResult(request.Id, TurnState.Unavailable, decision.Skill == SkillRegistry.Memory
                    ? "I couldn’t read memory usage." : "Windows or local storage could not complete this request.");
            }
        }
    }
}
