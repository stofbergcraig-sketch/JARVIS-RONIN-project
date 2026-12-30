using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Destinations are views, never permissions or actions. The same vocabulary
    // is used by the short wake recogniser and by normal dictation.
    internal static class SettingsSpeech
    {
        private static readonly Dictionary<string,string> destinations = Build();
        internal static IEnumerable<KeyValuePair<string,string>> Destinations
        {
            get { return destinations; }
        }

        private static Dictionary<string,string> Build()
        {
            var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            Action<string,string> add = (target, names) => {
                foreach (string name in names.Split('|')) result.Add(name,target);
            };
            add("Settings","settings|ronin settings|settings menu|preferences");
            add("Find a setting","settings search|find a setting");
            add("Assistant settings","assistant settings|chat settings|assistant preferences");
            add("Voice settings","voice settings|speech settings");
            add("Local chat","local chat|chat model|local chat settings");
            add("Name, reply style and updates","personal instructions|reply style|personality settings|name reply style and updates");
            add("Link ChatGPT Work","work chat settings|chat gpt work settings|link chatgpt work");
            add("Motion and button effects","motion and button effects|button effects|appearance settings|animation settings|ripple settings");
            add("Memory ledger","memory ledger|memory settings");
            add("Saved chats and privacy","saved chats and privacy|saved chats|privacy settings|saved exchanges");
            add("Cinematic research","cinematic research settings|show off settings|slideshow settings");
            add("Project context","project settings|project tools|project context settings");
            add("Session planner","session planner settings|session planner|local planning settings");
            add("Public research","public research settings|research sources settings");
            add("Local link","local link settings|pairing settings");
            add("Mission control","mission control settings|job settings");
            add("Session bookmark","bookmark settings|session bookmark settings|handoff settings");
            add("Log triage","log triage settings|log triage|logtriage settings|log try age settings");
            add("Tactical pause","tactical pause settings|pause suggestions");
            add("Challenge this","challenge settings|devils advocate settings");
            add("Sanity Check","sanity check settings|safety checks");
            add("Recent tasks","recent tasks|task history");
            add("HERMES local voice","voice speed and pitch|voice selection|reply voice|hermes local voice|local voice");
            add("Ronin volume and read aloud","ronin volume and read aloud|read aloud settings|voice volume settings");
            add("Microphone and dictation","microphone and dictation|dictation settings|microphone settings|listening settings");
            add("Wake words and pauses","wake words and pauses|hands free settings|wake word settings|wake words");
            add("Interruptions","interruptions|interruption settings");
            add("Busy Room","busy room|busy room settings|busyroom|busyroom settings");
            add("Startup greeting","startup greeting|greeting settings");
            add("Orb effects","orb effects|emotion settings");
            add("Dream and startup","dream and startup|dream settings|dream mode settings|startup settings");
            add("Change app shortcut","change app shortcut|app shortcuts|shortcut settings");
            add("RAM reading permission","ram reading permission|ram permissions");
            add("Support and shortcuts","support and shortcuts|support|keyboard shortcuts");
            add("Music and movies","music and movies|movie settings");
            add("Orb gallery","orb gallery|orb styles|themes|orb settings");
            add("Audio controls","audio controls|audio settings|volume controls");
            add("Controls / Functions","controls and functions|controls|functions|voice hud settings|screen guide settings");
            add("Film protocols","film protocols|movie commands|film commands");
            add("Local tools","local tools|app permissions");
            add(RoninIdentity.About,"about ronin|feature guide|features|feature list|commands|command guide|help panel");
            add("Preview bug report","preview bug report|bug report preview");
            add("Morning briefing","morning briefing settings|briefing settings");
            add("Workspaces","workspaces|work spaces|workspace settings|work space settings");
            add("Website watch","website watch|website watch settings");
            add("Personal soundtrack","personal soundtrack|soundtrack settings");
            add("Daily tools","daily tools");
            add("Timer","timer panel|timer settings|timers");
            add("Personal tools","personal tools");
            foreach(var info in PersonalToolInfo.All) add(info.Title,info.Names);
            return result;
        }

        internal static IEnumerable<string> WakeCommands
        {
            get
            {
                return destinations.Keys.Select(k => "open " + k).Concat(new[] {
                    "what can you do", "what can you do for me", "show me your features", "show me the settings",
                    "list your commands", "open the settings", "give me five facts about orcas", "play tune",
                    "make yourself blue", "make yourself purple", "make yourself gold", "recommend me five songs",
                    "start dream mode", "stop dream mode", "enter dream mode", "dream mode", "open timer", "show settings",
                    "connect to work chat", "open work chat", "open my work chat", "connect to my work chat",
                    "what's the weather like today", "what is the weather like today", "weather today"
                }).Concat(new[] { "gold", "golden orbit", "triangle", "classic", "galaxy purple", "purple",
                    "jarvis", "jarvis blue", "blue", "aura", "aurora", "aura tide", "aurora tide",
                    "eclipse", "prism", "helix", "pulsar", "stardust" }.Select(n => "switch to " + n));
            }
        }

        internal static string Example(string title)
        {
            var name = destinations.FirstOrDefault(p => p.Value == title).Key;
            return name == null ? null : "Open " + name;
        }

        internal static string Target(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength) return null;
            var words = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text)
                .TrimEnd(' ','.','?','!').ToLowerInvariant().Replace("-", " ").Replace(",",""));
            words = Regex.Replace(words, @"^(?:(?:hey )?ronin )?(?:please )?(?:(?:can|could|would) you (?:please )?)?", "");
            if (Regex.IsMatch(words, @"^(?:what can you do(?: for me)?|what are your (?:features|commands)|list (?:your |the )?(?:commands|features)|about ronin)$"))
                return RoninIdentity.About;
            if (words == "settings" || words == "voice settings" || words == "assistant settings") return destinations[words];
            var open = Regex.Match(words, @"^(?:open|show(?: me)?|bring up|take me to|go to|pull up|switch to) (?:(?:the|your|my) )?(.+)$");
            if (!open.Success) return null;
            string key = open.Groups[1].Value, target;
            if (key == "timer") return "Timer";
            // “Show me my morning briefing” asks for today's agenda. Keep
            // “open morning briefing” and explicit settings commands for editing.
            if (key == "morning briefing")
                return words.StartsWith("show ",StringComparison.Ordinal) ? null : "Morning briefing";
            return destinations.TryGetValue(key, out target) ? target : null;
        }
    }
}
