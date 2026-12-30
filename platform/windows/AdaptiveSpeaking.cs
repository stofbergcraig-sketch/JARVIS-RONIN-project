using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hermes.Platform
{
    internal static class AdaptiveSpeaking
    {
        private const double CarefulRate = .90;
        private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex DateToken = new Regex(
            @"(?<![\w/])(?:\d{1,2}/\d{1,2}/20\d{2}|20\d{2}-\d{2}-\d{2})(?![\w/])",
            RegexOptions.CultureInvariant);
        private static readonly string[] DateFormats = { "d/M/yyyy", "yyyy-MM-dd" };
        private static readonly Regex WrittenDate = new Regex(
            @"\b(?:[1-9]|[12]\d|3[01])(?:st|nd|rd|th)?\s+(?:of\s+)?(?:January|February|March|April|May|June|July|August|September|October|November|December)\b",
            IgnoreCase);
        private static readonly Regex Time = new Regex(
            @"(?<![\w:/])(?:[01]?\d|2[0-3]):[0-5]\d(?![\w:/])", RegexOptions.CultureInvariant);
        // The short SI symbols stay case-sensitive. A time or measurement is a useful
        // cue, but arbitrary numbers, model names and version strings are not.
        private static readonly Regex Measurement = new Regex(
            @"(?<![\w.,/])\d{1,6}(?:[.,]\d{1,6})?\s*(?:(?:km/h|m/s|mph|km|mm|cm|m|kg|g|mg|ft|kN|N|MPa|kPa|Pa|psi|lbf|kWh|kW|Hz|GiB|MiB|MB|GB|°\s*[CF])\b|%(?!\w))",
            RegexOptions.CultureInvariant);
        private static readonly Regex TechnicalTerm = new Regex(
            @"\b(?:gibibytes?|mebibytes?|megapascals?|kilopascals?|kilonewtons?|kilowatt-hours?|thermocouples?|stoichiometr(?:y|ic)|piezoelectric(?:ity)?|viscoelastic(?:ity)?)\b",
            IgnoreCase);
        private static readonly Regex WebAddress = new Regex(@"\bhttps?://\S+", IgnoreCase);

        internal static double PlaybackRate(string text, bool enabled, bool wakeCue)
        {
            if (!enabled || wakeCue || string.IsNullOrWhiteSpace(text) || text.Length > 1600)
                return 1;
            text = WebAddress.Replace(text, "");
            if (Time.IsMatch(text) || WrittenDate.IsMatch(text) || Measurement.IsMatch(text) || TechnicalTerm.IsMatch(text))
                return CarefulRate;
            foreach (Match match in DateToken.Matches(text))
            {
                DateTime date;
                if (DateTime.TryParseExact(match.Value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    return CarefulRate;
            }
            return 1;
        }
    }
}
