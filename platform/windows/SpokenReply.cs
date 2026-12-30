using System;
using System.Text;

namespace Hermes.Platform
{
    internal static class SpokenReply
    {
        private static readonly string[] Abbreviations =
        {
            "mr.", "mrs.", "ms.", "dr.", "prof.", "st.", "vs.", "approx.", "e.g.", "i.e.", "a.m.", "p.m."
        };

        // Keep titles, decimals and abbreviations together. Wait for enough of a streaming reply
        // that a short opening such as "Certainly, sir." does not become a separate clip.
        internal static int Boundary(StringBuilder text, int minimum, int maximum)
        {
            int length = Math.Min(text.Length, maximum);
            int wordEnd = 0, clauseEnd = 0;
            for (int index = 0; index < length; index++)
            {
                char current = text[index];
                if (char.IsWhiteSpace(current)) wordEnd = index + 1;
                if (index < minimum) continue;
                if (current == '\n') return index + 1;
                // Only fall back to a clause once a full clip is available.
                // Keep thousands separators and compact lists intact.
                if (index >= maximum * 3 / 5 && index + 1 < text.Length &&
                    (current == ',' || current == ';' || current == '—') && char.IsWhiteSpace(text[index + 1]))
                    clauseEnd = index + 1;
                if (current != '.' && current != '!' && current != '?' && current != '…') continue;
                if (current == '.' && IsAbbreviation(text, index)) continue;
                int next = index + 1;
                while (next < length && (IsCloser(text[next]) || IsTerminal(text[next]))) next++;
                if (next < text.Length && char.IsWhiteSpace(text[next])) return next;
            }
            if (text.Length < maximum) return 0;
            if (clauseEnd != 0) return clauseEnd;
            if (wordEnd >= 30) return wordEnd;
            return char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
        }

        private static bool IsAbbreviation(StringBuilder text, int period)
        {
            foreach (var abbreviation in Abbreviations)
            {
                int start = period - abbreviation.Length + 1;
                if (start < 0 || (start > 0 && char.IsLetterOrDigit(text[start - 1]))) continue;
                int match = 0;
                while (match < abbreviation.Length &&
                    char.ToLowerInvariant(text[start + match]) == abbreviation[match])
                    match++;
                if (match == abbreviation.Length) return true;
            }
            return false;
        }

        // Retain only a sentence fragment whose start may have played before a
        // clip boundary. A completed clip is the only confirmed playback unit.
        internal static string UnfinishedSentence(string previous, string completed)
        {
            var line = new StringBuilder(string.IsNullOrWhiteSpace(previous) ? completed : previous + " " + completed);
            int tail = 0;
            for (int i = 0; i < line.Length; ++i)
            {
                char c = line[i];
                if (c == '\n') { tail = i + 1; continue; }
                if (!IsTerminal(c) || (c == '.' && IsAbbreviation(line, i))) continue;
                int next = i + 1;
                while (next < line.Length && (IsCloser(line[next]) || IsTerminal(line[next]))) next++;
                if (next == line.Length || char.IsWhiteSpace(line[next]))
                {
                    tail = next;
                    i = next - 1;
                }
            }
            return line.ToString(tail, line.Length - tail).Trim();
        }

        private static bool IsCloser(char value)
        {
            return value == '"' || value == '\'' || value == '”' || value == '’' || value == ')' || value == ']';
        }

        private static bool IsTerminal(char value)
        {
            return value == '.' || value == '!' || value == '?' || value == '…';
        }
    }
}
