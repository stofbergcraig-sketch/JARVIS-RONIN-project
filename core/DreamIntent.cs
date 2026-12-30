using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal static class DreamIntent
    {
        // Keep recognition tightly scoped. In particular, don't rewrite "stream" in a
        // media request or launch the screensaver when the user is asking for help.
        private static readonly Regex Start = new Regex(
            @"\A(?:(?:start|enter|enable|open|show|activate|switch to|turn on|go into|go to|put (?:" + RoninIdentity.Key + @"|yourself) in) )?(?:the )?(dream|stream) mode(?: now)?\z");
        private static readonly Regex Help = new Regex(
            @"\A(?:(?:what's|what is|explain|describe|tell me about|do you have|is there|how (?:do|can) i (?:use|start|enter|enable|activate|turn on|stop|exit|leave|turn off)) (?:a |the |your )?dream mode|(?:how does (?:your )?dream mode work|what does (?:your )?dream mode do))(?: (?:in|on|for) (?:the )?" + RoninIdentity.Key + @"(?: app)?)?\z");

        private static string Normalise(string text)
        {
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text)
                .ToLowerInvariant().Replace('’', '\'').TrimEnd(' ', '.', '!', '?'));
            return phrase.StartsWith(RoninIdentity.Key + " ", System.StringComparison.Ordinal) ? phrase.Substring(RoninIdentity.Key.Length + 1) : phrase;
        }

        internal static bool Starts(string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            var match = Start.Match(Normalise(text));
            return match.Success && (source == CommandSource.Voice || match.Groups[1].Value == "dream");
        }

        internal static bool Stops(string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            return Regex.IsMatch(Normalise(text), @"\A(?:stop|exit|leave|turn off|end) (?:the )?dream mode(?: now)?\z");
        }

        internal static bool AsksAbout(string text)
        {
            return Help.IsMatch(Normalise(text));
        }
    }
}
