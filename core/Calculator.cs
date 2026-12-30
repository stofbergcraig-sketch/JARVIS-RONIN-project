using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed class Calculator
    {
        private static readonly Regex Prefix = new Regex(@"^(?:what(?:'s|’s| is)|calculate|work out|compute)\s+", RegexOptions.IgnoreCase);
        private static readonly Regex RoundPrevious = new Regex(
            @"\A(?:and )?(?:(?:round|put|give) (?:that|it|the (?:answer|result)) )?to (\d{1,2}) decimal places?\z", RegexOptions.CultureInvariant);
        private const string Units = "one|two|three|four|five|six|seven|eight|nine";
        private const string Tens = @"(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[ -](?:" + Units + "))?";
        private const string Under100 = Tens + "|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|" + Units + "|[0-9]{1,2}";
        private static readonly Regex Words = new Regex(@"\b(?:(?:a|" + Units + @") hundred(?:(?: and)? (?:" + Under100 + @"))?|" + Tens + @")\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Keep currency handling confined to a complete percentage expression.
        // Stripping symbols globally could silently combine unrelated amounts or units.
        private const string MoneyAmount = @"(?<amount>\d{1,12}(?:\.\d{1,2})?)";
        private static readonly Regex SterlingPercent = new Regex(
            @"\A(?<percent>\d{1,8}(?:\.\d{1,6})?)\s*%\s*of\s+(?:(?:£|gbp)\s*" + MoneyAmount +
            "|" + MoneyAmount + @"\s+(?:gbp|pounds?(?: sterling)?))\z", RegexOptions.CultureInvariant);
        private readonly string expression;
        private int position;
        private bool approximate;

        private Calculator(string expression) { this.expression = expression; }

        internal static TurnResult TryCalculate(CommandRequest request, string input, decimal? previous, Quantity previousUnit = null)
        {
            string text = input.ToLowerInvariant().Trim();
            text = Regex.Replace(text, @"(?:,?\s+ronin|,?\s+please)$", "");
            bool directed = Regex.IsMatch(text, @"^(?:calculate|work out|compute)\b|^(?:(?:what(?:'s|’s| is) )?(?:the )?)?(?:square root|sqrt|√)", RegexOptions.CultureInvariant);
            text = Prefix.Replace(text, "");
            if (text.StartsWith("the ", StringComparison.Ordinal)) text = text.Substring(4);
            text = Regex.Replace(text, @"^square root(?: of)?\s*|^√\s*", "sqrt ");
            text = NormalizeNumberWords(text);
            // British dictation can split the final two digits from a whole
            // hundred. Only fold that pair inside an explicit operation.
            if (request.Source == CommandSource.Voice &&
                Regex.IsMatch(text, @"\A\d{1,4}00 and \d{1,2} (?:divided by|times|plus|minus) \d+\z|\Asqrt \d{1,4}00 and \d{1,2}\z"))
                text = Regex.Replace(text, @"(?<=\d)00 and (\d{1,2})\b", m => m.Groups[1].Value.PadLeft(2, '0'));
            var rounding = RoundPrevious.Match(text);
            if (rounding.Success)
            {
                int digits = int.Parse(rounding.Groups[1].Value, CultureInfo.InvariantCulture);
                if (!previous.HasValue)
                    return new TurnResult(request.Id, TurnState.Unsupported, "Give me a number or calculation to round first.");
                if (digits > 12)
                    return new TurnResult(request.Id, TurnState.Unsupported, "Choose between zero and 12 decimal places.");
                var rounded = Math.Round(previous.Value, digits, MidpointRounding.AwayFromZero);
                return new TurnResult(request.Id, TurnState.Complete,
                    rounded.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), request.Locale) +
                        (previousUnit == null ? "" : " " + previousUnit.TargetName + "."),
                    memoryEligible: true, number: previous, quantity: previousUnit);
            }
            // A short spoken operator carries a recent scalar result across turns.
            // Keep signs, explicit calculations and standalone negatives literal.
            if (previous.HasValue && previousUnit == null &&
                Regex.IsMatch(input.Trim(), @"\A(?:plus|times|multiplied by|divided by) ", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(text, @"\A(?:plus|times|multiplied by|divided by) \d+(?:\.\d+)?\z"))
                text = "and " + text;
            text = Regex.Replace(text, @"\b(?:multiplied by|times)\b|×|(?<=\d)\s*x\s*(?=\d)", "*");
            text = Regex.Replace(text, @"\bdivided by\b|[÷]", "/");
            text = Regex.Replace(text, @"\bplus\b", "+");
            text = Regex.Replace(text, @"\b(?:negative|minus)\b|[−]", "-");
            text = Regex.Replace(text, @"\b(?:to the power of|raised to the power of)\b", "^");
            text = Regex.Replace(text, @"\bsquared\b", "^2");
            text = Regex.Replace(text, @"\bcubed\b", "^3");
            text = Regex.Replace(text, @"\bper\s*cent\b|\bpercent\b", "%");
            var sterling = SterlingPercent.Match(text);
            if (sterling.Success)
            {
                var amount = decimal.Parse(sterling.Groups["amount"].Value, CultureInfo.InvariantCulture);
                var rate = decimal.Parse(sterling.Groups["percent"].Value, CultureInfo.InvariantCulture);
                var total = Math.Round(amount * rate / 100m, 2, MidpointRounding.AwayFromZero);
                return new TurnResult(request.Id, TurnState.Complete, "£" + total.ToString("F2", CultureInfo.InvariantCulture),
                    memoryEligible: true, number: total);
            }
            text = Regex.Replace(text, @"%\s+of\s+", "% * ");
            if (previous.HasValue && Regex.IsMatch(text, @"^and\s*[+*/^\-]"))
                text = "(" + previous.Value.ToString(CultureInfo.InvariantCulture) + ")" + text.Substring(3);
            var safe = Regex.IsMatch(text, @"^(?:[0-9+*/^.%()\s\-]|sqrt)+$") && Regex.IsMatch(text, @"[0-9]");
            if (!safe)
                return directed ? new TurnResult(request.Id, TurnState.Unsupported,
                    "Give me a calculation, for example “square root of 125” or “15 percent of 260.”") : null;
            try
            {
                var calculator = new Calculator(text);
                decimal answer = calculator.Sum();
                if (calculator.Peek() != '\0') throw new FormatException();
                string shown = answer.ToString("0.######", request.Locale);
                return new TurnResult(request.Id, TurnState.Complete, calculator.approximate ? "About " + shown + "." : shown,
                    memoryEligible: true, number: answer);
            }
            catch (FormatException) { return new TurnResult(request.Id, TurnState.Unsupported, "I couldn't read that calculation. Try “calculate (8 + 4) times 3.”"); }
            catch (DivideByZeroException) { return new TurnResult(request.Id, TurnState.Unavailable, "Division by zero is undefined."); }
            catch (OverflowException) { return new TurnResult(request.Id, TurnState.Unavailable, "That result is outside the calculator’s range."); }
            catch (ArithmeticException error) { return new TurnResult(request.Id, TurnState.Unavailable, error.Message); }
        }

        internal static string NormalizeNumberWords(string text)
        {
            text = ConversationEngine.NormalizeSpokenNumbers(Words.Replace(text, ConvertNumber));
            text = Regex.Replace(text, @"(?<=\d)\s+point\s+(?=\d)", ".");
            return Regex.Replace(text, @"(?<=\d),(?=\d{3}(?!\d))", "");
        }

        private static string ConvertNumber(Match match)
        {
            string phrase = match.Value.ToLowerInvariant();
            int hundred = phrase.IndexOf(" hundred", StringComparison.Ordinal);
            int value;
            if (hundred < 0) return LocalIntents.TrySpokenNumber(phrase, out value)
                ? value.ToString(CultureInfo.InvariantCulture) : phrase;
            string leading = phrase.Substring(0, hundred);
            if (leading == "a") value = 1;
            else if (!LocalIntents.TrySpokenNumber(leading, out value)) return phrase;
            string tail = phrase.Substring(hundred + " hundred".Length).Trim();
            if (tail.StartsWith("and ", StringComparison.Ordinal)) tail = tail.Substring(4);
            int remainder = 0;
            if (tail.Length != 0 && !LocalIntents.TrySpokenNumber(tail, out remainder)) return phrase;
            return (value * 100 + remainder).ToString(CultureInfo.InvariantCulture);
        }

        private char Peek()
        {
            while (position < expression.Length && char.IsWhiteSpace(expression[position])) position++;
            return position < expression.Length ? expression[position] : '\0';
        }

        private bool Take(char character)
        {
            if (Peek() != character) return false;
            position++;
            return true;
        }

        private decimal Sum()
        {
            decimal value = Product();
            while (true)
            {
                if (Take('+')) value += Product();
                else if (Take('-')) value -= Product();
                else return value;
            }
        }

        private decimal Product()
        {
            decimal value = Factor();
            while (true)
            {
                if (Take('*')) value *= Factor();
                else if (Take('/')) value /= Factor();
                else return value;
            }
        }

        private decimal Factor()
        {
            if (Take('+')) return Factor();
            if (Take('-')) return -Factor();
            decimal value = Primary();
            if (Take('%')) value /= 100;
            if (!Take('^')) return value;
            decimal exponent = Factor();
            if (exponent != decimal.Truncate(exponent) || Math.Abs(exponent) > 28)
                throw new ArithmeticException("Use a whole-number exponent from minus 28 to 28.");
            decimal power = 1;
            for (int i = 0; i < Math.Abs(exponent); i++) power *= value;
            return exponent < 0 ? 1 / power : power;
        }

        private decimal Primary()
        {
            if (Take('('))
            {
                decimal inside = Sum();
                if (!Take(')')) throw new FormatException();
                return inside;
            }
            if (Peek() == 's' && expression.IndexOf("sqrt", position, StringComparison.Ordinal) == position)
            {
                position += 4;
                decimal radicand = Take('-') ? -Primary() : Primary();
                if (radicand < 0) throw new ArithmeticException("A negative number has no real square root.");
                var root = (decimal)Math.Sqrt((double)radicand);
                approximate |= root != 0 && radicand / root != root;
                return root;
            }
            int start = position;
            while (position < expression.Length && ((expression[position] >= '0' && expression[position] <= '9') ||
                expression[position] == '.')) position++;
            decimal result;
            if (!decimal.TryParse(expression.Substring(start, position - start), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out result)) throw new FormatException();
            return result;
        }
    }
}
