using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Platform
{
    internal static class SpeechReadout
    {
        private static readonly string[] Units = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
            "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
        private static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
        private static readonly string[] Ordinals = { "", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth",
            "tenth", "eleventh", "twelfth", "thirteenth", "fourteenth", "fifteenth", "sixteenth", "seventeenth", "eighteenth", "nineteenth",
            "twentieth", "twenty-first", "twenty-second", "twenty-third", "twenty-fourth", "twenty-fifth", "twenty-sixth", "twenty-seventh",
            "twenty-eighth", "twenty-ninth", "thirtieth", "thirty-first" };

        internal static string ForRyan(string text)
        {
            if (Regex.IsMatch(text, @"\A£[0-9]{1,6}\.[0-9]{2}\z"))
                return "That comes to " + Format(text) + ".";
            // Standalone calculator answers lack enough surrounding speech for
            // very short takes. Also prevent four digits being read as a year.
            // Leave embedded numbers, IDs with leading zeroes and quoted text alone.
            if (Regex.IsMatch(text, @"\A(?:0|[1-9][0-9]{0,5})\z"))
            {
                var words = DecimalWords(text);
                return "That comes to " + words + ".";
            }
            // Treat conversion answers as quantities. An unqualified "1080"
            // can otherwise be read in two chunks or mistaken for a year.
            var duration = Regex.Match(text, @"\A([1-9][0-9]{2,5}) (seconds|minutes|hours)\.?\z");
            if (duration.Success) return "That comes to " + DecimalWords(duration.Groups[1].Value) + " " + duration.Groups[2].Value + ".";
            // Give isolated quantities the same natural onset as calculator answers.
            // Ordinary sentences and quoted measurements keep their original wording.
            if (Regex.IsMatch(text, @"\A(?:0|[1-9]\d{0,5})(?:\.\d{1,6})? (?:kPa|m|N|km/h)\.\z"))
                return "That comes to " + Format(text);
            return Format(text);
        }

        internal static string Format(string text)
        {
            text = Regex.Replace(text, @"(?<!\w)£([0-9]{1,6})\.([0-9]{2})(?!\w|[.,]\d)", m =>
            {
                int pounds = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int pence = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                string major = Number(pounds) + (pounds == 1 ? " pound" : " pounds");
                if (pence == 0) return major;
                return (pounds == 0 ? "" : major + " and ") + Number(pence) + (pence == 1 ? " penny" : " pence");
            });
            text = Regex.Replace(text, @"\bRAM check · ([0-6])/6 readings\b",
                m => "RAM check. I've taken " + Units[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] + " of six readings");
            text = Regex.Replace(text, @"(?<![\w/])(?:[0-3]?[0-9])/[01]?[0-9]/20[0-9]{2}(?![\w/])", match =>
            {
                DateTime date;
                if (!DateTime.TryParseExact(match.Value, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    return match.Value;
                int next = match.Index + match.Length;
                bool followedByTime = next + 3 < text.Length && text[next] == ' ' &&
                    (text[next + 2] == ':' || text[next + 3] == ':');
                return "the " + Ordinals[date.Day] + " of " + date.ToString("MMMM", CultureInfo.GetCultureInfo("en-GB")) +
                    ", twenty " + Number(date.Year % 100) + (followedByTime ? ", at" : "");
            });
            text = Regex.Replace(text, @"(?<![\w:])(?<hour>[01]?[0-9]|2[0-3]):(?<minute>[0-5][0-9])(?![\w:])(?:\s*(?<meridiem>[ap]m)\b)?", match =>
            {
                int hour = int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture);
                int minute = int.Parse(match.Groups["minute"].Value, CultureInfo.InvariantCulture);
                var marker = match.Groups["meridiem"].Value;
                string spokenHour = Number(hour % 12 == 0 ? 12 : hour % 12);
                string spokenMinutes = minute == 0 ? "" : (minute < 10 ? " oh " : " ") + Number(minute);
                return spokenHour + spokenMinutes + (marker.Equals("pm", StringComparison.OrdinalIgnoreCase) || (marker == "" && hour >= 12) ? " p m" : " a m");
            }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            text = Regex.Replace(text, @"(?<![\w.,])([0-9]{1,3}(?:[.,][0-9]{1,3})?)\s+of\s+([0-9]{1,3}(?:[.,][0-9]{1,3})?)\s+GiB\b",
                m => DecimalWords(m.Groups[1].Value) + " out of " + DecimalWords(m.Groups[2].Value) + " gibibytes");
            text = Regex.Replace(text, @"(?<![\w.,])([0-9]{1,3}(?:[.,][0-9]{1,3})?)\s*(GiB\b|%)",
                m => DecimalWords(m.Groups[1].Value) + (m.Groups[2].Value == "%" ? " percent" : " gibibytes"));
            text = Regex.Replace(text, @"\b(reminder|timer) #([0-9]{1,3})\b",
                m => m.Groups[1].Value + " " + DecimalWords(m.Groups[2].Value), RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"(?<![\w.,])([0-9]{1,6}(?:\.[0-9]{1,6})?)\s*(km/h|m/s|mph|kN|MPa|kPa|Pa|psi|lbf|N|mm|cm|km|m|ft|kW|W|kg|g|Hz)\b", m =>
            {
                string unit;
                bool one = Decimal.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) == 1;
                switch (m.Groups[2].Value)
                {
                    case "km/h": unit = one ? "kilometre per hour" : "kilometres per hour"; break;
                    case "m/s": unit = one ? "metre per second" : "metres per second"; break;
                    case "mph": unit = one ? "mile per hour" : "miles per hour"; break;
                    case "kN": unit = "kilonewton"; break;
                    case "MPa": unit = "megapascal"; break;
                    case "kPa": unit = "kilopascal"; break;
                    case "mm": unit = "millimetre"; break;
                    case "cm": unit = "centimetre"; break;
                    case "W": unit = "watt"; break;
                    case "kg": unit = "kilogram"; break;
                    case "g": unit = "gram"; break;
                    case "km": unit = "kilometre"; break;
                    case "m": unit = "metre"; break;
                    case "ft": unit = one ? "foot" : "feet"; break;
                    case "N": unit = "newton"; break;
                    case "Pa": unit = "pascal"; break;
                    case "psi": unit = one ? "pound per square inch" : "pounds per square inch"; break;
                    case "lbf": unit = one ? "pound force" : "pounds force"; break;
                    case "kW": unit = "kilowatt"; break;
                    default: unit = "hertz"; break;
                }
                if (!one && unit.IndexOf(' ') < 0 && unit != "hertz" && unit != "feet") unit += "s";
                return DecimalWords(m.Groups[1].Value) + " " + unit;
            });
            return text.Replace(" · ", ". ");
        }

        private static string DecimalWords(string input)
        {
            var parts = input.Split('.', ',');
            var whole = Number(int.Parse(parts[0], CultureInfo.InvariantCulture));
            return parts.Length == 1 ? whole : whole + " point " + string.Join(" ", parts[1].Select(c => Units[c - '0']));
        }

        private static string Number(int value)
        {
            if (value < 20) return Units[value];
            if (value < 100) return Tens[value / 10] + (value % 10 == 0 ? "" : "-" + Units[value % 10]);
            if (value >= 1000)
            {
                int rest = value % 1000;
                return Number(value / 1000) + " thousand" + (rest == 0 ? "" : (rest < 100 ? " and " : " ") + Number(rest));
            }
            return Units[value / 100] + " hundred" + (value % 100 == 0 ? "" : " and " + Number(value % 100));
        }
    }
}
