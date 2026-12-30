using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Calendar entries are points. A gap is a span without a reminder start, never a booking or a promise of availability.
    internal static class CalendarGaps
    {
        internal const int MaximumMinutes = 14 * 60;
        private const string Duration = @"(?:half an hour|half-hour|(?:a )?quarter of an hour|(?<number>[0-9]{1,3}|[a-z]+(?:[ -][a-z]+)?)[ -](?<unit>minutes?|hours?))";
        private const string Length = @"(?<length>" + Duration + @")";
        private static readonly Regex Query = new Regex(
            @"\A(?:when am i free(?: for " + Length + @")?|when (?:do i have|have i got) (?:some |any )?free time|" +
            @"(?:what(?:'s| is)|when(?:'s| is)|find(?: me)?) (?:a |my |the )?(?:(?<next>next) |longest |biggest )?(?:gap|free slot)|" +
            @"(?:find(?: me)?|is there|have i got|do i have|am i free for|when (?:do i have|have i got)) (?:(?:a|an) )?" +
            Length + @"(?: free| spare| gap| slot| available)?)" +
            @"(?: (?:in|on) (?:my |the )?(?:calendar|diary|schedule))?(?: (?:for |on )?(?<period>" + LocalIntents.CalendarRange + @"|tonight))?\z",
            RegexOptions.CultureInvariant);
        private static readonly Regex ChangeLength = new Regex(
            @"\A(?:(?:what|how) about|actually,?|make (?:it|that)|(?:no,? )?i meant) " + Length + @"(?: instead)?\z",
            RegexOptions.CultureInvariant);

        internal static ToolProposal Route(CommandRequest request, string phrase)
        {
            var query = Query.Match(phrase.Replace("tommorow", "tomorrow").Replace("tomorow", "tomorrow")
                .Replace("tommorrow", "tomorrow").Replace("calender", "calendar"));
            if (!query.Success) return null;
            var period = query.Groups["period"].Value;
            if (period == "tonight") period = "today evening";
            period = period == "" ? "today" : ReminderTime.ReadPeriod(period);
            return Proposal(request, period, query.Groups["length"].Success ? Minutes(query) : 0, query.Groups["next"].Success);
        }

        internal static ToolProposal FollowUp(CommandRequest request, string when, string previous, int minutes, bool firstGap)
        {
            if (when != null) return Proposal(request, when, minutes, firstGap);
            string text = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(request.Text).TrimEnd('.', '?', '!').ToLowerInvariant());
            var change = ChangeLength.Match(text);
            return change.Success ? Proposal(request, previous, Minutes(change)) : null;
        }

        private static int Minutes(Match query)
        {
            string length = query.Groups["length"].Value;
            if (length == "half an hour" || length == "half-hour") return 30;
            if (length.EndsWith("quarter of an hour", StringComparison.Ordinal)) return 15;
            int number;
            var words = query.Groups["number"].Value;
            if (words == "a" || words == "an") number = 1;
            else if (!LocalIntents.TrySpokenNumber(words, out number) || number < 1) return -1;
            return query.Groups["unit"].Value.StartsWith("hour", StringComparison.Ordinal) ? 60 * number : number;
        }

        private static ToolProposal Proposal(CommandRequest request, string period, int minutes, bool firstGap = false)
        {
            if (minutes < 0 || minutes > MaximumMinutes || !ReminderTime.ValidPeriod(period)) return null;
            var args = new Dictionary<string,object> {
                { "kind", "reminders" }, { "period", period }, { "gapMinutes", minutes }
            };
            if (firstGap) args.Add("firstGap", true);
            return new ToolProposal(request.Id, LocalTools.Id(Capability.Schedule), args);
        }

        private static string Clock(DateTime time) { return time.ToString("HH:mm", CultureInfo.InvariantCulture); }

        internal static string Describe(IEnumerable<ScheduledItem> items, string period, int minutes, DateTime utcNow, TimeZoneInfo zone, bool firstGap = false)
        {
            var now = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
            var day = ReminderTime.DayRange(period);
            var part = period.Substring(day.Length);
            var first = ReminderTime.PeriodStart(day, now.Date);
            int days = day == "this week" || day == "next week" ? 7 : 1;
            int startHour = part == " afternoon" ? 12 : part == " evening" ? 18 : 8;
            int endHour = part == " morning" ? 12 : part == " afternoon" ? 18 : 22;
            var reminders = items.Where(i => !i.Timer).Select(i => TimeZoneInfo.ConvertTimeFromUtc(i.DueUtc, zone))
                .Distinct().OrderBy(t => t).ToArray();
            DateTime start = default(DateTime), end = default(DateTime);
            DateTime? previous = null;
            for (int d = 0; d < days; d++)
            {
                var date = first.AddDays(d);
                var until = date.AddHours(endHour);
                if (until <= now) continue;
                var candidate = date.AddHours(startHour);
                if (candidate < now) candidate = now.Date.AddMinutes(Math.Ceiling(now.TimeOfDay.TotalMinutes));
                if (zone.IsInvalidTime(candidate) || zone.IsAmbiguousTime(candidate) ||
                    zone.IsInvalidTime(until) || zone.IsAmbiguousTime(until) || zone.GetUtcOffset(candidate) != zone.GetUtcOffset(until))
                    return "The clocks change during that window. Check the local times in Calendar.";
                DateTime? prior = null;
                foreach (var boundary in reminders.Where(t => t.Date == date && t < until).Concat(new[] { until }))
                {
                    var cut = date.AddMinutes(Math.Floor(boundary.TimeOfDay.TotalMinutes));
                    if (cut > candidate && (minutes == 0 ? cut - candidate > end - start : (cut - candidate).TotalMinutes >= minutes))
                    {
                        start = candidate;
                        // Offer a round start after an entry when it fits, retaining tight exact-minute matches.
                        if (minutes > 0 && prior.HasValue)
                        {
                            var rounded = date.AddMinutes(15 * Math.Ceiling(candidate.TimeOfDay.TotalMinutes / 15));
                            if ((cut - rounded).TotalMinutes >= minutes) start = rounded;
                        }
                        end = minutes == 0 ? cut : start.AddMinutes(minutes);
                        previous = prior;
                        if (minutes != 0 || firstGap) break;
                    }
                    prior = boundary;
                    // Suppress the entire reminder minute. Do not infer how long the appointment lasts.
                    if (cut >= candidate) candidate = cut.AddMinutes(1);
                }
                if ((minutes != 0 || firstGap) && end != start) break;
            }
            if (start == end)
                return "I couldn't find " + (minutes == 0 ? "a gap" : minutes == 1 ? "a minute" : minutes + " minutes together") + " between " +
                    Clock(first.AddHours(startHour)) + " and " + Clock(first.AddHours(endHour)) + " for " + period + ".";
            string label = start.Date == now.Date ? "Today" : (start.Date - now.Date).Days == 1 ? "Tomorrow" :
                start.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("en-GB"));
            string result = label + " from " + Clock(start) + " to " + Clock(end) + ", there are no reminders.";
            if (reminders.Contains(end)) result += " One is due at " + Clock(end) + ".";
            if (previous.HasValue)
                result += " The previous entry starts at " + Clock(previous.Value) + ". Check when it finishes.";
            return result;
        }
    }
}
