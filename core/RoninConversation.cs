using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class ConversationEngine
    {
        private DateTime recentPauseUntil;
        private readonly List<Debrief> debriefs = new List<Debrief>();
        private bool debriefsAllowed;
        private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string OneLine = @"(?:(?:give me |use )?(?:just |only )?(?:a )?(?:one|1|single)[ -]line(?: (?:reply|answer|result|only|please))?|(?:reply|respond|answer|say (?:it|that)|put it|give (?:me )?(?:it|the (?:answer|result))) (?:on|in|using) (?:a )?(?:one|1|single) line(?: only)?)";

        private static string WithoutFormat(string value, out bool single)
        {
            single = false;
            if (value.Length > 4000 || value.IndexOf('\n') >= 0) return value;
            string core = Regex.Replace(value,@"\A"+ OneLine + @"[ \t]*[:,.?!-]+[ \t]*", "", Plain);
            core = Regex.Replace(core, @"(?:[\s,.:?!—-]+)(?:(?:in|on) )?" + OneLine + @"[ .?!]*\z","",Plain);
            single = core.Length > 0 && core != value;
            return single ? core.Trim() : value;
        }

        private static string FormatLine(string answer)
        {
            return Regex.Replace(answer.Trim(),@"[ \t]*[\r\n\u2028\u2029]+[ \t]*"," ");
        }

        private static bool NeedsPause(string phrase)
        {
            if (phrase.Length<=260 && Regex.IsMatch(phrase,
                @"\Ai(?:'ve| have) been (?:working|studying|coding|revising|at (?:this|my) [a-z -]{1,40})(?: (?:on|for|at) [a-z0-9 ,-]{1,70})? (?:without (?:taking )?a break|non[ -]?stop)(?:[.?, ]+(?:should|shall|can) i (?:push on|keep going|carry on|take a break))?\z",Plain))
                return true;
            return Regex.IsMatch(phrase,@"\A(?:(?:i(?:'m| am| feel)(?: so| really| still)? (?:knackered|burnt out|exhausted|overwhelmed|stuck|frustrated|tired|fed up|stressed)(?: (?:on|with|by) .{1,100})?|i (?:need a breather|could use a break)|this is driving me mad)(?: again)?)\z", Plain);
        }

        internal void UsedPause()
        {
            lock (gate) recentPauseUntil=utcNow().AddMinutes(12);
        }

        private string SteadyReply(string phrase)
        {
            string q = phrase.Replace('’','\'');
            if (q.Length>500) return null;
            if (NeedsPause(q))
            {
                lock (gate)
                    if (recentPauseUntil > utcNow()) return "I’m here, sir.";
                if (q.Contains("without a break") || q.Contains("without taking a break") || q.Contains("non-stop") || q.Contains("nonstop") || q.Contains("non stop"))
                    return "Jot down the next step, sir. Take a short break, then start with that one step.";
                if (q.Contains("knackered") || q.Contains("breather") || q.Contains("break"))
                    return "Put the kettle on, sir. Say “take a five-minute break” and I’ll mind the clock.";
                if (q.Contains("exhausted") || q.Contains("burnt out") || q.Contains("tired"))
                    return "Leave yourself one line on where to pick up, sir. The rest can wait.";
                return "Take a breath, sir. What was the last thing that worked?";
            }
            lock (gate)
            {
                if (utcNow() < copyAdviceUntil)
                {
                    if (DialogueGuidance.PressingForAgreement(q)) return DefendCopy;
                    if (Regex.IsMatch(q,@"\b(?:backup|backed (?:it )?up|second copy|another copy|spare copy|two copies|duplicate)\b"))
                    {
                        if (Regex.IsMatch(q,@"\b(?:no|not|never|don't|hasn't|haven't|hadn't|didn't|can't|couldn't|won't|would|might|if|without|failed|missing|broken|corrupt|lost)\b"))
                            return DefendCopy;
                        bool checkedCopy=Regex.IsMatch(q,@"\b(?:checked|verified|tested|reopened|opens fine|plays back|opens correctly)\b");
                        if (checkedCopy || Regex.IsMatch(q,@"\b(?:have|made|created|saved|backed|got|there's|there is|now have)\b"))
                            return checkedCopy ?
                                "A verified second copy changes that, sir. Edit the working copy and keep the backup intact." :
                                "A backup changes the risk, sir. Reopen it first to check the contents, then edit the working copy.";
                    }
                }
            }
            if (Regex.IsMatch(q,@"\A(?:i (?:plan to |intend to |will )?(?:keep|store|save|have)|i'm (?:keeping|saving|storing)|(?:should|can) i (?:keep|save|store)) (?:(?:both|two|all) )?(?:(?:my|the) )?(?:backups|backup copies|copies of (?:my|the) backup) on (?:one|a single|the same) (?:hard )?(?:disk|drive|ssd)(?:[.?, ]+(?:what's the catch|is (?:that|this) (?:enough|safe|wise|a good idea)|good idea|any problems))?\z",Plain))
                return "If that drive fails, you could lose every copy on it. Keep a copy on a separate device and check you can restore it.";
            if (Regex.IsMatch(q,@"\A(?:is (?:it|this|that) (?:reliable|a trend|proof)(?: now)?|can i trust (?:it|this|that)|does that prove .{1,36})[?,. ]+(?:after |from |based on )?(?:just )?(?:one|1|a single) (?:test|result|reading|run|pass)\z") ||
                Regex.IsMatch(q,@"\A(?:it|the test|my build|the build) (?:passed|worked|ran)(?: just)? (?:once|one time)[,. ?-]+(?:is |does |so |can |surely |that ).{0,80}(?:reliable|proved|proof|stable|trust it|trend|safe|right|fixed|fixed it)(?: now)?\z"))
                return "It passed once. Repeat it from a cold start before calling it reliable.";
            if (q.Length<210 && Regex.IsMatch(q,@"\A(?:(?:my|this|the) )?(?:laptop|computer|pc|machine) (?:keeps? (?:freezing|hanging|slowing down|stuttering)|freezes|slows down|hangs|stutters) (?:when(?:ever)? i (?:open|load|use|launch)|while (?:opening|loading|running)|whilst (?:opening|loading|running)) [a-z0-9+ \-]{1,65}(?:[.?, ]+(?:where (?:do|should) i start|how (?:do|can) i (?:check|fix|diagnose|test)(?: it| this| why)?|why|what (?:can|should) i (?:do|check)(?: first)?))?\z",Plain))
                return "Keep Task Manager open during the slowdown. Does CPU, memory or disk usage spike first?";
            if (Regex.IsMatch(q,@"\A(?:why (?:is|has) (?:my |this |the )?(?:computer|pc|laptop) (?:so |been |running )?(?:slow|laggy|freezing|stuttering)|(?:my |this |the )?(?:pc|laptop|computer) (?:is |keeps )?(?:slow|freezing|lagging)(?:,? (?:why|what's wrong|is it .+))?)\z"))
                return "I haven’t measured the slowdown. Check CPU and memory in Task Manager whilst it’s happening.";
            if (Regex.IsMatch(q,@"\A(?:i (?:saw|got|measured|recorded)|(?:my )?(?:cpu|gpu|memory|ram)(?: usage)? (?:was|hit|is|reads?)) (?:a (?:reading|value) of )?\d{1,3}(?:\.\d+)?(?:%| per ?cent| (?:gb|gib))?(?: once)?[., ?]+(?:is (?:that|this|it) (?:a )?trend|what's the trend|is it getting worse|is that the cause)\z"))
                return "That’s one reported reading. Take a second under the same load before inferring a trend or cause.";
            if (Regex.IsMatch(q,@"\A(?:help (?:me )?(?:organise|organize|tidy|sort out) (?:this|my) (?:messy )?|(?:this|my) (?:messy )?)(?:error log|log|report)(?: is a mess| is messy)?(?:[., ]+(?:please )?help me (?:organise|organize|tidy|sort) (?:it|this|it out))?\z"))
                return q.Contains("log") ? "Start with the first error, the step that caused it and what changed. Paste that section and I’ll help isolate the blocker." :
                    "Use four headings. Aim, method, results and next steps. Paste a section if you’d like me to tidy it.";
            return null;
        }

        private sealed class Debrief
        {
            internal DateTime Time;
            internal string[] Keys;
            internal long Id;
        }

        // Selection is local to already delivered reminders. This does not poll
        // a calendar, start a timer, store a transcript or emit a notification.
        internal void AllowDebriefs(bool enabled)
        {
            lock (gate)
            {
                debriefsAllowed=enabled;
                if (!enabled) debriefs.Clear();
            }
        }

        private static readonly Regex SkipWord = new Regex(@"\A(?:today|yesterday|this|morning|afternoon|evening|night|back|from|with|about|your|have|just|that|been|they|there|home|over|after|before|when|time|into|take|taking|went|need|will|call|meet|remember|remind|meeting|appointment|their|event|trip|through|finished|done|work|visit|came|return|returned|long|what|again)\z",Plain);

        private static string[] Keywords(string value)
        {
            return Regex.Matches(value.ToLowerInvariant(),@"\b\p{L}{3,28}\b").Cast<Match>().Select(m=>m.Value)
                .Where(v=>!SkipWord.IsMatch(v)).Distinct().Take(12).ToArray();
        }

        internal void CalendarDelivered(ScheduledItem item)
        {
            if (item==null || item.Timer || string.IsNullOrWhiteSpace(item.Message)) return;
            var due=item.DueUtc.ToLocalTime();
            var now=utcNow().ToLocalTime();
            if (due.Date!=now.Date || due>now ||
                Regex.IsMatch(item.Message,@"[\\/@]|\b(?:bank|card|password|pin|secret|private|medical|doctor|hospital|therapy|medication|diagnosis|lawyer|legal|account|tax|debt|funeral|prescription|surgery)\b",Plain)) return;
            var words=Keywords(item.Message);
            if (words.Length == 0) return;
            lock (gate)
            {
                if (!debriefsAllowed) return;
                debriefs.RemoveAll(d=>d.Time.Date!=now.Date);
                if (debriefs.Count>=24 || debriefs.Any(d=>d.Id==item.Id)) return;
                debriefs.Add(new Debrief { Id=item.Id, Time=due, Keys=words });
            }
        }

        private string RelevantDebrief(string phrase)
        {
            if (phrase.Length>155) return null;
            var q=phrase.Replace('’','\'');
            if (!Regex.IsMatch(q,@"\A(?:i(?:'m| am| got| came| have| just)?(?: just)? (?:back|returned|finished|done|been|went|was|had)|i've (?:just )?(?:been|finished|returned|had)|back from)\b") ||
                Regex.IsMatch(q,@"\b(?:cancelled|postponed|tomorrow|yesterday|last|failed|passed|awful|amazing|horrible|great|badly|well|never|not|didn't|couldn't|unfortunately|sorry|worried|upset|angry|sad|start|stop|please|set|make|remind|open|close)\b|[?;]")) return null;
            var now=utcNow().ToLocalTime();
            lock (gate)
            {
                if (!debriefsAllowed || debriefs.Count==0) return null;
                var keys=Keywords(q);
                var candidates=debriefs.Where(d=>d.Time.Date==now.Date && d.Time.AddMinutes(5)<=now && d.Keys.Intersect(keys).Any()).ToArray();
                if (candidates.Length!=1) return null;
                var picked=candidates[0];
                debriefs.Remove(picked);
                var day=picked.Time.Hour<12?"this morning":picked.Time.Hour<18?"this afternoon":"this evening";
                var subject=Regex.Match(q,@"\b(?:the |my )?([a-z]{3,20}(?: [a-z]{3,20})? (?:sale|match|exam|class|demo|interview|presentation|meeting|test))\b");
                if (subject.Success && Keywords(subject.Groups[1].Value).All(k=>picked.Keys.Contains(k)))
                    return "How did the "+subject.Groups[1].Value+" go "+day+"?";
                return "How did it go " + day + "?";
            }
        }
    }
}
