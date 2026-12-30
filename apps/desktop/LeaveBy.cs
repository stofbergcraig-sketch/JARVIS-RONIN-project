using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Desktop
{
    // The calendar stores instants. Subtract travel before converting to local
    // time so crossing midnight or a clock change keeps the full journey.
    internal static class LeaveBy
    {
        private const string Amount = @"(?:[0-9]{1,4}|[a-z]+(?:[ -][a-z]+)?)";
        private const string Duration = @"(?:half an hour|(?:a )?quarter of an hour|" +
            Amount + @"[ -]hours?(?: (?:and )?" + Amount + @"[ -]min(?:ute)?s?)?|" + Amount + @"[ -]min(?:ute)?s?)";
        private static readonly Regex Question = new Regex(
            @"\A(?:when|what time) (?:should i|must i|do i (?:need|have) to) (?:leave|set off|head out)\b");
        private static readonly Regex Journey = new Regex(
            @"\A(?:if (?:it (?:takes|will take)|i need|the (?:drive|journey|trip) takes) (?:me )?|with (?:a |an )?|allowing |it takes (?:me )?)" +
            @"(?<travel>" + Duration + @")(?: to get there| to travel|(?: of)? travel(?: time)?| drive| trip| journey| walk)?" +
            @"(?: (?:and |plus |with )(?:(?:i (?:want|need) to (?:be|arrive)|i'd like to (?:be|arrive)|arrive|be|a) )?" +
            @"(?<extra>" + Duration + @") (?:early|to spare|buffer|spare))?\z");
        private static readonly Regex Number = new Regex(@"(" + Amount + @")[ -](hour|min)");
        private const string Help = "How long is the journey? Try “When should I leave for college if it takes 25 minutes?”";

        private static int Minutes(string text)
        {
            if (text == "half an hour") return 30;
            if (text.EndsWith("quarter of an hour", StringComparison.Ordinal)) return 15;
            int result = 0;
            foreach (Match part in Number.Matches(text.Replace(" and ", " ")))
            {
                string words = part.Groups[1].Value;
                int count = 1;
                if (words != "a" && words != "an" && !LocalIntents.TrySpokenNumber(words, out count)) return -1;
                if (count < 1 || (result > 0 && count >= 60)) return -1;
                result += count * (part.Groups[2].Value == "hour" ? 60 : 1);
            }
            return result;
        }

        internal static string Answer(string phrase, DateTime nowUtc, Func<IEnumerable<ScheduledItem>> items)
        {
            if (string.IsNullOrWhiteSpace(phrase) || phrase.Length > 260) return null;
            var start = Question.Match(phrase);
            if (!start.Success) return null;
            string rest = Regex.Replace(phrase.Substring(start.Length), @"[, ]+", " ").Trim();
            string name = "";
            if (rest.StartsWith("for ", StringComparison.Ordinal))
            {
                var divider = Regex.Match(rest, @" (?:if |with |allowing |it takes )");
                if (!divider.Success || divider.Index <= 4) return Help;
                name = Regex.Replace(rest.Substring(4, divider.Index - 4), @"\A(?:(?:my|the) )?(?:next )?", "");
                rest = rest.Substring(divider.Index + 1);
            }
            if (rest.Length == 0) return Help;
            var journey = Journey.Match(rest);
            if (!journey.Success)
                return Regex.IsMatch(rest, @"\A(?:if it takes|with |allowing |it takes )") ? Help : null;
            int travel = Minutes(journey.Groups["travel"].Value);
            int extra = Minutes(journey.Groups["extra"].Value);
            if (travel < 1 || extra < 0 || travel + extra > 1440)
                return "Please give the journey and any extra time in minutes or hours, up to a day in total.";

            var day = Regex.Match(name, @"(?:\A| )(today|tomorrow)\z");
            if (day.Success) name = name.Substring(0, day.Index);
            var date = nowUtc.ToLocalTime().Date.AddDays(day.Groups[1].Value == "tomorrow" ? 1 : 0);
            var title = Regex.IsMatch(name, @"\A(?:appointment|event|calendar event|reminder)?\z") ? null :
                new Regex(@"\b" + Regex.Escape(name) + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            ScheduledItem next;
            try
            {
                var entries = items == null ? null : items();
                if (entries == null) return "I couldn't read your calendar.";
                next = entries.Where(i => !i.Timer && i.DueUtc >= nowUtc &&
                    (!day.Success || i.DueUtc.ToLocalTime().Date == date) &&
                    (title == null || title.IsMatch(i.Message))).OrderBy(i => i.DueUtc).FirstOrDefault();
            }
            catch (Exception ex)
            {
                if (!Program.IsStorageError(ex)) throw;
                return "I couldn't read your calendar.";
            }
            if (next == null) return "I couldn't find a matching upcoming entry in your calendar.";
            var departure = next.DueUtc.AddMinutes(-travel - extra);
            string entry = next.Message.Trim().TrimEnd('.') + " " + Clock(next.DueUtc, nowUtc);
            if (departure < nowUtc)
            {
                double late = (nowUtc.AddMinutes(travel) - next.DueUtc).TotalMinutes;
                return late > 0 ? "Leaving now would put you about " + Unit((int)Math.Ceiling(late)) + " late for " + entry + "." :
                    "Leave now for " + entry + ". You can still make it, but with less time to spare.";
            }
            string leave = departure == nowUtc ? "now" :
                departure.ToLocalTime().Date == next.DueUtc.ToLocalTime().Date ?
                    "at " + departure.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) : Clock(departure, nowUtc);
            return "Leave " + leave + " for " + entry + "." +
                (extra > 0 ? " That gives you " + Unit(extra) + " to spare." : "");
        }

        private static string Unit(int minutes) { return minutes + (minutes == 1 ? " minute" : " minutes"); }

        private static string Clock(DateTime utc, DateTime now)
        {
            var local = utc.ToLocalTime();
            var today = now.ToLocalTime().Date;
            return "at " + local.ToString("HH:mm", CultureInfo.InvariantCulture) +
                (local.Date == today ? " today" : local.Date == today.AddDays(1) ? " tomorrow" :
                " on " + local.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("en-GB")));
        }
    }
}
