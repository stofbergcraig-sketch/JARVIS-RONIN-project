using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Core
{
    internal enum RequestKind { Read, Maths, Compare, Play }
    internal sealed class RequestPart
    {
        internal readonly CommandRequest Request;
        internal readonly RequestKind Kind;
        internal readonly int Stage;
        internal readonly TurnResult Calculation;

        private RequestPart(string text, int stage, CommandSource source, RequestKind kind)
        {
            Stage = stage;
            Kind = kind;
            Request = new CommandRequest(Guid.NewGuid(), source, CommandScope.LocalSystem, text, CultureInfo.GetCultureInfo("en-GB"));
            if (kind == RequestKind.Maths) Calculation = Calculator.TryCalculate(Request, text, null);
        }

        // Keep direct commands and grouped checks in sync. Incomplete requests
        // such as "compare the" must not qualify a later step for execution.
        private static readonly Regex CompareFiles = new Regex(
            @"\A(?:compare (?:(?:these|those|both|them|all|(?:these|the|all) (?:two|three|four|3|4))|(?:(?:these|those|the|both|all)(?: (?:two|three|four|3|4))? )?(?:files|attachments|documents|images|pictures)|file one and file two|file 1 and file 2)" +
            @"|what changed between these(?: files)?|what are the differences between these files)\z",
            RegexOptions.CultureInvariant);

        internal static bool ComparesAttachments(string phrase)
        {
            return CompareFiles.IsMatch(IntentRouter.WithoutClosingPlease(phrase));
        }

        internal static RequestPart Parse(string segment, int stage, CommandSource source)
        {
            var text = segment.Trim().TrimEnd('.', '?', '!').ToLowerInvariant();
            if (ComparesAttachments(text))
                return new RequestPart(text, stage, source, RequestKind.Compare);
            if (text == "play music" || text == "resume music")
                return new RequestPart(text, stage, source, RequestKind.Play);
            if (Regex.IsMatch(text, @"^check (?:today|tomorrow|(?:mon|tues|wednes|thurs|fri|satur|sun)day)$"))
                text = "check my calendar for " + text.Substring(6);
            if (Regex.IsMatch(text, @"^(?:calculate|compute|what is|work out) [0-9+*/(). %x-]+$"))
            {
                var maths = new RequestPart(text, stage, source, RequestKind.Maths);
                return maths.Calculation == null ? null : maths;
            }
            var read = new RequestPart(text, stage, source, RequestKind.Read);
            var proposal = IntentRouter.Route(read.Request);
            if (proposal == null) return null;
            if (proposal.ToolId == SkillRegistry.Memory.Id) return read;
            var skill = LocalTools.Find(proposal.ToolId);
            if (skill == null || !skill.ValidArguments(proposal)) return null;
            switch (skill.Permission)
            {
                case Capability.Clock: case Capability.Schedule: case Capability.ReadPhysicalMemory:
                case Capability.Cpu: case Capability.Gpu: case Capability.VolumeRead: return read;
                default: return null;
            }
        }
    }

    // Only explicit, fully recognised clauses enter this path. A "then" joins
    // the preceding group. No generated text is ever parsed as a new command.
    internal static class ExplicitRequests
    {
        private static readonly Regex Separator = new Regex(
            @"(?:\s*[,;]?\s+(?:and\s+)?(?<after>then)\s+|(?:\s*;\s*|\s*,\s*(?:and\s+)?|\s+and\s+)(?=(?:check|compare|calculate|compute|work out|play music|resume music|what time|what is|list|show|tell me)\b))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static RequestPart[] Parse(string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice || String.IsNullOrWhiteSpace(text) ||
                text.Length > CommandRequest.MaxTextLength || text.Any(Char.IsControl)) return null;
            text = IntentRouter.CommandText(text).Trim();
            var parts = new List<RequestPart>();
            int stage = 0, start = 0;
            foreach (Match match in Separator.Matches(text))
            {
                if (!match.Groups["after"].Success && String.IsNullOrWhiteSpace(match.Value)) continue;
                var part = RequestPart.Parse(text.Substring(start, match.Index - start), stage, source);
                if (part == null) return null;
                parts.Add(part);
                if (parts.Count >= 4) return new RequestPart[0];
                if (match.Groups["after"].Success) stage++;
                start = match.Index + match.Length;
            }
            if (parts.Count == 0) return null;
            var final = RequestPart.Parse(text.Substring(start), stage, source);
            if (final == null) return new RequestPart[0];
            parts.Add(final);
            if (parts.Count(p => p.Kind == RequestKind.Compare) > 1 ||
                parts.Count(p => p.Kind == RequestKind.Play) > 1) return new RequestPart[0];
            return parts.ToArray();
        }

        internal static async Task<bool> Run(RequestPart[] requests, Func<RequestPart, Task<bool>> dispatch, CancellationToken token)
        {
            foreach (var stage in requests.GroupBy(part => part.Stage))
            {
                token.ThrowIfCancellationRequested();
                var results = await Task.WhenAll(stage.Select(part => dispatch(part)));
                token.ThrowIfCancellationRequested();
                if (results.Any(ok => !ok)) return false;
            }
            return true;
        }
    }
}
