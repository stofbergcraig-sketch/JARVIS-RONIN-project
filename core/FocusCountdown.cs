using System;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal enum CountdownKind { None, Break, Focus }

    // These sessions are deliberately transient. Calendar timers still live in the schedule store.
    internal sealed class FocusCountdown
    {
        private const RegexOptions Options = RegexOptions.CultureInvariant;
        private const string Target = @"(?:(?:my|the) )?(?<kind>focus|break)(?: (?:mode|session|timer))?";
        private static readonly Regex BreakStart = new Regex(
            @"\A(?:(?:take|start) (?:a |an )?(?:(?<duration>.{1,66}) )?break|(?:take |start )?(?:a )?break for (?<duration>.{1,66}))\z", Options);
        private static readonly Regex FocusStart = new Regex(
            @"\A(?:lock[- ]in|(?:start |set )?(?:(?:my|a) )?focus(?: (?:mode|session|timer))?)(?: for (?<duration>.{1,66}))?\z", Options);
        private static readonly Regex Control = new Regex(
            @"\A(?<verb>pause|resume|continue|cancel|stop|end) " + Target + @"\z", Options);
        private static readonly Regex Query = new Regex(
            @"\A(?:(?:how (?:long|much time)(?: is|'s)? (?:left|remaining)(?: in| on| of)? )" + Target +
            "|" + Target + @" status)\z", Options);
        private static readonly Regex ShortMinutes = new Regex(@"\A([0-9]{1,3})\s*(?:m|mins?)\z", Options);
        private readonly Func<long> elapsed;
        private long remainingAtStart;
        private long startedAt;

        internal FocusCountdown(Func<long> elapsed = null)
        {
            if (elapsed == null)
            {
                var clock = Stopwatch.StartNew();
                elapsed = () => clock.ElapsedMilliseconds;
            }
            this.elapsed = elapsed;
        }

        internal CountdownKind Kind { get; private set; }
        internal bool Paused { get; private set; }
        internal long RemainingMilliseconds
        {
            get { return Paused ? remainingAtStart : Math.Max(0, remainingAtStart - (elapsed() - startedAt)); }
        }

        internal string Caption
        {
            get { return Kind == CountdownKind.None ? null : Name(Kind) + " " + TimeLeft() + (Paused ? " · Paused" : ""); }
        }

        private static string Name(CountdownKind kind)
        {
            return kind == CountdownKind.Break ? "Break" : "Focus";
        }

        private string TimeLeft()
        {
            var left = TimeSpan.FromSeconds((RemainingMilliseconds + 999) / 1000);
            return left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) :
                left.ToString(@"m\:ss", CultureInfo.InvariantCulture);
        }

        internal CountdownKind TakeExpired()
        {
            if (Kind == CountdownKind.None || Paused || RemainingMilliseconds > 0) return CountdownKind.None;
            var ended = Kind;
            Clear();
            return ended;
        }

        private void Clear()
        {
            Kind = CountdownKind.None;
            Paused = false;
            remainingAtStart = 0;
        }

        internal bool Handle(string phrase, out string reply)
        {
            var control = Control.Match(phrase);
            var query = control.Success ? Match.Empty : Query.Match(phrase);
            if (control.Success || query.Success)
            {
                var command = control.Success ? control : query;
                var kind = command.Groups["kind"].Value == "break" ? CountdownKind.Break : CountdownKind.Focus;
                string name = Name(kind);
                if (Kind != kind) { reply = "No " + name.ToLowerInvariant() + " timer is active."; return true; }
                switch (control.Groups["verb"].Value)
                {
                    case "pause":
                        if (!Paused)
                        {
                            remainingAtStart = RemainingMilliseconds;
                            Paused = true;
                        }
                        break;
                    case "resume": case "continue":
                        if (Paused)
                        {
                            startedAt = elapsed();
                            Paused = false;
                        }
                        break;
                    case "cancel": case "stop": case "end":
                        Clear();
                        reply = name + " timer cancelled.";
                        return true;
                }
                reply = name + " timer " + (Paused ? "paused with " : "has ") + TimeLeft() + " remaining.";
                return true;
            }

            var breakMatch = BreakStart.Match(phrase);
            bool isBreak = breakMatch.Success;
            var start = isBreak ? breakMatch : FocusStart.Match(phrase);
            if (!start.Success) { reply = null; return false; }
            var requested = isBreak ? CountdownKind.Break : CountdownKind.Focus;
            if (phrase == "focus") { reply = null; return false; }

            string duration = start.Groups["duration"].Value;
            if (isBreak)
            {
                if (duration == "minute" || duration == "hour") duration = "one " + duration;
                else if (duration == "hour and a half") duration = "an " + duration;
                else if (duration == "quarter of an hour") duration = "a " + duration;
            }
            var shorthand = ShortMinutes.Match(duration);
            if (shorthand.Success) duration = shorthand.Groups[1].Value + " minutes";
            int minutes = isBreak ? 5 : 45;
            if (duration.Length > 0 && !LocalIntents.TryModeMinutes(duration, out minutes))
            {
                reply = "Choose whole minutes from 1 to 720. Your timers are unchanged.";
                return true;
            }
            if (Kind != CountdownKind.None)
            {
                string active = Name(Kind);
                reply = active + " timer " + (Paused ? "is paused with " : "already has ") + TimeLeft() + " remaining.";
                if (Kind != requested) reply += " Cancel it before starting a different session.";
                return true;
            }
            Kind = requested;
            startedAt = elapsed();
            remainingAtStart = minutes * 60000L;
            reply = Name(Kind) + " timer started for " + minutes.ToString(CultureInfo.InvariantCulture) +
                (minutes == 1 ? " minute." : " minutes.");
            if (Kind == CountdownKind.Focus) reply += " I’ll hold routine notifications until focus ends.";
            return true;
        }
    }
}
