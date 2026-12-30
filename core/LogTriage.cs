using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Untrusted input stays in the review window. Only fixed labels and line
    // numbers are retained in findings. Never pass a log to a model or shell.
    internal sealed class LogTriage
    {
        internal const int Limit = 512 * 1024;
        private sealed class Rule
        {
            internal readonly Regex Pattern;
            internal readonly string Label, Fix;
            internal Rule(string pattern, string label, string fix)
            {
                Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                Label = label;
                Fix = fix;
            }
        }

        // Specific causes outrank generic "build failed" wrappers.
        private static readonly Rule[] Rules = {
            new Rule(@"\b(?:no space left|disk (?:is )?full|ENOSPC)\b", "Storage exhausted",
                "Check free space on the build volume, including the temporary directory. Move a disposable build to a volume with room and retry."),
            new Rule(@"\b(?:access (?:is )?denied|permission denied|EACCES|unauthori[sz]edaccessexception)\b", "Access denied",
                "Check which account needs access to the named resource. Test with a writable project copy before changing permissions."),
            new Rule(@"\b(?:modulenotfounderror|no module named|missing (?:dependency|dependencies|module|package)|cannot find (?:module|package)|could not load file or assembly|dllnotfoundexception|CS0246|NU1101)\b", "Missing dependency",
                "Compare the missing name with the project manifest. Check the active environment, restore only declared dependencies from trusted sources, then retry the import or build."),
            new Rule(@"\b(?:no such file|filenotfound(?:exception|error)|ENOENT|file not found|cannot find the (?:file|path))\b", "File or path missing",
                "Check the path relative to the working directory. Retry with a verified copy of the expected input."),
            new Rule(@"\b(?:syntaxerror|syntax error|unexpected token|invalid syntax|CS1002|CS1513)\b", "Invalid syntax",
                "Check the marked token and the preceding line for an unmatched delimiter. Parse a copy before rebuilding."),
            new Rule(@"\b(?:out of memory|outofmemoryexception|memoryerror|heap limit)\b", "Memory exhausted",
                "Retry with one small sample and one worker. Compare peak memory before restoring the full batch."),
            new Rule(@"\b(?:connection refused|econnrefused|timed out|timeout(?:error|exception)|etimedout)\b", "Connection or deadline failure",
                "Verify the intended endpoint and whether the service is running. Try a small read-only request before changing timeouts."),
            new Rule(@"\b(?:blocked by|blocked on|blocker|action required|awaiting approval)\b", "Unresolved prerequisite",
                "Identify the outstanding prerequisite on the marked line. Confirm who can clear it before restarting dependent work."),
            new Rule(@"\b(?:fatal|error|failed|exception|[a-z]+exception|[a-z]+error)\b", "Failure reported",
                "Isolate the first failing operation. Reproduce it with one minimal input and capture the first specific error.")
        };
        private readonly int[] hits = new int[Rules.Length];
        private readonly int[] first = new int[Rules.Length];
        private int lines, primary = -1;
        internal int Line { get { return primary < 0 ? 0 : first[primary]; } }
        internal string Draft { get { return primary < 0 ? "Which result did you expect, and what happened instead?" : Rules[primary].Fix; } }

        internal LogTriage(string text, CancellationToken token = default(CancellationToken))
        {
            if (text == null || text.Length > Limit) throw new ArgumentException("Paste up to 524,288 characters.");
            using (var reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    token.ThrowIfCancellationRequested();
                    lines++;
                    if (String.IsNullOrWhiteSpace(line) || Regex.IsMatch(line, @"\A\s*(?:0 errors?|no errors?|errors?: 0|no failures?)\b", RegexOptions.IgnoreCase)) continue;
                    line = Regex.Replace(line, @"\b(?:(?:0|no) (?:failed|errors?|failures?)|(?:failed|errors?|failures?)[:=] *0)\b", "",RegexOptions.IgnoreCase);
                    for (int i = 0; i < Rules.Length; i++)
                    {
                        if (!Rules[i].Pattern.IsMatch(line)) continue;
                        if (++hits[i] == 1) first[i] = lines;
                        if (primary < 0 || primary == Rules.Length - 1 && i < primary) primary = i;
                        break;
                    }
                }
            }
        }

        internal string Summary
        {
            get
            {
                if (primary < 0) return "No clear blocker in " + lines + " lines. " + Draft;
                return Rules[primary].Label + " on line " + Line + ". " +
                    (lines > 1 ? "Set aside the other " + (lines-1) + (lines == 2 ? " line" : " lines") + " for now. " : "") +
                    "Would you like a draft fix or the breakdown?";
            }
        }

        internal string Breakdown()
        {
            var report = new StringBuilder();
            int remaining = lines;
            for (int i = 0; i < Rules.Length; i++)
            {
                if (hits[i] == 0) continue;
                report.AppendLine(Rules[i].Label + " · " + hits[i] + " · first on line " + first[i]);
                remaining -= hits[i];
            }
            return report.Append("Other lines · " + remaining).ToString();
        }
    }
}
