using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Keep the original value across conversions, never a rounded display string.
    internal sealed class Quantity
    {
        private sealed class Unit
        {
            internal string Name, Dimension;
            internal decimal Scale;
        }
        private static readonly Dictionary<string, Unit> Units = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
        private Unit source, destination;
        internal string TargetName { get { return destination.Name; } }
        private decimal value;

        static Quantity()
        {
            Add("speed", 3600, "m/s", "m per second", "metres per second", "meters per second");
            Add("speed", 1000, "km/h", "km per hour", "kph", "kmh", "kilometres per hour", "kilometers per hour");
            Add("speed", 1609.344m, "mph", "miles per hour");
            Add("speed", 1852m, "knots", "knot", "kt", "kts");
            Add("length", 1, "m", "metre", "metres", "meter", "meters");
            Add("length", 0.001m, "mm", "millimetre", "millimeter", "millimetres", "millimeters");
            Add("length", 0.01m, "cm", "centimetre", "centimeter", "centimetres", "centimeters");
            Add("power", 1, "W", "watt", "watts");
            Add("power", 1000, "kW", "kilowatt", "kilowatts");
            Add("mass", 1, "g", "gram", "grams");
            Add("mass", 1000, "kg", "kilogram", "kilograms", "kilo", "kilos");
            Add("time", 1, "seconds", "second", "secs", "sec");
            Add("time", 60, "minutes", "minute", "mins", "min");
            Add("time", 3600, "hours", "hour", "hrs", "hr");
            Add("length", 1000, "km", "kilometres", "kilometers");
            Add("length", 0.3048m, "ft", "foot", "feet");
            Add("length", 0.0254m, "inches", "inch", "in");
            Add("force", 1, "N", "newton", "newtons");
            Add("force", 1000, "kN", "kilonewtons", "kilonewton", "kilo newton", "kilo newtons");
            Add("force", 4.4482216152605m, "lbf", "pounds force", "pound force");
            Add("pressure", 1, "Pa", "pascals");
            Add("pressure", 1000, "kPa", "kilopascal", "kilopascals", "kilo pascal", "kilo pascals");
            Add("pressure", 1000000, "MPa", "megapascal", "megapascals", "mega pascal", "mega pascals");
            Add("pressure", 100000, "bar");
            Add("pressure", 6894.757293168m, "psi");
        }

        private static void Add(string dimension, decimal scale, params string[] names)
        {
            var unit = new Unit { Name = names[0], Dimension = dimension, Scale = scale };
            foreach (var name in names) Units.Add(name, unit);
        }

        internal static TurnResult Convert(CommandRequest request, string text, Quantity previous)
        {
            string phrase = IntentRouter.WithoutClosingPlease(text.ToLowerInvariant().Replace('’', '\''));
            if (request.Source == CommandSource.Voice)
            {
                // Repair a split technical term only when the *other* unit
                // independently establishes its dimension. Never infer kN from kg.
                const string start = @"\A(?:(?:what(?:'s| is)?|convert) )?(-?\d{1,10}(?:\.\d{1,8})?)\s*";
                const string force = @"new ?t(?:on'?s?|ones|ong(?:ue)?s?|orng(?:e)?s|au(?:ngs?|nts)|awings)";
                const string intoNewtons = @" (?:in|to|into) (newtons?|n)\z";
                const string pressure = @"(?:killa|kie?la|keala|keeler|killer|kilo|kiva|kewa) pass?cal'?s?\z";
                var unclearForce = Regex.Match(phrase, start + @"(?:kg|kilos?|kilograms?)(?: " + force + ")?" + intoNewtons);
                if (unclearForce.Success)
                {
                    string value = unclearForce.Groups[1].Value;
                    return new TurnResult(request.Id, TurnState.Unsupported,
                        "I heard " + value + " kilograms. Did you mean kilonewtons? Please repeat the number and unit.",
                        pendingForceValue:value);
                }
                if (Regex.IsMatch(phrase, start + "mpc (?:in|to|into) " + pressure))
                    return new TurnResult(request.Id, TurnState.Unsupported,
                        "I couldn't confirm the pressure unit. Please repeat the value in megapascals or bar.");
                phrase = Regex.Replace(phrase, start + "(?:kilo|k) " + force + intoNewtons, "$1 kn to $2");
                phrase = Regex.Replace(phrase, start + @"(mpa|megapascals?|pa|pascals?|bar|psi) (?:in|to|into|and) " +
                    pressure, "$1 $2 to kilopascals");
                if (Regex.IsMatch(phrase, start + @"(?:(?:mpc|mpa|megapascals?|bar) (?:in|to|into|and) (?:(?:qa|kefir) pass?cal'?s?|qpc|key lpc))\z"))
                    return new TurnResult(request.Id, TurnState.Unsupported,
                        "Could you repeat the pressure units, for instance bar to kilopascals?");
            }
            // Normalise the question only when both units are known. In particular
            // "how many minutes are in my timer" is not a request for conversion.
            var inverse = Regex.Match(phrase, @"\Ahow many ([a-z/ ]{1,30}?) (?:are (?:there )?)?in (.+)\z");
            if (inverse.Success && Units.ContainsKey(inverse.Groups[1].Value))
                phrase = inverse.Groups[2].Value + " to " + inverse.Groups[1].Value;
            var follow = Regex.Match(phrase, @"\A(?:and,? )?(?:(?:what|how) about |what(?:'s| is) |(?:(?:no|sorry),? )?i (?:mean|meant) |actually,? )?(?:(?:that|it) )?(?:in |to |back to )?(.+)\z");
            Unit target;
            Quantity item = previous;
            if (previous == null || !follow.Success || !Units.TryGetValue(follow.Groups[1].Value, out target))
            {
                // Keep the previous destination only for an explicit correction with a unit.
                if (!Regex.IsMatch(phrase, @" (?:to|in|into) "))
                {
                    if (previous == null) return null;
                    var correction = Regex.Match(phrase, @"\A(?:(?:(?:no|sorry),? )?i (?:mean|meant) |actually,? )(.+)\z");
                    if (!correction.Success) return null;
                    phrase = correction.Groups[1].Value + " to " + previous.TargetName.ToLowerInvariant();
                }
                var match = Regex.Match(Calculator.NormalizeNumberWords(phrase),
                    @"^(?:what(?:'s| is) |convert |how much is )?(-?\d{1,10}(?:\.\d{1,8})?)\s*([a-z/ ]+?) (?:to|in|into) ([a-z/ ]+)$");
                Unit from;
                decimal amount;
                if (!match.Success || !decimal.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out amount) || !Units.TryGetValue(match.Groups[2].Value, out from)
                    || !Units.TryGetValue(match.Groups[3].Value, out target)) return null;
                item = new Quantity { source = from, value = amount };
            }
            if (target.Dimension != item.source.Dimension)
                return new TurnResult(request.Id, TurnState.Unsupported, "I can’t convert " + item.source.Dimension + " to " + target.Dimension + ".");
            // Never mutate a previous result. A cancelled turn must leave it untouched.
            item = new Quantity { source = item.source, value = item.value, destination = target };
            decimal answer = item.value * item.source.Scale / target.Scale;
            decimal shown = Math.Round(answer, 5);
            string display = (shown == 0 && answer != 0 ? answer : shown).ToString("0.############################", CultureInfo.InvariantCulture);
            string label=target.Name;
            if (target.Dimension=="time" && shown==1) label=label.TrimEnd('s');
            return new TurnResult(request.Id, TurnState.Complete,
                (answer != shown && shown != 0 ? "About " : "") + display + " " + label + ".",
                number: answer, quantity: item);
        }
    }
}
