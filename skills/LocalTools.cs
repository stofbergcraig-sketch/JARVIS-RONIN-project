using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Hermes.Core
{
    internal sealed class ScheduledItem
    {
        internal readonly long Id;
        internal readonly DateTime DueUtc;
        internal readonly string Message;
        internal readonly bool Timer;

        internal ScheduledItem(long id, DateTime dueUtc, string message, bool timer)
        {
            Id = id;
            DueUtc = dueUtc;
            Message = message;
            Timer = timer;
        }
    }

    internal interface ILocalToolStore
    {
        string FindGrant(Capability capability, string alias);
        long AddScheduled(Guid requestId, DateTime dueUtc, string message, bool timer);
        IList<ScheduledItem> ListScheduled();
        bool RemoveScheduled(long id);
        ScheduledItem MoveScheduled(long id, DateTime dueUtc);
    }

    internal interface IWindowsTools
    {
        string Launch(Capability capability, string target, CancellationToken cancellation);
        string Search(string root, string query, CancellationToken cancellation);
        string Cpu(CancellationToken cancellation);
        string Gpu(CancellationToken cancellation);
        string ProcessMemory(CancellationToken cancellation);
        OutputState Volume(int? set, CancellationToken cancellation, bool relative = false, bool? mute = null);
    }

    internal sealed class LocalTools
    {
        internal const int MaximumDuration = 7 * 24 * 60 * 60;
        private static readonly IDictionary<string, SkillDefinition> Skills = new[]
        {
            Capability.Clock, Capability.Cpu, Capability.Gpu, Capability.ProcessMemory, Capability.App, Capability.Website,
            Capability.Folder, Capability.VolumeRead, Capability.VolumeWrite, Capability.Timer, Capability.Reminder,
            Capability.Schedule, Capability.CancelScheduled, Capability.Reschedule, Capability.PauseMedia, Capability.ResumeMedia,
            Capability.CloseApp, Capability.ClearScreen, Capability.RestoreScreen
        }.ToDictionary(Id, capability => new SkillDefinition(Id(capability), 1, capability,
            TimeSpan.FromSeconds(capability == Capability.App || capability == Capability.CloseApp ? 10 : capability == Capability.Folder ? 3 :
                capability == Capability.Gpu || capability == Capability.PauseMedia || capability == Capability.ResumeMedia ? 5 : 2),
            proposal => Valid(capability, proposal)));

        private readonly ILocalToolStore store;
        private readonly IWindowsTools windows;
        private readonly Func<DateTime> now;
        private readonly LaunchTargets launches;
        private readonly MediaPause media;
        internal bool CanResumeMedia { get { return media != null && media.CanResume; } }

        internal LocalTools(ILocalToolStore store, IWindowsTools windows, Func<DateTime> now, LaunchTargets launches = null,
            MediaPause media = null)
        {
            this.store = store;
            this.windows = windows;
            this.now = now;
            this.launches = launches;
            this.media = media;
        }

        internal static string Id(Capability capability)
        {
            return "local." + capability.ToString().ToLowerInvariant();
        }

        internal static SkillDefinition Find(string id)
        {
            SkillDefinition skill;
            return id != null && Skills.TryGetValue(id, out skill) ? skill : null;
        }

        internal static bool ValidAlias(string alias)
        {
            return alias != null && Regex.IsMatch(alias, @"\A[a-z0-9](?:[a-z0-9 -]{0,38}[a-z0-9])?\z");
        }

        private static bool Valid(Capability capability, ToolProposal proposal)
        {
            object value, second;
            var args = proposal.Arguments;
            switch (capability)
            {
                case Capability.App: case Capability.Website: case Capability.CloseApp:
                    return args.Count == 1 && args.TryGetValue("alias", out value) && ValidAlias(value as string);
                case Capability.Folder:
                    return args.Count == 2 && args.TryGetValue("alias", out value) && ValidAlias(value as string) &&
                        args.TryGetValue("query", out second) && ValidText(second as string, 100) &&
                        ((string)second).IndexOfAny(new[] { '/', '\\', ':', '*', '?' }) < 0;
                case Capability.VolumeWrite:
                    return args.Count == 1 && ((args.TryGetValue("level", out value) && value is int &&
                        (int)value >= 0 && (int)value <= 100) || (args.TryGetValue("delta", out value) &&
                        value is int && (int)value >= -100 && (int)value <= 100 && (int)value != 0) ||
                        (args.TryGetValue("mute", out value) && value is bool));
                case Capability.Timer: case Capability.Reminder:
                    if (capability == Capability.Reminder && args.Count == 3)
                        return args.TryGetValue("day", out value) && ReminderTime.ValidDay(value as string) &&
                            args.TryGetValue("minute", out value) && value is int && (int)value >= -1 && (int)value < 1440 &&
                            args.TryGetValue("message", out value) && ValidText(value as string, 150);
                    return args.Count == (capability == Capability.Timer ? 1 : 2) &&
                        args.TryGetValue("seconds", out value) && value is long && (long)value >= 1 &&
                        (long)value <= MaximumDuration && (capability == Capability.Timer ||
                            (args.TryGetValue("message", out second) && ValidText(second as string, 150)));
                case Capability.CancelScheduled:
                    return args.Count == 1 && args.TryGetValue("id", out value) && value is long && (long)value > 0;
                case Capability.Schedule:
                    if (args.Count == 0) return true;
                    if (!args.TryGetValue("kind", out value)) return false;
                    if (args.Count == 4 && (!args.TryGetValue("firstGap", out second) || !object.Equals(second, true))) return false;
                    if (args.Count == 3 || args.Count == 4)
                        return object.Equals(value, "reminders") && args.TryGetValue("period", out second) &&
                            ReminderTime.ValidPeriod(second as string) && args.TryGetValue("gapMinutes", out value) &&
                            value is int && (int)value >= 0 && (int)value <= CalendarGaps.MaximumMinutes &&
                            (args.Count == 3 || (int)value == 0);
                    return args.Count == 1 ? object.Equals(value, "timers") || object.Equals(value, "reminders")
                        : args.Count == 2 && object.Equals(value, "reminders") && args.TryGetValue("period", out second)
                            && ReminderTime.ValidPeriod(second as string);
                case Capability.Reschedule:
                    return args.Count == 2 && args.TryGetValue("id", out value) && value is long && (long)value > 0 &&
                        args.TryGetValue("seconds", out second) && second is long &&
                        (long)second >= 1 && (long)second <= MaximumDuration;
                default:
                    return args.Count == 0;
            }
        }

        private static bool ValidText(string text, int maximum)
        {
            return !string.IsNullOrWhiteSpace(text) && text.Length <= maximum && !text.Any(char.IsControl);
        }

        internal TurnResult Execute(CommandRequest request, ToolProposal proposal, Capability capability, CancellationToken cancellation)
        {
            string message;
            switch (capability)
            {
                case Capability.ClearScreen: case Capability.RestoreScreen:
                    var screen = windows as IScreenWindows;
                    return screen == null ? new TurnResult(request.Id, TurnState.Unavailable, "Screen controls are unavailable.") :
                        screen.ChangeScreen(request, capability, cancellation);
                case Capability.CloseApp:
                    return launches == null ? new TurnResult(request.Id, TurnState.Unavailable, "App window controls are unavailable.") :
                        launches.CloseApp(request, (string)proposal.Arguments["alias"], cancellation);
                case Capability.Clock:
                    message = now().ToLocalTime().ToString("f", request.Locale);
                    break;
                case Capability.Cpu: message = windows.Cpu(cancellation); break;
                case Capability.Gpu: message = windows.Gpu(cancellation); break;
                case Capability.ProcessMemory: message = windows.ProcessMemory(cancellation); break;
                case Capability.VolumeRead:
                    return Output(request, null, cancellation, false, null, capability);
                case Capability.PauseMedia: case Capability.ResumeMedia:
                    return media == null
                        ? new TurnResult(request.Id, TurnState.Unavailable, "Windows media controls are unavailable.")
                        : media.Run(request, capability, cancellation);
                case Capability.App: case Capability.Website: case Capability.Folder: case Capability.VolumeWrite:
                    if (store == null)
                        return Denied(request, "Local tool settings are unavailable.");
                    var alias = capability == Capability.VolumeWrite ? "output" : (string)proposal.Arguments["alias"];
                    if (launches != null && (capability == Capability.App || capability == Capability.Website))
                        return launches.Execute(request, capability, alias, cancellation);
                    string target = store.FindGrant(capability, alias);
                    if (target == null)
                        return Denied(request, capability == Capability.VolumeWrite
                            ? "Allow changes to Windows output volume in Settings → Local tools."
                            : "This target is not approved. Manage approvals in Local tools.");
                    cancellation.ThrowIfCancellationRequested();
                    if (capability == Capability.Folder)
                        message = windows.Search(target, (string)proposal.Arguments["query"], cancellation);
                    else if (capability == Capability.VolumeWrite)
                    {
                        object delta, mute;
                        if (proposal.Arguments.TryGetValue("mute", out mute))
                            return Output(request, null, cancellation, false, (bool)mute, capability);
                        bool relative = proposal.Arguments.TryGetValue("delta", out delta);
                        int level = (int)(relative ? delta : proposal.Arguments["level"]);
                        return Output(request, level, cancellation, relative, null, capability);
                    }
                    else
                        message = windows.Launch(capability, target, cancellation);
                    break;
                default:
                    if (store == null)
                        return Denied(request, "The local schedule is unavailable.");
                    return Schedule(request, proposal, capability, cancellation);
            }
            return new TurnResult(request.Id, message == null ? TurnState.Unavailable : TurnState.Complete,
                message ?? "This reading is unavailable.", completedAction: capability);
        }

        private TurnResult Output(CommandRequest request, int? level, CancellationToken cancellation,
            bool relative, bool? mute, Capability capability)
        {
            try
            {
                var state = windows.Volume(level, cancellation, relative, mute);
                return new TurnResult(request.Id, TurnState.Complete, state.Describe(), completedAction: capability);
            }
            catch (Exception error)
            {
                if (!(error is System.Runtime.InteropServices.COMException || error is InvalidOperationException ||
                    error is UnauthorizedAccessException)) throw;
                return new TurnResult(request.Id, TurnState.Unavailable,
                    "Windows couldn't confirm the volume. Check your output device and try again.");
            }
        }

        private TurnResult Schedule(CommandRequest request, ToolProposal proposal, Capability capability, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (capability == Capability.CancelScheduled)
            {
                bool removed = store.RemoveScheduled((long)proposal.Arguments["id"]);
                return new TurnResult(request.Id, removed ? TurnState.Complete : TurnState.Unavailable,
                    removed ? "Scheduled item cancelled." : "There is no pending item with that number.", completedAction: capability);
            }
            if (capability == Capability.Schedule)
            {
                object kind;
                proposal.Arguments.TryGetValue("kind", out kind);
                string name = (string)kind ?? "timers or reminders";
                var pending = store.ListScheduled().Where(item => kind == null || item.Timer == (name == "timers"));
                object requested;
                if (proposal.Arguments.TryGetValue("gapMinutes", out requested))
                    return new TurnResult(request.Id, TurnState.Complete, CalendarGaps.Describe(pending,
                        (string)proposal.Arguments["period"], (int)requested, now(), TimeZoneInfo.Local,
                        proposal.Arguments.ContainsKey("firstGap")), completedAction: capability);
                DateTime today = now().ToLocalTime().Date;
                string qualifier = "";
                if (proposal.Arguments.TryGetValue("period", out requested))
                {
                    string period = (string)requested;
                    string range = ReminderTime.DayRange(period);
                    DateTime start = ReminderTime.PeriodStart(range, today);
                    int days = range == "this week" || range == "next week" ? 7 : 1;
                    string part = period.Substring(range.Length);
                    // Compare local calendar dates even on a 23- or 25-hour day.
                    pending = pending.Where(item => {
                        DateTime local = item.DueUtc.ToLocalTime();
                        int offset = (local.Date - start).Days;
                        return offset >= 0 && offset < days &&
                            (part.Length == 0 || part == (local.Hour < 12 ? " morning" : local.Hour < 18 ? " afternoon" : " evening"));
                    });
                    string label = range;
                    if (days == 1 && part.Length == 0 && (range.EndsWith(" next week",StringComparison.Ordinal) ||
                        range.EndsWith(" this week",StringComparison.Ordinal)))
                        label = start.ToString("dddd d MMMM", request.Locale);
                    if (days == 1 && part.Length > 0)
                    {
                        label = start == today ? "this" : start == today.AddDays(1) ? "tomorrow" :
                            start.ToString("dddd d MMMM", request.Locale);
                    }
                    qualifier = " for " + label + part;
                }
                var items = pending.ToArray();
                // Keep explicit lists numbered so a reminder can be cancelled by ID.
                // For a calendar question, lead with the next date and the actual entry.
                bool agenda = name == "reminders" && !IntentRouter.CommandText(request.Text).StartsWith("list ", StringComparison.OrdinalIgnoreCase);
                string summary = items.Length == 0 ? "No pending " + name + qualifier + "." :
                    (items.Length > 15 ? "Showing the next 15 of " + items.Length + " " + name + "." + Environment.NewLine : "") +
                    string.Join(Environment.NewLine, items.Take(15).Select(i => agenda ? CalendarLine(i, today, request.Locale) : Describe(i, request.Locale)));
                return new TurnResult(request.Id, TurnState.Complete, summary, completedAction: capability);
            }
            bool timer = capability == Capability.Timer;
            DateTime due;
            object day;
            if (proposal.Arguments.TryGetValue("day", out day))
            {
                if (!ReminderTime.TryResolve((string)day, (int)proposal.Arguments["minute"], now(), TimeZoneInfo.Local, out due))
                    return new TurnResult(request.Id, TurnState.Unavailable,
                        "Choose a valid future time. Try “Remind me tomorrow at 3 pm to check Teams.”");
            }
            else due = now().AddSeconds((long)proposal.Arguments["seconds"]);
            if (capability == Capability.Reschedule)
            {
                var updated = store.MoveScheduled((long)proposal.Arguments["id"], due);
                return updated == null
                    ? new TurnResult(request.Id, TurnState.Unavailable, "That scheduled item is no longer pending.")
                    : new TurnResult(request.Id, TurnState.Complete, "Updated " + Describe(updated, request.Locale),
                        scheduled: updated, completedAction: capability);
            }
            string message = timer ? "Timer finished" : (string)proposal.Arguments["message"];
            long id = store.AddScheduled(request.Id, due, message, timer);
            if (id == 0)
                return new TurnResult(request.Id, TurnState.Unavailable, "The schedule is full. Cancel a pending item before adding another.");
            var scheduled = new ScheduledItem(id, due, message, timer);
            return new TurnResult(request.Id, TurnState.Complete, "Scheduled " + Describe(scheduled, request.Locale),
                scheduled: scheduled, completedAction: capability);
        }

        private static string CalendarLine(ScheduledItem item, DateTime today, CultureInfo locale)
        {
            DateTime local = item.DueUtc.ToLocalTime();
            string day = local.Date == today ? "Today" : local.Date == today.AddDays(1) ? "Tomorrow" :
                local.ToString(local.Year == today.Year ? "dddd d MMMM" : "dddd d MMMM yyyy", locale);
            string entry = day + " at " + local.ToString("HH:mm", locale) + ", " + item.Message;
            return ".!?".IndexOf(entry[entry.Length - 1]) >= 0 ? entry : entry + ".";
        }

        private static string Describe(ScheduledItem item, CultureInfo locale)
        {
            return string.Format(locale, "{0} #{1} · {2:g}{3}", item.Timer ? "timer" : "reminder",
                item.Id, item.DueUtc.ToLocalTime(), item.Timer ? "" : " · " + item.Message);
        }

        private static TurnResult Denied(CommandRequest request, string reason)
        {
            return new TurnResult(request.Id, TurnState.Denied, reason);
        }
    }
}
