using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Desktop
{
    internal static class ReadingTime
    {
        private enum Format { Count, Silent, Aloud }
        private const string FileType = @"(?:file|text|pdf|docx|doc|(?:word )?document|attachment|article|essay|draft|script|speech|presentation|assignment|report|template)";
        private const string Target =
            @"(?:(?<both>(?:both of )?(?:these|those|them)|(?:these|those|both|the|my|each|all|both of these|both of those|both of the)(?: two| three| four| 3| 4)? " + FileType + @"s|both|they)" +
            @"|(?:the )?(?<first>first (?:one|" + FileType + ")|" + FileType + @" (?:one|1))" +
            @"|(?:the )?(?<second>second (?:one|" + FileType + ")|" + FileType + @" (?:two|2))" +
            @"|(?:the )?(?<third>third (?:one|" + FileType + ")|" + FileType + @" (?:three|3))" +
            @"|(?:the )?(?<fourth>fourth (?:one|" + FileType + ")|" + FileType + @" (?:four|4))" +
            @"|(?:this|that|the|my) (?:(?:attached|uploaded|whole) )?" + FileType + @"|this|that|it)";
        private const string Intro = @"(?:(?:what's|what is|give me|tell me|show me|check) (?:the |my )?)?";
        private const string OfTarget = @" (?:of|for|in|on|across) " + Target;

        // Keep a count request separate from questions about a required assignment length.
        // Both patterns are anchored so extra instructions stay with the normal router.
        private static readonly Regex CountQuestion = new Regex(
            @"\A(?:(?:tell me )?how many words(?: (?:are|is)(?: there)?)?(?: (?:in|across))?(?: " + Target + @"(?: has| contains| long)?)?" +
            @"|how many words (?:does|do) " + Target + @" (?:have|contain)" +
            @"|how many words (?:has|have) " + Target + @" got" +
            @"|count (?:the )?words(?:" + OfTarget + @")?" +
            "|" + Intro + @"(?:total )?(?:word ?count|number of words)(?:" + OfTarget + @")?" +
            "|" + Intro + Target + @"'s word ?count)(?: in total| altogether| combined| together)?\z",
            RegexOptions.CultureInvariant);
        private static readonly Regex TimeQuestion = new Regex(
            @"\A(?:" + Intro + @"reading time(?:" + OfTarget + @")?" +
            @"|how long (?:(?:will|would|does|should) (?:it take (?:me )?to read " + Target + "|" + Target + @" take (?:me )?to read)" +
            @"|to read " + Target + @"))(?<aloud> aloud| out loud)?\z",
            RegexOptions.CultureInvariant);
        private static readonly Regex Word = new Regex(@"[\p{L}\p{Nd}][\p{L}\p{M}\p{Nd}]*(?:['’‑-][\p{L}\p{Nd}][\p{L}\p{M}\p{Nd}]*)*");

        private const int AloudRate = 150;
        private const string Limit = @"(?<limit>[0-9]{1,6})";
        private static readonly Regex TargetQuestion = new Regex(
            @"\A(?:how many (?:more )?words (?:do i (?:still )?need|are left|left|to go)(?: to (?:reach|hit|make|get to))?(?: for)? " + Limit + @"(?: words?)?" +
            @"|how (?:close|far) (?:am i|is " + Target + @") (?:to|from) " + Limit + @" words" +
            @"|(?:is|are) " + Target + @" (?:over|under|within) (?:the )?" + Limit + @"[ -]words?(?: limit)?" +
            @"|check " + Target + @" against (?:a |the |my )?" + Limit + @"[ -]words?(?: limit| target)?)\z");
        private static readonly Regex TalkQuestion = new Regex(
            @"\A(?:(?:will|does|would) " + Target + @" fit (?:in|into|within) (?:a )?" +
            @"|can i (?:read|present|deliver) " + Target + @"(?: aloud| out loud)? in )" + Limit +
            @"[ -](?:minutes?|mins?)(?: slot| presentation| talk)?(?: at (?<pace>[0-9]{1,4}) (?:wpm|words (?:a|per) minute))?\z");
        private static readonly Regex LengthQuestion = new Regex(
            @"\A(?:which (?:file|draft|document|essay|one) (?:is longer|has more words)|" +
            @"(?:compare (?:the )?word counts|what(?:'s| is) the (?:difference in word count|word count difference))(?: (?:of|between|for) (?:both|these|the two|my) (?:files|drafts|documents))?)\z");

        // Only use the already extracted snapshot. No second file read, OCR or model call.
        internal static string Answer(string phrase, AttachedFile[] files, int activeSlot)
        {
            var match = CountQuestion.Match(phrase);
            var format = Format.Count;
            if (!match.Success)
            {
                match = TimeQuestion.Match(phrase);
                if (!match.Success) return DraftCheck(phrase, files, activeSlot);
                format = match.Groups["aloud"].Success ? Format.Aloud : Format.Silent;
            }
            if (files == null || !files.Any(f => f != null))
                return "Drop a document onto the orb first.";

            if (!match.Groups["both"].Success)
            {
                int slot = match.Groups["first"].Success ? 0 : match.Groups["second"].Success ? 1 : match.Groups["third"].Success ? 2 : match.Groups["fourth"].Success ? 3 : activeSlot;
                if (slot < 0 || slot >= files.Length || files[slot] == null)
                    return "That file isn't on the orb.";
                return Describe(files[slot], format);
            }
            if (files.Skip(2).Any(f=>f!=null))
            {
                var present=files.Where(f=>f!=null).ToArray();
                if(present.Length>2 && match.Groups["both"].Value.StartsWith("both"))return "Which two files? Say “all files” for the complete set.";
                int total=present.Where(f=>f.Text!=null).Sum(f=>Count(f));
                string heading=present.Any(f=>f.Text==null) ? "" : format==Format.Count ?
                    Words(total)+(present.Any(f=>f.Coverage!=null)?" in the loaded text. ":" in total. ") : Estimate(total,format)+" ";
                return heading+String.Join(" ",files.Select((f,i)=>f==null?null:"File "+(i+1)+". "+Describe(f,format)).Where(t=>t!=null));
            }
            if (files.Length < 2 || files[0] == null || files[1] == null)
                return "There’s only one file on the orb. " + Describe(files.First(f => f != null), format);

            if (files[0].Text == null || files[1].Text == null)
                return "File one. " + Describe(files[0], format) + "\nFile two. " + Describe(files[1], format);
            int first = Count(files[0]), second = Count(files[1]);
            string summary = format == Format.Count
                ? Words(first + second) + (files.Any(f => f.Coverage != null) ? " in the loaded text." : " in total.")
                : Estimate(first + second, format);
            return summary + " File one" + (files[0].Coverage != null ? "'s excerpt" : "") + " has " + Words(first) +
                " and file two" + (files[1].Coverage != null ? "'s excerpt" : "") + " has " + Words(second) + ".";
        }

        private static string DraftCheck(string phrase, AttachedFile[] files, int activeSlot)
        {
            if (LengthQuestion.IsMatch(phrase))
            {
                if (files == null || files.Length < 2 || files[0] == null || files[1] == null)
                    return "Drop both drafts onto the orb so I can compare their lengths.";
                if (files.Take(2).Any(f => f.Text == null || f.Coverage != null))
                    return "I need the complete text of both drafts to compare their lengths. Try a DOCX or text file.";
                int a = Count(files[0]), b = Count(files[1]);
                if (a == b) return "Both drafts have " + Words(a) + ".";
                return (a > b ? "File one" : "File two") + " is " + Words(Math.Abs(a-b)) +
                    " longer. File one has " + Words(a) + " and file two has " + Words(b) + ".";
            }
            if ((!phrase.Contains("word") && !phrase.Contains("min")) || phrase.Length > 160) return null;
            var normal = Hermes.Core.Calculator.NormalizeNumberWords(phrase);
            normal = Regex.Replace(normal, @"\b([1-9][0-9]?) thousand(?: (?:and )?([0-9]{1,3}))?\b",
                m => (int.Parse(m.Groups[1].Value) * 1000 +
                    (m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0)).ToString(CultureInfo.InvariantCulture));
            var match = TargetQuestion.Match(normal);
            bool talk = !match.Success;
            if (talk) match = TalkQuestion.Match(normal);
            if (!match.Success) return null;
            int limit = int.Parse(match.Groups["limit"].Value, CultureInfo.InvariantCulture);
            if (limit == 0 || (talk && limit > 240))
                return talk ? "Give me a slot of 1 to 240 minutes." : "Give me a positive word target.";
            bool both = match.Groups["both"].Success;
            int slot = match.Groups["first"].Success ? 0 : match.Groups["second"].Success ? 1 : match.Groups["third"].Success ? 2 : match.Groups["fourth"].Success ? 3 : activeSlot;
            if (files == null || !files.Any(f => f != null)) return "Drop a document onto the orb first.";
            if (both && files.Count(f=>f!=null)<2)
                return "I need both files on the orb to check the combined length.";
            if (!both && (slot < 0 || slot >= files.Length || files[slot] == null))
                return "That file isn't on the orb.";
            var selected = both ? files.Where(f=>f!=null).ToArray() : new[] {files[slot]};
            if (selected.Any(f => f.Text == null || f.Coverage != null))
                return "I need the complete text to check that. Try a DOCX or text file with the whole draft.";
            int count = selected.Sum(f => Count(f));
            if (count == 0) return "I couldn’t find any words in the loaded text.";
            int pace = match.Groups["pace"].Success ? int.Parse(match.Groups["pace"].Value,CultureInfo.InvariantCulture) : AloudRate;
            if (pace < 30 || pace > 500) return "Choose a speaking pace between 30 and 500 words per minute.";
            int difference = count - (talk ? limit * pace : limit);
            if (!talk) return Words(count) + (difference == 0 ? ", exactly on target." :
                ", " + Words(Math.Abs(difference)) + (difference < 0 ? " below " : " over ") +
                limit.ToString("N0", CultureInfo.GetCultureInfo("en-GB")) + ".");
            int seconds = (int)Math.Ceiling(count * 60.0 / pace);
            string duration = (seconds < 60 ? "" : seconds / 60 + (seconds / 60 == 1 ? " minute " : " minutes ")) +
                (seconds % 60 == 0 ? "" : seconds % 60 + (seconds % 60 == 1 ? " second" : " seconds"));
            return (difference > 0 ? "Allow more time or cut about " + Words(difference) + "." :
                difference == 0 ? "Just, with no time for pauses." : "Yes, at a steady pace.") +
                " About " + duration.Trim() + " at " + pace + " words per minute, before pauses.";
        }

        private static int Count(AttachedFile file)
        {
            int count = 0;
            for (Match word = Word.Match(file.Text ?? ""); word.Success; word = word.NextMatch()) count++;
            return count;
        }

        private static string Describe(AttachedFile file, Format format)
        {
            if (file.DetailsOnly) return "I only have the file details, so I can’t count its words.";
            if (file.Text == null) return "That’s an image. I need extracted text to count words.";
            int count = Count(file);
            if (format == Format.Count)
                return Words(count) + (file.Coverage == null ? "." : " in the loaded excerpt.");
            return Estimate(count, format) +
                (file.Coverage == null ? "" : " That covers the loaded excerpt only. " + file.Coverage);
        }

        private static string Words(int count)
        {
            return count.ToString("N0", CultureInfo.GetCultureInfo("en-GB")) + (count == 1 ? " word" : " words");
        }

        private static string Estimate(int count, Format format)
        {
            if (count == 0) return "I couldn’t find any words in the loaded text.";
            bool aloud = format == Format.Aloud;
            int rate = aloud ? AloudRate : 200;
            int minutes = (int)Math.Round((double)count / rate, MidpointRounding.AwayFromZero);
            string duration = count < rate ? "under a minute" : minutes == 1 ? "about a minute" : "about " + minutes + " minutes";
            return Words(count) + ", " + duration + (aloud ? " to read aloud." : " to read.");
        }
    }
}
