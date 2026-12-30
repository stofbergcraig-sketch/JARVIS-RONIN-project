using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Hermes.Desktop
{
    // A local evidence finder. A matching paragraph is a reading aid, never a mark.
    internal static class AssignmentCheck
    {
        private static readonly Regex Instruction = new Regex(
            @"^(?:(?:task|section|criterion)\s*)?(?:(?:[A-Z]*\.?[PMD]\d+|\d+[a-z]?)[.):\s-]+|(?:you (?:must|should|need to) |please )?(?:describe|explain|compare|assess|discuss|identify|evaluate|analyse|analyze|outline|include|demonstrate|provide|calculate|justify|produce|define|investigate|list|illustrate|design|use|write|present|review|apply|show|research|summarise|create)\b)", RegexOptions.IgnoreCase);
        private static readonly Regex CodeOnly = new Regex(@"^(?:[A-Z]+\.?)?[PMD]\d+[.:)]?$", RegexOptions.IgnoreCase);
        private static readonly Regex Standard = new Regex(
            @"\b(?<family>ISO(?:[\s/-]*IEC)?|BS|EN|IEC)[\s-]*(?<id>[0-9]{3,6})\b" +
            @"(?:\s*(?:,|and|&|/)\s*(?<id>[0-9]{3,6})\b)*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static IEnumerable<string> Standards(string text)
        {
            // Keep the publisher as well as the number, including lists such as ISO 9001 and 14001.
            foreach (Match reference in Standard.Matches(text))
            {
                string family = Regex.Replace(reference.Groups["family"].Value.ToUpperInvariant(), @"[\s/-]", "");
                foreach (Capture number in reference.Groups["id"].Captures)
                    yield return family + " " + number.Value;
            }
        }
        private static readonly HashSet<string> Common = new HashSet<string>(
            ("a an and are as at be by can for from has have in into is it of on or that the their this to " +
             "with will which what how your you should must need different about two three each task section " +
             "describe explain compare assess discuss identify evaluate analyse analyze outline include demonstrate " +
             "provide calculate justify produce define investigate list illustrate use write present review apply show " +
             "research summarise create following report assignment example examples using including").Split(' '));

        private sealed class Passage
        {
            internal string Location, Text;
            internal HashSet<string> Terms;
            internal string[] References;
        }

        private static IEnumerable<Passage> Read(AttachedFile file)
        {
            int number = 0, page = 0;
            bool pdf = file.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            foreach (string part in file.Text.Split('\f'))
            {
                page++;
                string code = null;
                foreach (string raw in part.Split('\n'))
                {
                    string line = raw.Trim(' ', '\t', '\r', '-', '*', '\u2022');
                    if (line.Length == 0) continue;
                    number++;
                    // Word tables often place the criterion code in its own cell.
                    if (CodeOnly.IsMatch(line)) { code = line; continue; }
                    if (code != null) { line = code + " " + line; code = null; }
                    var terms = new HashSet<string>();
                    foreach (Match m in Regex.Matches(line.ToLowerInvariant(), @"[\p{L}\d]+"))
                    {
                        string term = m.Value;
                        if (Common.Contains(term) || Regex.IsMatch(term, @"^[pmd]?\d{1,2}$")) continue;
                        terms.Add(term.Length > 4 && term.EndsWith("s") ? term.TrimEnd('s') : term);
                    }
                    yield return new Passage { Location = pdf ? "p. " + page : "paragraph " + number,
                        Text = line, Terms = terms,
                        References = Standards(line).Distinct().ToArray() };
                }
            }
        }

        private static string Evidence(Passage passage, Passage criterion)
        {
            // Include the actual matching words even near the end of a long paragraph.
            int start = passage.Text.Length;
            foreach (var word in criterion.Terms)
            {
                int at = passage.Text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                if (at >= 0) start = Math.Min(start, at);
            }
            if (start < 85 || start >= passage.Text.Length) return Clip(passage.Text, 115);
            int boundary = passage.Text.LastIndexOf(' ', start - 24);
            if (boundary < start - 45) boundary = start - 24;
            return "\u2026" + Clip(passage.Text.Substring(boundary).TrimStart(), 115);
        }

        private static string Clip(string text, int limit)
        {
            return text.Length <= limit ? text : text.Substring(0, limit).TrimEnd() + "\u2026";
        }

        internal static string Answer(AttachedFile first, AttachedFile second, string phrase, bool missingOnly = false)
        {
            if (first == null || second == null)
                return "Drop the brief first and your draft second, then say \u201cCheck my assignment\u201d.";
            var explicitSlot = Regex.Match(phrase, @"\b(?:file )?(one|1|first|two|2|second) as (?:the |my )?brief$");
            bool reverse = explicitSlot.Success ? Regex.IsMatch(explicitSlot.Groups[1].Value, "^(two|2|second)$") :
                (Regex.IsMatch(second.Name, "brief|rubric|criteria", RegexOptions.IgnoreCase) ||
                 Regex.IsMatch(first.Name, "draft", RegexOptions.IgnoreCase)) &&
                !Regex.IsMatch(first.Name, "brief|rubric|criteria", RegexOptions.IgnoreCase);
            var brief = reverse ? second : first;
            var draft = reverse ? first : second;
            if (string.IsNullOrWhiteSpace(brief.Text) || string.IsNullOrWhiteSpace(draft.Text))
                return "I need readable text in both files. Try a Word document, a text file or a readable PDF.";
            var lines = Read(brief).Where(p => p.Terms.Count > 0).ToList();
            var criteria = lines.Where(p => Instruction.IsMatch(p.Text)).ToList();
            bool inferred = criteria.Count == 0;
            if (inferred) criteria = lines.Where(p => p.Terms.Count >= 2).ToList();
            if (criteria.Count == 0) return "I couldn't find criteria in " + brief.Name + ". Try a brief with one requirement per line.";
            var paragraphs = Read(draft).Where(p => p.Terms.Count > 0).ToList();
            var report = new StringBuilder();
            int found = 0, checkedCount = 0;
            foreach (var criterion in criteria.Take(20))
            {
                checkedCount++;
                Passage best = null;
                int matches = 0;
                foreach (var p in paragraphs)
                {
                    // A copied criterion or a bare heading isn't supporting evidence.
                    if (p.Terms.Count < 3 || p.Terms.IsSubsetOf(criterion.Terms)) continue;
                    if (criterion.References.Length != 0 && !criterion.References.All(p.References.Contains)) continue;
                    int overlap = p.Terms.Count <= criterion.Terms.Count
                        ? p.Terms.Count(criterion.Terms.Contains) : criterion.Terms.Count(p.Terms.Contains);
                    if (overlap > matches) { best = p; matches = overlap; }
                }
                bool hit = best != null && matches >= Math.Min(2, criterion.Terms.Count) && matches * 2 >= criterion.Terms.Count;
                if (hit)
                {
                    found++;
                    if (missingOnly) continue;
                }
                report.Append("\n\n").Append(hit ? "Evidence" : matches == 0 ? "Not found" : "Check").Append(" \u00b7 ")
                    .Append(Clip(criterion.Text, 98)).Append(" (brief ").Append(criterion.Location).Append(")");
                if (best != null) report.Append("\nDraft ").Append(best.Location).Append(" \u2014 ").Append(Evidence(best, criterion));
            }
            string scope = (brief.Coverage != null || draft.Coverage != null ? "\nPartial coverage. " + brief.Coverage + " " + draft.Coverage : "") +
                (criteria.Count > checkedCount ? "\nShowing the first 20 of " + criteria.Count + " possible requirements." : "");
            if (missingOnly)
            {
                string summary = checkedCount == found ? "I found possible evidence for every point checked." :
                    "I couldn't link " + (checkedCount - found) + " of " + checkedCount + " points to clear evidence.";
                return summary + " Keyword matches only, no grade.\nBrief \u00b7 " + brief.Name +
                    "   Draft \u00b7 " + draft.Name + scope + report;
            }
            return "Possible evidence for " + found + " of " + checkedCount + (inferred ? " inferred points." : " criteria.") +
                (found == checkedCount ? "" : " Review " + (checkedCount - found) + " more.") + " Keyword matches only, no grade.\nBrief \u00b7 " + brief.Name +
                "   Draft \u00b7 " + draft.Name + scope + report;
        }
    }
}