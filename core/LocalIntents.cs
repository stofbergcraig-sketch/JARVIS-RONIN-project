using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal static class LocalIntents
    {
        internal static string CollapseRepeatedLaunch(string input)
        {
            var parts = Regex.Split(input.Trim().TrimEnd('.', '!', '?'), @"[.!?]+\s+");
            if (parts.Length < 2)
            {
                var repeat = Regex.Match(IntentRouter.CommandText(parts[0]), @"\A(.+?)\s+\1\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!repeat.Success) return input;
                string candidate = repeat.Groups[1].Value;
                return IsRepeatableAppCommand(candidate.ToLowerInvariant()) ? candidate : input;
            }
            var first = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(parts[0]).ToLowerInvariant());
            if (!IsRepeatableAppCommand(first)) return input;
            for (int i = 1; i < parts.Length; i++)
                if (!string.Equals(first, IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(parts[i]).ToLowerInvariant()),
                    StringComparison.Ordinal)) return input;
            return parts[0].Trim();
        }

        private static bool IsRepeatableAppCommand(string phrase)
        {
            string alias;
            return Launch.IsMatch(phrase) || TryCloseAlias(phrase, out alias);
        }
        private static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
        private const string Duration = @"(?<value>[0-9]{1,6}|[a-z -]{1,24}?) *(?:- *)?(?<unit>seconds?|minutes?|hours?|days?)";
        private const string OptionalMinutes = @"(?: and (?<minutes>[0-9]{1,2}|[a-z -]{1,24}?) minutes?)?";
        private const RegexOptions CommandOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Timer = new Regex(@"\A(?:set|start) (?:a )?timer (?:for |of )?" + Duration + OptionalMinutes + @"\z", CommandOptions);
        private static readonly Regex NamedTimer = new Regex(@"\A(?:set|start) (?:a |an )?" + Duration + @" timer\z", CommandOptions);
        private static readonly Regex RelativeReminder = new Regex(@"\A(?:(?:set|add|create) (?:a )?reminder |remind me )in " +
            Duration + OptionalMinutes + @" (?:to|about) (?<message>.{1,150})\z", CommandOptions);
        private static readonly Regex DisneyBrand = new Regex(@"\bdisney\s*\+", RegexOptions.CultureInvariant);
        private const string PcControlsSuffix = " from pc controls";
        private static readonly Regex CloseBuiltIn = new Regex(
            @"\Aclose (?:the )?([a-z0-9][a-z0-9 -]{0,39}?)(?: app)?(?: for me)?\z", RegexOptions.CultureInvariant);
        private static readonly Regex CloseApproved = new Regex(
            @"\Aclose app ([a-z0-9][a-z0-9 -]{0,39})\z", RegexOptions.CultureInvariant);
        private static readonly Regex Launch = new Regex(
            @"\A(?:open|launch|start|bring up|pull up|put on|fire up|load) (?:(website|app) )?([a-z0-9][a-z0-9 -]{0,39}?)(?: for me)?\z",
            RegexOptions.CultureInvariant);
        private static readonly Regex Watch = new Regex(
            @"\A(?:watch (?<service>netflix|disney plus|(?:amazon )?prime(?: video)?)|put (?<service>netflix|disney plus|(?:amazon )?prime(?: video)?) on)\z",
            RegexOptions.CultureInvariant);
        private static readonly Regex Search = new Regex(@"\Afind (.{1,100}) in ([a-z0-9][a-z0-9 -]{0,39})\??\z", CommandOptions);
        private const string SystemOutput = @"(?:the |my )?(?:(?:system|windows|computer|pc|output|speaker) )?(?:volume|sound|audio)";
        private const string VoiceOutput = @"(?:your|" + RoninIdentity.Key + @"(?:'s)?|the assistant(?:'s)?) (?:voice(?: volume)?|volume|speech(?: volume)?)";
        private const string Amount = @"(?<amount>[0-9]{1,3}|[a-z][a-z -]{0,22}?)(?:\s*%| percent| per cent| percentage points?| points?)?";
        private static readonly Regex OutputRead = new Regex(@"\A(?:volume|(?:what is|what's|check|show|tell me) " +
            SystemOutput + @"(?: level)?(?: set to)?)\z", RegexOptions.CultureInvariant);
        private static readonly Regex OutputMute = new Regex(@"\A(unmute|mute) (?:the |my )?" +
            @"(?:volume|speakers|(?:system|windows|computer|pc|output|speaker) (?:volume|output|sound|audio))\z",
            RegexOptions.CultureInvariant);

        private static Regex VolumeGrammar(string target, string adjustable)
        {
            // The same grammar governs assistant gain and endpoint gain, with disjoint targets.
            return new Regex(@"\A(?:(?:(?:set|lower|raise|change|increase|decrease|reduce|turn) " + target + @"|(?:turn )?" + target +
                @" (?:up|down)|turn (?:up|down) " + target + ") to " + Amount + @"|(?<relative>(?:(?:turn )?" + adjustable +
                @" (?<direction>up|down)|turn (?<direction>up|down) " + target +
                @"|(?<direction>lower|raise|increase|decrease|reduce) " + target +
                @"|make " + adjustable + @" (?:a bit |a little )?(?<direction>quieter|louder))" +
                @"(?: a bit| a little| (?:by )?" + Amount + @")?))\z", RegexOptions.CultureInvariant);
        }

        private static readonly Regex SystemLevel = VolumeGrammar(SystemOutput, "(?:" + SystemOutput + "|it)");
        private static readonly Regex VoiceLevel = VolumeGrammar(VoiceOutput, VoiceOutput);
        private static readonly Regex StepOnly = new Regex(@"\A(?<relative>(?<direction>down|up) (?:by )?" +
            @"(?<amount>[0-9]{1,3}|[a-z][a-z -]{0,22}?)(?:\s*%| percent| per cent| percentage points?))\z",
            RegexOptions.CultureInvariant);

        private static bool ParseLevel(Match match, out int level, out bool relative)
        {
            relative = match.Groups["relative"].Success;
            level = 5;
            if (!match.Success || (match.Groups["amount"].Success &&
                !TrySpokenNumber(match.Groups["amount"].Value, out level))) return false;
            string direction = match.Groups["direction"].Value;
            if (direction == "down" || direction == "decrease" || direction == "lower" ||
                direction == "reduce" || direction == "quieter") level = -level;
            return true;
        }

        private static string AudioCommand(string text)
        {
            string command = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('?', '.', '!')
                .Replace('’', '\'').ToLowerInvariant());
            // Whisper can drop the final syllable in "lower". Require an explicit
            // adjustment so a comment like "low volume" cannot change anything.
            if (command.StartsWith("low ", StringComparison.Ordinal) &&
                (command.Contains(" by ") || command.Contains(" to "))) command = "lower" + command.Substring(3);
            return command;
        }

        internal static bool TryVoiceLevel(string text, out int level, out bool relative)
        {
            return ParseLevel(VoiceLevel.Match(AudioCommand(text)), out level, out relative) &&
                Math.Abs(level) <= 100 && (!relative || level != 0);
        }

        internal static bool TrySystemOutput(string text, out int? level, out bool relative, out bool? mute)
        {
            string command = AudioCommand(text);
            level = null;
            mute = null;
            relative = false;
            // Leave the catalogue's science question to chat. Explicit system,
            // possessive and level queries still read the output device.
            if (command == "what is sound" || command == "what's sound") return false;
            if (OutputRead.IsMatch(command)) return true;
            var silencing = OutputMute.Match(command);
            if (silencing.Success)
            {
                mute = silencing.Groups[1].Value == "mute";
                return true;
            }
            int amount;
            if (!ParseLevel(SystemLevel.Match(command), out amount, out relative) &&
                !ParseLevel(StepOnly.Match(command), out amount, out relative)) return false;
            level = amount;
            return Math.Abs(amount) <= 100 && (!relative || amount != 0);
        }
        private static readonly Regex Cancel = new Regex(
            @"\Acancel (?:(?:my|the) )?(?:timer|reminder) (?:number |#)?([0-9]{1,18}|[a-z -]{1,24})\z",
            RegexOptions.CultureInvariant);
        private static readonly Regex ScheduleRequest = new Regex(
            @"\A(?:(?:set|start|add|create) (?:a |an )?(?:timer|reminder)|remind me (?:in|at|on|to|today|tomorrow|tommorow|tomorow|tommorrow|(?:the )?day after tomorrow|(?:next|this) (?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)|monday|tuesday|wednesday|thursday|friday|saturday|sunday|sometime|later|[0-9]{4}-[0-9]{2}-[0-9]{2})|cancel (?:my |the )?(?:timer|reminder))(?: |[.?!]?\z)",
            CommandOptions);
        private static readonly HashSet<string> ReminderQueries = new HashSet<string>(StringComparer.Ordinal)
        {
            "what have i got coming up", "what do i have coming up", "have i got anything on", "do i have anything on",
            "anything on my calendar", "anything in my calendar", "check calendar", "check reminders", "read my reminders",
            "list reminders", "list my reminders", "show my reminders", "show me my reminders", "show me reminders",
            "show me the reminders", "what reminders do i have", "what are my reminders",
            "have i got any reminders", "have i any reminders", "do i have any reminders", "have i got reminders",
            "do i have reminders", "any reminders", "what reminders have i got", "what reminders have i set",
            "have i set any reminders", "what reminders are coming up", "show upcoming reminders", "any upcoming reminders",
            "check for reminders", "check the calendar for reminders", "check my calendar for reminders",
            "check the calendar for any reminders", "check my calendar for any reminders", "what's on my reminders",
            "i've got any reminders", "i have got any reminders", "check my reminders",
            "check calendar for reminders", "check calendar for any reminders", "check my calendar", "check the calendar",
            "what's on my calendar", "what is on my calendar", "what's in my calendar", "what is in my calendar",
            "what's on the calendar", "what is on the calendar", "what have i got on", "what do i have on",
            "what's my calendar", "what is my calendar",
            "what's coming up on my calendar", "what is coming up on my calendar", "what's in the calendar",
            "what is in the calendar", "read out my reminders", "read my calendar", "any reminders on my calendar"
        };
        private const string CalendarDate = @"(?:today|tomorrow|(?:the )?day after tomorrow|this week|next week|" +
            @"(?:(?:this|next) )?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)(?: (?:this|next) week)?|[0-9]{4}-[0-9]{2}-[0-9]{2})";
        internal const string CalendarRange = @"(?:" + CalendarDate + @"(?: (?:morning|afternoon|evening))?|this (?:morning|afternoon|evening))";
        private static readonly Regex ReminderPeriod = new Regex(
            @" (?:for |on )?(?<period>" + CalendarRange + @")\z",
            RegexOptions.CultureInvariant);
        private static readonly Regex CalendarOutlook = new Regex(
            @"\A(?:(?:what|how)(?:'s| is) (?<when>" + CalendarRange + @") looking(?: like)?|(?:what|how) does (?<when>" +
            CalendarRange + @") look(?: like)?)\z", RegexOptions.CultureInvariant);
        private static readonly Regex CalendarAvailability = new Regex(
            @"\A(?:(?:is there|have i got|do i have) )?(?:anything|something)(?: (?:marked|booked|planned|scheduled))? " +
            @"(?:on|in) (?:the |my )?calendar\z", RegexOptions.CultureInvariant);
        // Spoken questions may put a possessive day first or the appointments
        // first. Both forms require a complete local subject, never a substring
        // or a bare "tell me about tomorrow" that could mean another topic.
        private const string AgendaRead = @"(?:read(?: out)?|list|show(?: me)?|check|tell me about|go through|walk me through|what are)";
        private static readonly Regex PersonalPlans = new Regex(
            @"\A(?:(?:" + AgendaRead + @" )?(?<when>" + CalendarRange + @")'?s (?:calendar|reminders)|" +
            AgendaRead + @" (?:my |the )?(?:calendar|reminders) (?:for |on )?(?<when>" + CalendarRange + @")|" +
            @"(?:(?:how busy am i|am i busy|what am i doing|what does my day look like|what(?:'s| is) my day looking like|" +
            @"(?:(?:have i got|do i have) )?any plans|what(?:'s| is) (?:planned|scheduled|happening)) (?:for |on )?)(?<when>" +
            CalendarRange + @"))\z", RegexOptions.CultureInvariant);
        private static readonly Regex CalendarPlan = new Regex(
            @"\A(?:what(?:'s| is) (?:my|the) calendar looking like|what does (?:my|the) calendar look like|" +
            @"how does (?:my|the) calendar look)\b", RegexOptions.CultureInvariant);

        // The period can precede or follow the calendar. Match the entire read
        // request to avoid accepting a second action or an unrelated question.
        private const string CalendarObject = @"(?: (?:on|in|from))? (?:(?:my|the|our|your) )?(?:main |personal )?calendar";
        private static readonly Regex CalendarQuestion = new Regex(
            @"\A(?:what(?:'s| is) (?:going on|happening|coming up|planned|booked|scheduled|on|in)|what(?:'s| is)|" +
            @"what (?:have i got|do i have)(?: on| booked| planned| scheduled)?|(?:have i got|do i have|is there) " +
            @"(?:anything|something)(?: on| booked| planned| marked| scheduled)?|anything(?: on| planned| booked)?|" +
            @"(?:show(?: me)?|read(?: out)?|check|look at|tell me about|go through))" +
            @"(?:" + CalendarObject + @"(?: (?:for |on )?(?<when>" + CalendarRange + @"))?|" +
            @" (?:for |on )?(?<when>" + CalendarRange + @")" + CalendarObject + @")\z", RegexOptions.CultureInvariant);

        private static bool TryReminderQuery(string command, out string period)
        {
            period = null;
            // Only correct spelling in a known read-only question, never in a reminder's saved text.
            command = command.Replace("calender", "calendar").Replace("tommorrow", "tomorrow")
                .Replace("tommorow", "tomorrow").Replace("tomorow", "tomorrow");
            command = Regex.Replace(command, @"\b(?:(?:the|my) )?" + RoninIdentity.Key + @"(?:'s|')? calendar\b", "my calendar");
            command = Regex.Replace(command, @"\b(?:appointments?|events?|calendar entries|reminder)\b", "reminders");
            command = Regex.Replace(command, @"\b(?:diary|agenda|schedule)\b", "calendar");
            command = Regex.Replace(command, @"\b(?:have i got|do i have) (?:anything|something) (?:planned|booked|scheduled)\b(?! (?:in|on) (?:the |my )?calendar)", "have i got anything on");
            command = Regex.Replace(command, @"\bhave i got(?:ten)? (?:your|my|any|some) reminders\b", "have i got any reminders");
            var clauses = Regex.Split(command, @"[.?!]+\s*");
            foreach (string clause in clauses)
            {
                string query = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(clause));
                if (query.StartsWith(RoninIdentity.Key + " ", StringComparison.Ordinal)) query = query.Substring(RoninIdentity.Key.Length + 1);
                query = CalendarPlan.Replace(query, "check my calendar");
                query = Regex.Replace(query, @"\b(morning|afternoon|evening) (this|next) week\z", "$2 week $1");
                query = Regex.Replace(query, @"\btonight\z", "today evening");
                if (query.EndsWith(" for me", StringComparison.Ordinal)) query = query.Substring(0, query.Length - 7);
                query = PersonalPlans.Replace(query, "check my calendar ${when}");
                var calendar = CalendarQuestion.Match(query);
                if (calendar.Success)
                    query = ("check my calendar " + calendar.Groups["when"].Value).TrimEnd();
                else if (Regex.IsMatch(query, @"\Awhat(?:'s| is) (?:going on|coming up|planned|booked|scheduled) " + CalendarRange + @"\z"))
                    query = Regex.Replace(query, @"\Awhat(?:'s| is) (?:going on|coming up|planned|booked|scheduled) ", "check my calendar ");
                query = CalendarOutlook.Replace(query, "check my calendar $1");
                var match = ReminderPeriod.Match(query);
                if (match.Success)
                {
                    string requested = ReminderTime.ReadPeriod(match.Groups["period"].Value);
                    if (!ReminderTime.ValidPeriod(requested) || (period != null && period != requested)) return false;
                    period = requested;
                    query = query.Substring(0, match.Index);
                    if (query == "what have i got" || query == "what do i have" ||
                        query == "have i got anything" || query == "do i have anything") query += " on";
                    if (((query == "what's" || query == "what is") && match.Value.StartsWith(" on ", StringComparison.Ordinal)) ||
                        query == "what's on" || query == "what is on" ||
                        query == "anything" || query == "anything on" ||
                        Regex.IsMatch(query, @"\Ais there (?:anything|something)(?: (?:marked|booked|planned|scheduled|on))?\z"))
                        query = "check my calendar";
                }
                if (!ReminderQueries.Contains(query) && !CalendarAvailability.IsMatch(query)) return false;
            }
            return true;
        }
        internal static readonly Dictionary<string, string> LaunchAliases = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "bravve", "brave" }, { "bravve browser", "brave" }, { "brave browser", "brave" }, { "brave browse", "brave" },
            { "microsoft teams", "teams" }, { "ms teams", "teams" },
            { "greatlauncher", "great launcher" }, { "great launch", "great launcher" }, { "great launch her", "great launcher" },
            { "explorer", "file explorer" }, { "windows explorer", "file explorer" },
            { "calc", "calculator" },
            { "steam client", "steam" }, { "steam app", "steam" }, { "steem", "steam" },
            { "prime video", "prime" }, { "amazon prime", "prime" }, { "amazon prime video", "prime" }, { "prime videos", "prime" },
            { "net flix", "netflix" }, { "net flicks", "netflix" }, { "netflix app", "netflix" }, { "spotify desktop", "spotify" },
            { "disney plus app", "disney plus" }
        };
        // Only these exact destination names receive alternate speech prefixes.
        internal static readonly string[] SpokenDestinations = {
            "brave", "teams", "great launcher", "file explorer", "calculator", "steam", "prime", "netflix", "spotify", "disney plus"
        };

        internal static readonly Dictionary<string, string> BuiltInCloseNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "prime", "Prime Video" }, { "netflix", "Netflix" }, { "disney plus", "Disney+" }, { "spotify", "Spotify" },
            { "teams", "Microsoft Teams" }, { "calculator", "Calculator" }, { "steam", "Steam" }, { "great launcher", "Great Launcher" },
            { "brave", "Brave" }, { "file explorer", "File Explorer" }
        };

        private static readonly string[] SpokenCloseNames = BuiltInCloseNames.Keys
            .Concat(new[] { "prime video", "amazon prime video", "microsoft teams", "brave browser" })
            .ToArray();
        internal static readonly string[] SpokenCloseCommands = SpokenCloseNames
            .SelectMany(alias => new[] { "close " + alias, "close " + alias + " app", "close the " + alias + " app" })
            .ToArray();
        // Competing phrases let a closed grammar hear a different request instead of rewriting "tab" to "app".
        internal static readonly string[] SpokenCloseAlternatives = SpokenCloseNames
            .SelectMany(alias => new[] { "close " + alias + " tab", "close the " + alias + " tab",
                "do not close " + alias, "don't close " + alias, "close " + alias + " tomorrow" })
            .ToArray();

        internal static bool TryCloseAlias(string phrase, out string alias)
        {
            alias = null;
            if (phrase.IndexOf('+') >= 0) phrase = DisneyBrand.Replace(phrase, "disney plus");
            var builtIn = CloseBuiltIn.Match(phrase);
            if (builtIn.Success)
            {
                string name = CanonicalLaunchName(builtIn.Groups[1].Value);
                if (BuiltInCloseNames.ContainsKey(name))
                {
                    alias = name;
                    return true;
                }
            }
            var approved = CloseApproved.Match(phrase);
            if (!approved.Success || !LocalTools.ValidAlias(approved.Groups[1].Value)) return false;
            string approvedName = approved.Groups[1].Value;
            string canonical = CanonicalLaunchName(approvedName);
            alias = BuiltInCloseNames.ContainsKey(canonical) ? canonical : approvedName;
            return true;
        }

        private static string CanonicalLaunchName(string name)
        {
            string alias;
            return LaunchAliases.TryGetValue(name, out alias) ? alias : name;
        }

        private static string StripPcControlsSuffix(string phrase)
        {
            if (!phrase.EndsWith(PcControlsSuffix, StringComparison.Ordinal)) return phrase;
            string qualified = phrase.Substring(0, phrase.Length - PcControlsSuffix.Length);
            var app = Launch.Match(qualified);
            if (!app.Success || app.Groups[1].Value == "website") return phrase;
            string name = app.Groups[2].Value;
            if (name.StartsWith("the ", StringComparison.Ordinal)) name = name.Substring(4);
            string alias = CanonicalLaunchName(name);
            if (Array.IndexOf(SpokenDestinations, alias) < 0 && name.EndsWith(" app", StringComparison.Ordinal))
                alias = CanonicalLaunchName(name.Substring(0, name.Length - 4));
            if (Array.IndexOf(SpokenDestinations, alias) < 0) return phrase;
            return "open app " + alias;
        }

        internal static bool IsStepAway(string command)
        {
            switch (command)
            {
                case "one sec": case "one sec " + RoninIdentity.Key: case "one sec, " + RoninIdentity.Key:
                case "one second": case "one second " + RoninIdentity.Key: case "one second, " + RoninIdentity.Key:
                    return true;
                default: return false;
            }
        }

        internal static ToolProposal Route(CommandRequest request, string text)
        {
            string command = IntentRouter.WithoutClosingPlease(text.TrimEnd('?', '.', '!').Replace('’', '\'').ToLowerInvariant());
            if (command.IndexOf('+') >= 0) command = DisneyBrand.Replace(command, "disney plus");
            command = StripPcControlsSuffix(command);
            if (IsStepAway(command)) return Make(request, Capability.PauseMedia);
            var gap = CalendarGaps.Route(request, command);
            if (gap != null) return gap;
            string period;
            if (TryReminderQuery(command, out period))
                return period == null ? Make(request, Capability.Schedule, "kind", "reminders")
                    : Make(request, Capability.Schedule, "kind", "reminders", "period", period);
            string closeAlias;
            if (TryCloseAlias(command, out closeAlias))
                return Make(request, Capability.CloseApp, "alias", closeAlias);
            switch (command)
            {
                case "clear my screen": case "clear the screen": case "minimise all my apps": case "minimize all my apps":
                    return Make(request, Capability.ClearScreen);
                case "restore my screen": case "restore the screen": case "restore my apps":
                    return Make(request, Capability.RestoreScreen);
                case "i'm back": case "i am back": case "i'm back " + RoninIdentity.Key: case "i'm back, " + RoninIdentity.Key: case "i am back " + RoninIdentity.Key: case "i am back, " + RoninIdentity.Key:
                    return Make(request, Capability.ResumeMedia);
                case "time": case "what time is it": case "what's the time": case "what is the time": case "tell me the time":
                    return Make(request, Capability.Clock);
                case "cpu usage": case "check cpu": case "how much cpu am i using": case "show cpu usage": case "check my cpu usage": case "what is my cpu usage":
                    return Make(request, Capability.Cpu);
                case "gpu usage": case "vram usage": case "check gpu": case "check vram": case "show gpu usage": case "what is my gpu usage":
                    return Make(request, Capability.Gpu);
                case "what is using memory": case "what's using the most ram": case "what is using the most ram": case "top memory processes":
                    return Make(request, Capability.ProcessMemory);
                case "list timers": case "show my timers": case "what timers are running": case "what are my timers":
                    return Make(request, Capability.Schedule, "kind", "timers");
                case "list schedule": case "show my schedule":
                    return Make(request, Capability.Schedule);
            }

            if (IsScheduleRequest(text))
                return RouteSchedule(request, text, command);
            if ((command.StartsWith("start ", StringComparison.Ordinal) || command.StartsWith("set ", StringComparison.Ordinal))
                && command.EndsWith(" timer", StringComparison.Ordinal))
            {
                var named = NamedTimer.Match(command);
                long duration;
                if (named.Success && ReadDuration(named, out duration))
                    return Make(request, Capability.Timer, "seconds", duration);
            }

            if (command == "open websites" || command == "open a website") return null;
            var launch = Launch.Match(command);
            if (launch.Success)
            {
                string kind = launch.Groups[1].Value;
                string alias = launch.Groups[2].Value.Trim();
                string site = alias.EndsWith(LaunchTargets.BraveSuffix, StringComparison.Ordinal)
                    ? alias.Substring(0, alias.Length - LaunchTargets.BraveSuffix.Length) : alias;
                string bareName = site.StartsWith("the ", StringComparison.Ordinal) ? site.Substring(4) : site;
                string canonical;
                if (!LaunchAliases.TryGetValue(bareName, out canonical)) canonical = bareName;
                if (request.Source == CommandSource.Voice && kind.Length == 0 && bareName == "disney")
                    canonical = "disney plus";
                bool correction = bareName == "brave browse" || bareName == "great launch her" ||
                    bareName == "steem" || bareName == "net flicks";
                if ((!correction || request.Source == CommandSource.Voice) &&
                    (canonical != bareName || Array.IndexOf(SpokenDestinations, canonical) >= 0))
                {
                    alias = canonical + (site == alias ? "" : LaunchTargets.BraveSuffix);
                    site = canonical;
                }
                if (kind == "website" || (kind.Length == 0 && LaunchTargets.WebsiteAddress(site) != null &&
                    (site != alias || (site != "spotify" && site != "prime" && site != "netflix" && site != "disney plus"))))
                    return Make(request, Capability.Website, "alias", alias);
                return Make(request, Capability.App, "alias", alias);
            }
            if (command == "put spotify on")
                return Make(request, Capability.App, "alias", "spotify");
            var streaming = Watch.Match(command);
            if (streaming.Success)
            {
                string name = streaming.Groups["service"].Value;
                string canonical;
                return Make(request, Capability.App, "alias", LaunchAliases.TryGetValue(name, out canonical) ? canonical : name);
            }
            var search = Search.Match(text);
            if (search.Success)
                return Make(request, Capability.Folder, "query", search.Groups[1].Value.Trim(), "alias", search.Groups[2].Value.Trim().ToLowerInvariant());
            int? level;
            bool? mute;
            bool relative;
            bool output = TrySystemOutput(text, out level, out relative, out mute);
            if (mute.HasValue) return Make(request, Capability.VolumeWrite, "mute", mute.Value);
            // Preserve invalid numeric requests for explicit policy rejection.
            if (level.HasValue) return Make(request, Capability.VolumeWrite, relative ? "delta" : "level", level.Value);
            return output ? Make(request, Capability.VolumeRead) : null;
        }

        private static ToolProposal RouteSchedule(CommandRequest request, string text, string command)
        {
            var cancel = Cancel.Match(command);
            if (cancel.Success)
            {
                string id = cancel.Groups[1].Value;
                long number;
                if (long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out number))
                    return Make(request, Capability.CancelScheduled, "id", number);
                int spoken;
                if (TrySpokenNumber(id, out spoken))
                    return Make(request, Capability.CancelScheduled, "id", (long)spoken);
            }
            string reminderDay, reminderMessage;
            int reminderMinute;
            if (ReminderTime.TryParse(text, out reminderDay, out reminderMinute, out reminderMessage))
            {
                // British spelling only for a complete spoken vehicle-maintenance
                // phrase. Do not rewrite titles, file names, or typed reminders.
                // A known split of "buy coffee" is also a plausible journey.
                // Ask again instead of writing either interpretation to the calendar.
                if (request.Source == CommandSource.Voice && Regex.IsMatch(reminderMessage, @"\Abike-offie\z", CommandOptions))
                    return null;
                if (request.Source == CommandSource.Voice)
                    reminderMessage = Regex.Replace(reminderMessage, @"\A((?:check|inflate|change|rotate|replace) (?:the |my )?)tires\z",
                        "$1tyres", CommandOptions);
                return Make(request, Capability.Reminder, "day", reminderDay, "minute", reminderMinute, "message", reminderMessage);
            }
            var timer = Timer.Match(command);
            long seconds;
            if (timer.Success && ReadDuration(timer, out seconds))
                return Make(request, Capability.Timer, "seconds", seconds);
            var reminder = RelativeReminder.Match(text);
            return reminder.Success && ReadDuration(reminder, out seconds)
                ? Make(request, Capability.Reminder, "seconds", seconds, "message", reminder.Groups["message"].Value.Trim())
                : null;
        }

        private static readonly Regex AppointmentRequest = new Regex(
            @"\A(?:set|add|create|book|schedule) (?:an )?appointment(?:\s|[.?!]?\z)", CommandOptions);

        internal static bool IsScheduleRequest(string text) { return ScheduleRequest.IsMatch(text) || AppointmentRequest.IsMatch(text); }

        // Reuse the timer grammar so local modes accept the same spoken durations.
        internal static bool TryModeMinutes(string duration, out int minutes)
        {
            minutes = 0;
            if (duration == "half an hour" || duration == "half hour") duration = "30 minutes";
            if (duration == "a quarter of an hour") duration = "15 minutes";
            if (duration == "an hour and a half" || duration == "one hour and a half") duration = "90 minutes";
            duration = Regex.Replace(duration, @"^([a-z]+|\d{1,2}) and a half hours?$", "$1 hours and 30 minutes");
            var match = Timer.Match("set a timer for " + duration);
            long seconds;
            if (!match.Success || !ReadDuration(match, out seconds) || seconds < 60 ||
                seconds > 12 * 3600 || seconds % 60 != 0) return false;
            minutes = (int)(seconds / 60);
            return true;
        }

        private static bool ReadDuration(Match match, out long seconds)
        {
            seconds = 0;
            string value = match.Groups["value"].Value.ToLowerInvariant();
            int count = 1;
            if (value != "a" && value != "an" && !TrySpokenNumber(value, out count)) return false;
            string unit = match.Groups["unit"].Value.ToLowerInvariant();
            seconds = count * (unit[0] == 'd' ? 86400L : unit[0] == 'h' ? 3600L : unit[0] == 'm' ? 60L : 1L);
            var extra = match.Groups["minutes"];
            int minutes;
            if (!extra.Success) return true;
            if (unit[0] != 'h' || !TrySpokenNumber(extra.Value.ToLowerInvariant(), out minutes) || minutes < 1 || minutes > 59)
                return false;
            seconds += minutes * 60L;
            return true;
        }

        internal static bool TrySpokenNumber(string value, out int number)
        {
            value = value.Trim();
            if (int.TryParse(ConversationEngine.NormalizeSpokenNumbers(value), out number)) return true;
            if (value == "one hundred" || value == "a hundred") { number = 100; return true; }
            var words = value.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 1 || words.Length > 2) return false;
            int tens = Array.IndexOf(Tens, words[0], 2);
            if (tens < 0) return false;
            int units = 0;
            if (words.Length == 2 && (!int.TryParse(ConversationEngine.NormalizeSpokenNumbers(words[1]), out units) ||
                units < 1 || units > 9)) return false;
            number = tens * 10 + units;
            return true;
        }

        private static ToolProposal Make(CommandRequest request, Capability capability, params object[] values)
        {
            var arguments = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < values.Length; i += 2)
                arguments.Add((string)values[i], values[i + 1]);
            return new ToolProposal(request.Id, LocalTools.Id(capability), arguments);
        }
    }
}
