
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Select whole, reviewed ledger and wiki facts locally.
    // Never ask a model to rank the unfiltered contents.
    internal static class LedgerContext
    {
        private static readonly HashSet<string> Common = new HashSet<string>((
            "the and for this that those these from with without what when why how which who where " +
            "have has had was were been being can could would should shall will may might you your our " +
            "his her they their about again last time previously now before after just did does doing " +
            "happen happened want tell give suggest recommend help decide please really usual usually " +
            "favourite favorite prefer preference preferences like love favour favor enjoy dislike hate " +
            "remember know notes memory saved ledger only make take get some first second other " +
            "mistake mistakes lost use using always never much more there then also very into any " +
            "something anything past went wrong prior still new think good idea normally kind sort type date result outcome").Split(' '));
        private static readonly Regex Preference = new Regex(
            @"\b(?:what|which)\b[^.?!]{0,80}\b(?:do i (?:usually |normally )?(?:prefer|like|enjoy|favou?r|drink|listen to)|(?:my|i['’]m) (?:usual|favou?rite|prefer\w*)|my (?:music|film|reading) preferences)\b|" +
            @"^do i (?:usually |normally )?(?:like|enjoy|prefer|favou?r|listen to|drink)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static bool AsksPreference(string text) { return Preference.IsMatch(text); }

        private static readonly Regex PreferenceSwitch = new Regex(
            @"^(?:and|what about|how about) (?:my )?(?:tea|coffee|espresso|drinks?|music|rap|songs?|tracks?|books?|films?|movies?|games?)[?!., ]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Recall = new Regex(
            @"\b(?:what (?:happened|went wrong) (?:the )?last time|what did i (?:lose|do|say) last time|what do you remember about)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex EventDetail = new Regex(
            @"\b(?:when did (?:i|we|that|it)|on what date did (?:i|we|that|it)|what was the (?:outcome|result) (?:when i|last time|of my)|did i (?:lose|recover|delete|overwrite))\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex FollowUp = new Regex(
            @"^(?:and\b|what (?:about|happened|went wrong|was the outcome|was the result)\b|when did (?:that|it)\b|why\b|tell me more\b|(?:would|should|could|can) i (?:try|do|use) (?:it|that)\b)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Check personal advice before it can reach the caption or TTS stream.
        // Reject new time anchors, claims of irreversible loss and invented
        // outcomes even if the model ignored the instructions about memories.
        private static readonly Regex AddedDetail = new Regex(
            @"\b(?:yesterday|last (?:night|week|month|year|monday|tuesday|wednesday|thursday|friday|saturday|sunday)|" +
            @"(?:\d+|one|two|three|a|an) (?:days?|weeks?|months?|years?) ago|(?:mon|tues|wednes|thurs|fri|satur|sun)day|" +
            @"january|february|march|april|june|july|august|september|october|november|december|(?:19|20)\d\d|" +
            @"\d{1,4}[-/]\d{1,2}[-/]\d{1,4}|forever|permanent(?:ly)?|irreversibl[ey]|unrecoverable|beyond recovery|" +
            @"(?:you|we) (?:lost|deleted|ruined|overwrote|overrode|destroyed|forgot|erased|recovered|corrupted))\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string CheckAdvice(string text, string notes, string query)
        {
            string evidence = notes + "\n" + query;
            foreach (Match detail in AddedDetail.Matches(text))
            {
                if (evidence.IndexOf(detail.Value, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                return "I can confirm only what you recorded, sir. “" + notes.Replace("\n", "” “") + "”";
            }
            return text;
        }

        private static HashSet<string> Terms(string text)
        {
            var terms = new HashSet<string>();
            string normal = Regex.Replace(text.ToLowerInvariant(), @"\bearl grey\b", "earlgrey");
            normal = Regex.Replace(normal, @"\br\s*(?:&|and)\s*b\b", "rnb");
            normal = Regex.Replace(normal, @"\bhip[ -]hop\b", "hiphop");
            normal = Regex.Replace(normal, @"\b(?:music genre\b|listen(?:ing)? to(?:\s+(?:today|tonight|at the moment))?[?.! ]*$)", "music");
            foreach (Match token in Regex.Matches(normal, @"[\p{L}\p{N}]{3,}"))
            {
                string word = token.Value;
                if (Common.Contains(word)) continue;
                switch (word)
                {
                    case "darjeeling": case "earlgrey": case "oolong": case "assam":
                        terms.Add("tea"); break;
                    case "espresso": case "latte": case "cappuccino":
                        terms.Add("coffee"); break;
                    case "excel": case "spreadsheets": case "worksheet": word = "spreadsheet"; break;
                    case "backups": word = "backup"; break;
                    case "songs": case "song": case "playlists": case "playlist": word = "music"; break;
                    case "movies": case "movie": case "films": word = "film"; break;
                    case "books": case "novels": case "novel": word = "book"; break;
                    case "drinks": word = "drink"; break;
                    case "apps": case "applications": case "application": word = "app"; break;
                    case "rushed": case "rushing": word = "rush"; break;
                }
                terms.Add(word);
            }
            return terms;
        }

        private static readonly string[] Genres = { "rap", "hiphop", "rnb", "jazz", "reggae" };

        private static int Score(HashSet<string> subject, string note)
        {
            var terms = Terms(note);
            int score = subject.Count(terms.Contains);
            if (subject.Contains("music"))
            {
                // An explicit genre wins over the general music category.
                // Don't present a rap note as evidence the owner enjoys jazz.
                if (subject.Overlaps(Genres))
                {
                    if (!Genres.Any(g => subject.Contains(g) && terms.Contains(g))) return 0;
                }
                else if (!terms.Contains("music") && terms.Overlaps(Genres)) score++;
            }
            if (subject.Contains("drink") && !subject.Contains("tea") && !subject.Contains("coffee") && (terms.Contains("tea") || terms.Contains("coffee"))) score++;
            return score;
        }

        internal static string Select(ref IList<ConversationMessage> messages, string notes, string decision,
            out string direct)
        {
            direct = null;
            if (messages == null || messages.Count == 0) return null;
            int last = messages.Count - 1;
            string query = decision ?? IntentRouter.CommandText(messages[last].Text);
            var subject = Terms(query);
            var prior = messages.Take(last).LastOrDefault(m => m.Role == "user");
            string previousScope = last > 0 && messages[last - 1].Role == "assistant" ? messages[last - 1].LedgerScope : null;
            string[] inherited = null;
            if (decision == null && subject.Count == 0 && FollowUp.IsMatch(query.TrimStart()))
            {
                // Use the last answer's approved scope through short chains,
                // intersecting it with the current ledger so edits take effect.
                if (!string.IsNullOrEmpty(previousScope)) inherited = previousScope.Split('\n');
                else if (prior != null) subject = Terms(prior.Text);
            }

            string[] facts = (notes ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            bool preference = decision == null && (Preference.IsMatch(query) ||
                (prior != null && Preference.IsMatch(prior.Text) && PreferenceSwitch.IsMatch(query)));
            bool eventDetail = decision == null && EventDetail.IsMatch(query);
            var relevant = facts.Where(n => !preference ||
                Regex.IsMatch(n, @"(?i)\b(prefer\w*|favou?r\w*|like|love|enjoy|hate|dislike|usually|drink|usual|listen to)\b"))
                .Select(n => new { Note = n, Weight = inherited == null ? Score(subject, n) : inherited.Contains(n) ? 1 : 0 })
                .Where(n => n.Weight > 0)
                .GroupBy(n => n.Weight).OrderByDescending(group => group.Key)
                .Take(1).SelectMany(group => group).Take(2).Select(n => n.Note).ToArray();

            if (decision == null && (preference || Recall.IsMatch(query) || eventDetail))
            {
                // Quoting the approved wording prevents invented dates, motives
                // and consequences. No generated claim is treated as a new fact.
                if (relevant.Length != 0)
                    direct = (eventDetail ? "The only detail I can confirm is your note, sir. “" : "In your words, sir, “")
                        + string.Join("” “", relevant) + "”";
                else if (!messages.Take(last).Any(m => m.Role == "user" && Score(subject, m.Text) > 0 &&
                    !Preference.IsMatch(m.Text) && !Recall.IsMatch(m.Text) && !EventDetail.IsMatch(m.Text)))
                    direct = "I have no confirmed record of that, sir.";
            }

            // For a clear repeat of the same data-loss risk, give the practical
            // safeguard immediately. No model needs to rewrite the history.
            if (decision == null && direct == null && relevant.Length != 0)
            {
                bool skippingBackup =
                    Regex.IsMatch(query, @"(?i)\b(?:without (?:a |any )?backup|skip(?:ping)? (?:the |a )?backup|edit(?:ing)? (?:the |my )?only copy)\b") &&
                    Regex.IsMatch(query, @"(?i)\b(?:should i|can i|i want to|i plan to|i['’]m going to|agree|good idea)\b");
                bool safeEdit = Regex.IsMatch(query, @"(?i)\b(?:edit|modify|change|update|sort|clean up)\b") &&
                    Regex.IsMatch(query, @"(?i)\b(?:safely|carefully|safest|avoid (?:losing|data loss)|without losing)\b");
                string loss = relevant.FirstOrDefault(n => (skippingBackup || (safeEdit &&
                    Regex.IsMatch(n, @"(?i)\b(?:backups?|back up|copy|spreadsheet|file|document|database)\b"))) &&
                    Regex.IsMatch(n, @"(?i)\b(?:lost|loss|deleted|overwrote|corrupt\w*)\b"));
                if (loss != null)
                    direct = "If I may, sir, make a backup first and edit a copy. Your note says, “" + loss + "”";
            }

            if (decision == null && last > 0 && direct == null)
            {
                // Previous answers may quote a fact. Drop the corresponding pair
                // on a topic switch, even if it came from saved chat history.
                var unrelated = facts.Except(relevant).ToArray();
                var history = new List<ConversationMessage>();
                for (int i = 0; i < last; i++)
                {
                    int start = i;
                    if (messages[i].Role == "user" && i + 1 < last && messages[i+1].Role == "assistant") i++;
                    var scope = messages[i].LedgerScope;
                    if (!string.IsNullOrEmpty(scope) && scope.Split('\n').Except(relevant).Any()) continue;
                    if (unrelated.Length != 0)
                    {
                        var pair = Terms(messages[start].Text + " " + messages[i].Text);
                        if (unrelated.Any(n => Score(pair, n) > 0)) continue;
                    }
                    for (int j = start; j <= i; j++) history.Add(messages[j]);
                }
                history.Add(messages[last]);
                messages = history;
            }
            return string.Join("\n", relevant);
        }
    }
}
