using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal static class EverydayAnswers
    {
        private static readonly Lazy<Dictionary<string, string>> Answers = new Lazy<Dictionary<string, string>>(Load);
        private static readonly Regex Capital = new Regex(
            @"\A(?:(?:can|could|would) you )?(?:(?:tell me |name |give me )?(?:what (?:is |city is )?)?(?:the )?capital(?: city)? (?:of|for) (?:the )?(?<country>[\p{L} .'-]+?)(?: is)?|(?:what is |name )?(?:the )?(?<country>[\p{L} .'-]+?)'s capital(?: city)?)\z",
            RegexOptions.CultureInvariant);

        internal static string Find(string text)
        {
            string answer;
            string key = Key(text);
            if (Answers.Value.TryGetValue(key, out answer)) return answer;
            if (key.Length > 115 || !key.Contains("capital")) return null;
            Match fact = Capital.Match(key);
            return fact.Success ? Atlas.CapitalAnswer(fact.Groups["country"].Value) : null;
        }

        internal static IEnumerable<string> Prompts { get { return Answers.Value.Keys; } }

        private static string Key(string text)
        {
            return IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant()
                .Replace('’', '\'').Replace("what's ", "what is ").TrimEnd('.', '?', '!', ' '));
        }

        private static Dictionary<string, string> Load()
        {
            var answers = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Hermes.Everyday"))
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Replace("{name}", RoninIdentity.Spoken)
                        .Replace("{idle}", RoninIdentity.Idle).Replace("{home}", RoninIdentity.Home)
                        .Replace("{identity}", RoninIdentity.Introduction).Replace("{acronym}", RoninIdentity.Acronym + ".");
                    int tab = line.IndexOf('\t');
                    if (tab < 1 || tab == line.Length - 1) throw new InvalidDataException("Invalid everyday answer.");
                    foreach (var prompt in line.Substring(0, tab).Split('|'))
                        answers.Add(Key(prompt), line.Substring(tab + 1));
                }
            }
            return answers;
        }
    }
}
