using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Desktop
{
    // Choices are just labels. Drawing one never submits it as a command.
    internal sealed class OrbDraw
    {
        private static readonly Regex Start = new Regex(
            @"\A(?:(?:pick between|(?:pick|choose)(?: one)? (?:at random )?from|spin the orb (?:and |to )?pick (?:between|from))[ :,]+|(?:pick|choose) one[:,] *)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private readonly Random random = new Random();
        private readonly List<string> remaining = new List<string>();
        private string lastPick;
        private DateTime expires;

        internal string Answer(string text, string lastReply, DateTime now, Action<int,int> spin)
        {
            string input = IntentRouter.CommandText(text).TrimEnd('.', '?', '!', ' ');
            input = Regex.Replace(input, @",? please\z", "", RegexOptions.IgnoreCase);
            string phrase = input.ToLowerInvariant();
            bool again = phrase == "pick again" || phrase == "draw again" || phrase == "pick another one";
            if (again)
            {
                if (lastPick == null || lastPick != lastReply || now >= expires)
                {
                    remaining.Clear();
                    lastPick = null;
                    return phrase == "pick another one" ? null : "What shall I pick from?";
                }
                if (remaining.Count == 0)
                    return "That's the whole list. Give me a fresh list to start again.";
            }
            else
            {
                lastPick = null;
                remaining.Clear();
                if (Regex.IsMatch(phrase,@"\A(?:(?:can|could|would) you |please )?(?:toss|flip|spin) (?:a|the|one) coin(?: for me)?(?: please)?\z") || phrase=="heads or tails")
                {
                    int side = random.Next(2);
                    spin(2, side);
                    return side == 0 ? "Heads." : "Tails.";
                }
                var start = Start.Match(input);
                if (!start.Success) return null;
                string list = input.Substring(start.Length);
                const string hint = "Give me two to ten different options. Try saying 'Pick between tea and coffee.'";
                if (list.Length > 900) return hint;
                // Preserve "fish and chips" in "fish and chips or pizza".
                string separator = list.Contains(",") ? @" *, *(?:(?:and|or) )?| (?:or|and) (?=[^,]+$)" :
                    list.IndexOf(" or ", StringComparison.OrdinalIgnoreCase) >= 0 ? " or " : " and ";
                var labels = Regex.Split(list, separator, RegexOptions.IgnoreCase)
                    .Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (labels.Length < 2 || labels.Length > 10 || labels.Any(x => x.Length == 0 || x.Length > 80))
                    return hint;
                remaining.AddRange(labels);
                expires = now.AddMinutes(5);
            }
            int index = random.Next(remaining.Count);
            string winner = remaining[index];
            remaining.RemoveAt(index);
            spin(remaining.Count + 1, index);
            lastPick = "The orb picked " + winner + ".";
            return lastPick;
        }
    }
}
