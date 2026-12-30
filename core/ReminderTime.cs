using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal static class ReminderTime
    {
        private static readonly string[] Days = { "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday" };
        private const string Prefix = @"\A(?:(?:set|add|create) (?:a )?reminder (?:for )?|(?:set|add|create|book|schedule) (?:an )?appointment (?:for )?|remind me )";
        private const string Weekday = @"(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)";
        private const string Day = @"(?<day>today|tomorrow|tommorow|tomorow|tommorrow|(?:the )?day after tomorrow|" +
            @"(?:next |this )?" + Weekday + @"|" + Weekday + @" (?:next|this) week|[0-9]{4}-[0-9]{2}-[0-9]{2})";
        private const string Clock = @"(?<clock>quarter to [a-z0-9. ]{1,29}?|[a-z0-9.: '’-]{1,40}?)";
        private const string Subject = @",? (?:to|about) (?<message>.{1,150})\z";
        private const RegexOptions PatternOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex DayFirst = new Regex(Prefix + @"(?:on )?" + Day + @",? (?:at )?" + Clock + Subject, PatternOptions);
        private static readonly Regex TimeFirst = new Regex(Prefix + @"(?:at )?" + Clock + @",? (?:(?:on|for) )?" + Day + Subject, PatternOptions);
        // Keep the subject verbatim. A date and an explicit clock are both required
        // even when the speaker leads with the task instead of the time.
        private const string TaskFirst = Prefix + @"(?:to |about )?(?<message>.{1,150}?),? ";
        private static readonly Regex TaskThenDay = new Regex(TaskFirst + @"(?:on |for )?" + Day + @",? at " + Clock + @"[.!?]?\z", PatternOptions);
        private static readonly Regex TaskThenTime = new Regex(TaskFirst + @"at " + Clock + @",? (?:on |for )?" + Day + @"[.!?]?\z", PatternOptions);
        private static readonly Regex Period = new Regex(@" *(?<period>[ap])\.? *m\.?\z", PatternOptions);
        private static readonly Regex Numeric = new Regex(@"\A(?<hour>[0-9]{1,2}|[a-z]+)(?:[:.](?<minute>[0-9]{2}))?\z", PatternOptions);
        private static readonly Regex Idiom = new Regex(@"\A(?<part>half past|quarter past|quarter to) (?<hour>[a-z]+|[0-9]{1,2})\z", PatternOptions);

        internal static bool TryParse(string text, out string day, out int minuteOfDay, out string message)
        {
            day = message = null;
            minuteOfDay = -1;
            var match = DayFirst.Match(text);
            if (!match.Success) match = TimeFirst.Match(text);
            if (!match.Success)
            {
                match = TaskThenDay.Match(text);
                if (!match.Success) match = TaskThenTime.Match(text);
                if (!match.Success || Regex.IsMatch(match.Groups["message"].Value, @"\A(?:on|for|about|at|to|to do)\z", PatternOptions)) return false;
            }
            day = ReadPeriod(match.Groups["day"].Value.ToLowerInvariant());
            if (day == "tommorow" || day == "tomorow" || day == "tommorrow") day = "tomorrow";
            message = match.Groups["message"].Value.Trim();
            if (message.EndsWith(".", StringComparison.Ordinal))
                message = message.Substring(0, message.Length - 1).TrimEnd();
            minuteOfDay = ReadClock(match.Groups["clock"].Value.ToLowerInvariant());
            return true;
        }

        private static int ReadClock(string text)
        {
            text = Regex.Replace(text.Trim(), @" o['’]?clock(?= |$)", "");
            if (text == "noon" || text == "midday") return 720;
            if (text == "midnight") return 0;
            var period = Period.Match(text);
            if (period.Success) text = text.Substring(0, period.Index);
            int hour, minute = 0;
            // Only reached with a reminder, day and subject already matched.
            // The normal hour, minute and meridiem checks still apply to HHMM.
            if (Regex.IsMatch(text, @"\A[0-9]{3,4}\z"))
                text = text.Insert(text.Length - 2, ":");
            var numeric = Numeric.Match(text);
            var idiom = Idiom.Match(text);
            if (numeric.Success)
            {
                if (!LocalIntents.TrySpokenNumber(numeric.Groups["hour"].Value, out hour)) return -1;
                if (numeric.Groups["minute"].Success)
                    minute = int.Parse(numeric.Groups["minute"].Value, CultureInfo.InvariantCulture);
            }
            else if (idiom.Success)
            {
                if (!LocalIntents.TrySpokenNumber(idiom.Groups["hour"].Value, out hour)) return -1;
                string part = idiom.Groups["part"].Value;
                minute = part == "half past" ? 30 : part == "quarter past" ? 15 : -15;
            }
            else
            {
                int separator = text.IndexOf(' ');
                if (separator < 0 || !LocalIntents.TrySpokenNumber(text.Substring(0, separator), out hour)) return -1;
                string words = text.Substring(separator + 1);
                if (words.StartsWith("oh ", StringComparison.Ordinal) || words.StartsWith("zero ", StringComparison.Ordinal))
                    words = words.Substring(words.IndexOf(' ') + 1);
                if (!LocalIntents.TrySpokenNumber(words, out minute)) return -1;
            }
            if (minute > 59 || (period.Success ? hour < 1 || hour > 12 : hour < 0 || hour > 23)) return -1;
            if (period.Success) hour = hour % 12 + (period.Groups["period"].Value == "p" ? 12 : 0);
            return (hour * 60 + minute + 1440) % 1440;
        }

        internal static bool ValidDay(string day)
        {
            DateTime date;
            string week = WeekScope(day);
            if (week != null) return day != week && Array.IndexOf(Days, day.Substring(0, day.Length-week.Length-1)) >= 0;
            return day == "today" || day == "tomorrow" || day == "the day after tomorrow" ||
                Array.IndexOf(Days, day) >= 0 || TryDate(day, out date);
        }

        private static readonly Regex PartOfDay = new Regex(@" (morning|afternoon|evening)\z", RegexOptions.CultureInvariant);

        // Day parts apply only to calendar reads. A reminder write still needs an exact time.
        internal static string DayRange(string period)
        {
            return period == null ? null : PartOfDay.Replace(period, "");
        }

        internal static bool ValidPeriod(string period)
        {
            period = DayRange(period);
            string week = WeekScope(period);
            return (week != null && week == period) || ValidDay(period);
        }

        private static string WeekScope(string period)
        {
            if (period == null) return null;
            if (period == "this week" || period.EndsWith(" this week", StringComparison.Ordinal)) return "this week";
            if (period == "next week" || period.EndsWith(" next week", StringComparison.Ordinal)) return "next week";
            return null;
        }

        // Calendar reads use the same Monday to Sunday boundaries as the week view.
        // Keep writes on the stricter ValidDay grammar.
        internal static string ReadPeriod(string period)
        {
            string day = DayRange(period);
            string suffix = period.Substring(day.Length);
            if (day == "this" && suffix.Length != 0) return "today" + suffix;
            if (day == "day after tomorrow") return "the day after tomorrow" + suffix;
            if (day.StartsWith("next ", StringComparison.Ordinal) || day.StartsWith("this ", StringComparison.Ordinal))
            {
                string weekday = day.Substring(5);
                if (Array.IndexOf(Days, weekday) >= 0) return weekday + " " + day.Substring(0, 5) + "week" + suffix;
            }
            return period;
        }

        internal static string FollowUpPeriod(string input, string previous)
        {
            string phrase = IntentRouter.WithoutClosingPlease(
                IntentRouter.CommandText(input).TrimEnd('.', '?', '!').ToLowerInvariant());
            phrase = Regex.Replace(phrase,
                @"\A(?:and,? |(?:no|sorry),? )?(?:(?:what|how) about |i (?:mean|meant) |actually,? )?(?:for |on )?", "");
            string priorDay = DayRange(previous);
            var part = Regex.Match(phrase, @"\A(?:in )?(?:the )?(morning|afternoon|evening)\z");
            if (part.Success && priorDay != null) return priorDay + " " + part.Groups[1].Value;
            phrase = ReadPeriod(phrase);
            if (!ValidPeriod(phrase)) return null;
            string week = WeekScope(priorDay);
            string day = DayRange(phrase);
            return week != null && Array.IndexOf(Days, day) >= 0 ? day + " " + week + phrase.Substring(day.Length) : phrase;
        }

        internal static DateTime PeriodStart(string period, DateTime localToday)
        {
            if (period == "the day after tomorrow") return localToday.Date.AddDays(2);
            string week = WeekScope(period);
            if (week != null)
            {
                var monday = Monday(localToday).AddDays(week == "next week" ? 7 : 0);
                if (period == week) return monday;
                int index = Array.IndexOf(Days, period.Substring(0, period.Length - week.Length - 1));
                return monday.AddDays((index + 6) % 7);
            }
            DateTime date;
            if (TryDate(period, out date)) return date;
            int weekday = Array.IndexOf(Days, period);
            int offset = weekday >= 0 ? (weekday - (int)localToday.DayOfWeek + 7) % 7 : period == "tomorrow" ? 1 : 0;
            return localToday.Date.AddDays(offset);
        }

        private static bool TryDate(string day, out DateTime date)
        {
            return DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }

        internal static DateTime Monday(DateTime localDay)
        {
            return localDay.Date.AddDays(-((int)localDay.DayOfWeek + 6) % 7);
        }

        internal static bool TryResolve(string day, int minute, DateTime utcNow, TimeZoneInfo zone, out DateTime utc)
        {
            utc = default(DateTime);
            if (minute < 0 || minute >= 1440) return false;
            var localNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone);
            if (!ValidDay(day)) return false;
            int weekday = Array.IndexOf(Days, day);
            DateTime date = PeriodStart(day, localNow);
            var localDue = DateTime.SpecifyKind(date.AddMinutes(minute), DateTimeKind.Unspecified);
            if (weekday >= 0 && localDue <= localNow) localDue = localDue.AddDays(7);
            if (localDue <= localNow || zone.IsInvalidTime(localDue) || zone.IsAmbiguousTime(localDue)) return false;
            utc = TimeZoneInfo.ConvertTimeToUtc(localDue, zone);
            return true;
        }
    }
}
