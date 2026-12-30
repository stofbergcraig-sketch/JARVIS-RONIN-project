using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal enum CommandSource { Desktop, Other, Voice }
    internal enum CommandScope { LocalSystem, Other }
    internal enum TurnState { Routing, Executing, Complete, Denied, Unsupported, Unavailable, Stopped, TimedOut, Busy, Thinking, NeedsApproval }

    internal sealed class CommandRequest
    {
        internal const int MaxTextLength = 240;
        internal readonly Guid Id;
        internal readonly CommandSource Source;
        internal readonly CommandScope Scope;
        internal readonly string Text;
        internal readonly CultureInfo Locale;
        internal readonly LaunchConsent Consent;
        internal readonly string ReviewedApp;
        // An explicit one-time visit. The full address stays out of chat and the command log.
        internal readonly string BraveAddress;

        internal CommandRequest(Guid id, CommandSource source, CommandScope scope, string text, CultureInfo locale,
            LaunchConsent consent = null, string reviewedApp = null, string braveAddress = null)
        {
            Id = id;
            Source = source;
            Scope = scope;
            Text = source == CommandSource.Voice ? SpokenAddress.ForCommand(text) : text;
            Locale = locale;
            Consent = consent;
            ReviewedApp = reviewedApp;
            BraveAddress = braveAddress;
        }
    }

    internal sealed class ToolProposal
    {
        internal readonly Guid TaskId;
        internal readonly string ToolId;
        internal readonly ReadOnlyDictionary<string, object> Arguments;

        internal ToolProposal(Guid taskId, string toolId, IDictionary<string, object> arguments)
        {
            TaskId = taskId;
            ToolId = toolId;
            if (arguments != null)
                Arguments = new ReadOnlyDictionary<string, object>(new Dictionary<string, object>(arguments, StringComparer.Ordinal));
        }
    }

    internal sealed class TurnResult
    {
        internal readonly Guid TaskId;
        internal readonly TurnState State;
        internal readonly string Message;
        internal readonly MemoryReading Reading;
        internal readonly bool MemoryEligible;
        internal readonly bool ProviderContext;
        internal readonly bool VisualContext;
        internal readonly ProviderReply ProviderDetails;
        internal readonly decimal? Number;
        internal readonly Quantity Quantity;
        internal readonly string PendingForceValue;
        internal readonly ScheduledItem Scheduled;
        internal readonly LaunchCandidate Launch;
        internal readonly bool OfferHandoff;
        internal readonly Capability? CompletedAction;

        internal TurnResult(Guid id, TurnState state, string message, MemoryReading reading = null,
            bool memoryEligible = false, decimal? number = null, ScheduledItem scheduled = null, bool providerContext = false,
            ProviderReply providerDetails = null, LaunchCandidate launch = null, bool offerHandoff = false,
            Capability? completedAction = null, bool visualContext = false, Quantity quantity = null, string pendingForceValue = null)
        {
            TaskId = id;
            State = state;
            Message = message;
            Reading = reading;
            MemoryEligible = memoryEligible;
            ProviderContext = providerContext;
            VisualContext = visualContext;
            ProviderDetails = providerDetails;
            Number = number;
            Quantity = quantity;
            PendingForceValue = pendingForceValue;
            Scheduled = scheduled;
            Launch = launch;
            OfferHandoff = offerHandoff;
            CompletedAction = state == TurnState.Complete ? completedAction : null;
        }
    }

    internal static class SpokenAddress
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        // Only the canonical address is special. Quoted names and ordinary
        // vocabulary are not relabelled as an assistant or a command.
        private const string Name = RoninIdentity.Key;
        private const string SpokenName = @"(?:hey[,!.]?\s+)?" + Name;
        private static readonly Regex Alone = new Regex(@"\A\s*(?<first>" + SpokenName +
            @")(?:[\s,.!?]+" + SpokenName + @"){0,2}(?<end>[?!.]*)\s*\z", Options);
        private static readonly Regex Prefix = new Regex(
            @"\A\s*(?<first>" + SpokenName + @")(?:[,?!.]+\s+" + SpokenName + @"){0,2}" +
            @"(?:,\s*|[,?!.]+\s+|\s+(?=(?:please|open|close|start|set|cancel|play|pause|show|" +
            @"(?:add|create) (?:a )?reminder|(?:add|create|schedule|book) (?:an )?appointment|minimi[sz]e all my apps|" +
            @"(?:ram|memory|cpu|gpu|vram) usage|mute|unmute|reduce|change|" +
            @"actually|and,? (?:today|tomorrow|tonight|this|next|in|to|on|for|what|how|monday|tuesday|wednesday|thursday|friday|saturday|sunday)|" +
            @"switch|settings|voice settings|assistant settings|(?:\d+|one|two|three|four|five|six|seven|eight|nine|ten) (?:fun )?facts?|(?:eme|gimme|imme)\d+|wake up|daddy|suit up|stand down|avengers|mission briefing|house party|time to impact|systems report|check|turn|enter|list|read|take|tell|give|whats?|when|where|which|why|who|how|can|could|would|do|have|is|i|" +
            @"another joke|bye|cheer me up|forget it|good job|good night|goodbye|got|hear me|introduce yourself|never mind|" +
            @"nice work|see you later|spell|surprise me|that['’]s brilliant|well done|you['’]re welcome|" +
            @"feeling|remind|prepare|brief|recommend|compare|explain|make|find|describe|did|does|will|are you|are there|are orcas|are killer whales|" +
            @"clear|restore|lower|raise|increase|decrease|lock|go|say|repeat|thank|stop|help|sing|name|summari[sz]e)\b))(?=\w)", Options);
        private static readonly Regex Vocative = new Regex(@",\s*" + Name + @"(?=[?!.]*\s*\z)", Options);
        private static readonly Regex SignOff = new Regex(
            @"\A(thanks|thank you|how are you|are you there|can you hear me|what time is it|good (?:morning|evening|afternoon))\s+" +
            Name + @"(?=[?!.]*\s*\z)", Options);
        // A captured voice turn can fuse the verb with a number ("Eme5 fax").
        // Only repair a full request for facts, not a name, path or reminder.
        private static readonly Regex FactRequest = new Regex(
            @"\A(?<verb>(?:give|tell|show|teach) me |(?:gimme|giveme|eme|imme|geeme)\s*)" +
            @"(?<count>10|[1-9]|one|two|three|four|five|six|seven|eight|nine|ten)\s*(?<kind>(?:(?:fun|interesting|quick) )?)" +
            @"(?:facts?|fax|facks|faxes) (?<about>about|on) (?=[\p{L}][\p{L} '\-]{0,85}[.?!]*\z)", Options);
        // Restrict geographic homophones to complete read-only voice questions.
        // An action, a reminder title, a quote or literal typed text never enters this path.
        private static readonly Regex MisheardCapital = new Regex(
            @"\Awhat(?:['’]s| is) the (?:cap to|cup to live|cops of|capitol of|capital off) (?:the )?(?<place>[\p{L}][\p{L} '\-]{1,45})(?<end>[.?!]*)\z", Options);
        private static readonly Regex MisheardHome = new Regex(
            @"\Awake up[, ]+(?:dad is home|delhi zone|daddy['\u2019]?s (?:own|zone)|let it sound)(?:[.!?, ]+wake up[, ]+let it sound)?[.?!]*\z", Options);
        private static readonly Regex OrcaQuestion = new Regex(
            @"\A(?<lead>(?:please )?(?:(?:give|tell|show|teach) me (?:\w+ ){0,5}(?:about|on)|" +
            @"(?:do you know|what do you know|can you tell me|facts) about|(?:what|where|why|how|when) (?:are|is|do|does|can|did)|" +
            @"what['’]s|how many|how (?:big|long|fast|heavy|smart|old|dangerous|large|intelligent) (?:is|are|do|does|can)|are|is|describe|explain) (?:an? |the )?)" +
            @"(?:h?or[ck]a+h?|h?(?:au|aw)[ck](?:er|ah?)|or[ck]er|hoker|aucu)(?<plural>s|z)?(?=[.?!]*\s*\z| (?:are|eat|live|swim|hunt|sleep|in|grow|breathe|kill|named|endangered|dangerous|mammals?|whales?|dolphins?|please)\b)", Options);
        private static readonly Regex BareOrca = new Regex(@"\A(?:h[oa]r[ck]ah?|or[ck]ah|orka)(s?)(?=[.?!]*\z)", Options);
        private static readonly Regex OrcaDiet = new Regex(
            @"\A(what do )(?:orca seat|all casete)(?=[.?!]*\z)", Options);
        private static readonly Regex WordBoundaryRepair = new Regex(
            @"\A(open|close)(Netflix|Notepad|Calculator|Teams|Steam)(?=[.?!]*\z)", Options);
        private static readonly Regex MissingApostrophe = new Regex(
            @"\Awhats (?=(?:on|in|my|the|your|an?|for|happening|playing|next)\b)", Options);
        private static readonly Regex ShapeQuestion = new Regex(
            @"\A(how many )sites( does (?:a|an) (?:triangle|square|rectangle|pentagon|hexagon|heptagon|octagon|nonagon|decagon|polygon) have[?.!]*)\z", Options);
        // Whole utterances only. Never do substring replacements in a note,
        // file path, search, reminder or longer sentence.
        private static readonly Dictionary<string,string> ShortPhrases = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            {"switch tours", "Switch to Aura"},
            {"switch to ora", "Switch to Aura"},
            {"play tune", "Play a tune"},
            {"hangong", "Hang on"},
            {"restock dream mode", "Restart dream mode"},
            {"arkula whales dolphins", "Are killer whales dolphins"},
            {"recommend rapplight kanye", "Recommend rap like Kanye"},
            {"orcas dolphins", "Are orcas dolphins"},
            {"orcas, dolphins", "Are orcas dolphins"},
            {"i will cast dolphins", "Are orcas dolphins"},
            {"tell me about octorpaces", "Tell me about octopuses"},
            {"what are octorpaces", "What are octopuses"},
            {"movie modoth", "Movie mode off"},
            {"movie mod off", "Movie mode off"},
            {"movie mod on", "Movie mode on"},
            {"chimmy up", "Cheer me up"},
            {"check me up", "Cheer me up"},
            {"give me your tongue twister", "Give me a tongue twister"},
            {"how do noise-canceling headphones work", "How do noise cancelling headphones work"},
            {"how do noise-cancelling headphones work", "How do noise cancelling headphones work"},
            {"what does deja vu mean", "What does déjà vu mean"},
            {"what does stage r vumine", "What does déjà vu mean"},
            {"what is a light here", "What is a light year"},
            {"well do you live", "Where do you live"},
            {"wider salt meltyce", "Why does salt melt ice"},
            {"wider sold meltais", "Why does salt melt ice"},
            {"what does o-late mean", "What does OLED mean"},
            {"what is local arey", "What is local AI"},
            {"what is your favorite film", "What is your favourite film"},
            {"what is your favorite song", "What is your favourite song"},
            {"tell me your favorite color", "Tell me your favourite colour"},
            {"what makes spread rise", "What makes bread rise"},
            {"why do cats per", "Why do cats purr"},
            {"why do dogs whack their tails", "Why do dogs wag their tails"},
            {"what is a pikesle", "What is a pixel"},
            {"what is a pikesaw", "What is a pixel"},
            {"what is all-unit eclipse", "What is a lunar eclipse"},
            {"what is all-unit clips", "What is a lunar eclipse"},
            {"tell me a dat joke", "Tell me a dad joke"},
            {"tell me a dot joke", "Tell me a dad joke"},
            {"open music and moves", "Open Music and movies"}
        };

        private static string Greeting(Match match)
        {
            return match.Groups["first"].Value.StartsWith("hey", StringComparison.OrdinalIgnoreCase) ?
                RoninIdentity.FullWake : RoninIdentity.Spoken;
        }

        internal static string Correct(string text, bool stripAddress = false)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength) return text;
            var name = Alone.Match(text);
            if (name.Success) return Greeting(name) + name.Groups["end"].Value;
            string result = Prefix.Replace(text, m => Greeting(m) + ", ");
            // A final name in a reminder can be part of a list. Keep it through
            // both the caption pass and the subsequent command normalisation.
            if (Vocative.IsMatch(result) && !LocalIntents.IsScheduleRequest(IntentRouter.CommandText(result)))
                result = Vocative.Replace(result, stripAddress ? "" : ", " + RoninIdentity.Spoken);
            return SignOff.Replace(result, "$1 " + RoninIdentity.Spoken);
        }

        internal static string ForCommand(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength) return text;
            string addressed = Correct(text, true);
            const string full = RoninIdentity.FullWake + ", ", shortName = RoninIdentity.Spoken + ", ";
            int start = addressed.StartsWith(full, StringComparison.Ordinal) ? full.Length :
                addressed.StartsWith(shortName, StringComparison.Ordinal) ? shortName.Length : 0;
            string command = MissingApostrophe.Replace(addressed.Substring(start), "what's ");
            var capital = MisheardCapital.Match(command);
            if (capital.Success)
            {
                string place = capital.Groups["place"].Value;
                if (place.Equals("wittily",StringComparison.OrdinalIgnoreCase)) place = "Italy";
                if (Atlas.CapitalAnswer(place) != null)
                    return addressed.Substring(0, start) + "What is the capital of " + place + capital.Groups["end"].Value;
            }
            if (MisheardHome.IsMatch(command)) command = "Wake up, Daddy's home.";
            command = FactRequest.Replace(command, m => {
                string verb = m.Groups["verb"].Value;
                if (!verb.EndsWith(" me ", StringComparison.OrdinalIgnoreCase)) verb = "Give me ";
                string number = m.Groups["count"].Value;
                return verb + number + " " + m.Groups["kind"].Value +
                    (number == "1" || number.Equals("one",StringComparison.OrdinalIgnoreCase) ? "fact " : "facts ") +
                    m.Groups["about"].Value + " ";
            });
            string key = command.TrimEnd('.', '!', '?', ' ');
            string replacement;
            if (ShortPhrases.TryGetValue(key, out replacement))
                return addressed.Substring(0, start) + replacement + command.Substring(key.Length);
            command = BareOrca.Replace(command, "orca$1");
            command = OrcaDiet.Replace(command, "$1orcas eat");
            command = ShapeQuestion.Replace(command, "$1sides$2");
            command = OrcaQuestion.Replace(command, m =>
                m.Groups["lead"].Value + (m.Groups["plural"].Success ? "orcas" : "orca"));
            // Restore the missing space only for a complete, known app command.
            command = WordBoundaryRepair.Replace(command, "$1 $2");
            // Only the complete spoken demonstration request can mean CAD.
            // Ordinary questions about cats, drafts and searches stay verbatim.
            command = Regex.Replace(command,
                @"\A((?:give|show) me a )cat(?= demo (?:of|with) (?:the |a |an )?(?:gear|bearing|pulley|wheel|spool|yo-yo|torch|camera lens|motor|speaker|drinks can)[.?!]*\z)",
                "$1CAD", Options);
            return addressed.Substring(0, start) + Regex.Replace(command, @"\Alock-in(?= for \d)", "Lock in", Options);
        }
    }

    internal static class IntentRouter
    {
        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.CultureInvariant);
        private static readonly Regex Address = new Regex(@"\A(?:hey,? )?" + RoninIdentity.Key + @"(?:, *| +)(?=\S)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Courtesy = new Regex(@"\A(?:(?:please (?:can|could|would) you|(?:can|could|would) you|please),? )+(?:please,? )?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly HashSet<string> MemoryPhrases = new HashSet<string>(StringComparer.Ordinal)
        {
            "how much ram am i using", "how much memory am i using", "ram usage", "check ram",
            "check my ram usage", "check ram usage", "check my ram", "show my ram usage",
            "what is my ram usage", "what's my ram usage", "how much of my ram is in use",
            "show ram usage", "memory usage", "check memory usage", "show memory usage",
            "how much ram is in use", "how much ram is being used"
        };

        internal static ToolProposal Route(CommandRequest request)
        {
            if (request.ReviewedApp != null)
                return new ToolProposal(request.Id, LocalTools.Id(Capability.App),
                    new Dictionary<string, object> { { "alias", request.ReviewedApp } });
            string text = CommandText(LocalIntents.CollapseRepeatedLaunch(request.Text));
            var phrase = WithoutClosingPlease(text.ToLowerInvariant().TrimEnd('?', '.', '!', ' '));
            if (request.Source == CommandSource.Voice && phrase == "how much harem am i using")
                phrase = "how much ram am i using";
            if (phrase == "take a snapshot" || phrase == "take a pc snapshot")
                return new ToolProposal(request.Id, SkillRegistry.Snapshot.Id, new Dictionary<string, object>());
            if (phrase == "what changed on my pc" || phrase == "what's changed on my pc" || phrase == "what’s changed on my pc")
                return new ToolProposal(request.Id, SkillRegistry.Changes.Id, new Dictionary<string, object>());
            return MemoryPhrases.Contains(phrase)
                ? new ToolProposal(request.Id, SkillRegistry.Memory.Id, new Dictionary<string, object>())
                : LocalIntents.Route(request, text);
        }

        internal static string CommandText(string input)
        {
            string text = Spaces.Replace(input.Trim(), " ");
            text = Address.Replace(text, "", 1);
            return Courtesy.Replace(text, "", 1).TrimStart();
        }

        internal static string WithoutClosingPlease(string phrase)
        {
            return phrase.EndsWith(" please", StringComparison.Ordinal) ?
                phrase.Substring(0, phrase.Length - " please".Length).TrimEnd(' ', ',') : phrase;
        }

        internal static bool IsStandaloneAddress(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return false;
            string phrase = Spaces.Replace(text.Trim(), " ").TrimEnd('?', '.', '!').ToLowerInvariant();
            return phrase == RoninIdentity.Key || phrase == RoninIdentity.FullKey;
        }

        internal static bool IsStop(string text)
        {
            string phrase = WithoutClosingPlease(CommandText(text).TrimEnd('?', '.', '!').ToLowerInvariant());
            return phrase == "stop" || phrase == "stop, " + RoninIdentity.Key;
        }
    }
}
