using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Only complete display requests enter this vocabulary. Never patch words
    // inside a reminder, document, question, app name or approval response.
    internal static class Lexicon
    {
        internal static readonly string[] Verbs = {
            "show off", "show me", "display", "reveal", "demo", "flaunt", "parade",
            "give it a spin", "fire it up", "showcase", "demonstrate", "present",
            "give me a tour of", "let me see", "give me a look at", "let's see"
        };
        internal static readonly string[] Greetings = {
            "alright " + RoninIdentity.Key, "all right " + RoninIdentity.Key,
            "ok " + RoninIdentity.Key, "okay " + RoninIdentity.Key, RoninIdentity.FullKey
        };

        // The dictionary contains complete canonical commands, never templates
        // accepting arbitrary text. The normal handlers still own the result.
        private static readonly Dictionary<string,string> targets = Build();
        internal static IEnumerable<KeyValuePair<string,string>> Targets { get { return targets; } }
        private static Dictionary<string,string> Build()
        {
            var names = new Dictionary<string,string>(StringComparer.Ordinal);
            Action<string,string> add = (command,aliases) => {
                foreach (var alias in aliases.Split('|')) names.Add(alias,command);
            };
            foreach (var page in SettingsSpeech.Destinations.GroupBy(p => p.Value))
                foreach (var name in page) add("open " + page.First().Key,name.Key);

            Action<PersonalTool,string> tool = (key,aliases) =>
                add("open " + PersonalToolInfo.Find(key).Title.ToLowerInvariant(),aliases);
            tool(PersonalTool.Corrections,"word corrections|voice corrections|speech corrections|phrase fixes");
            tool(PersonalTool.Checks,"checks|guided tests|test checklist|personal tests");
            tool(PersonalTool.Microphone,"mic setup|microphone setup|input calibration|mike calibration");
            tool(PersonalTool.Interruptions,"stop training|interrupt practice|cut in practice|interruption practise");
            tool(PersonalTool.Heard,"heard words|voice history|what you heard|recognition history");
            tool(PersonalTool.Recap,"recap|away summary|missed updates|catch up");
            tool(PersonalTool.Phone,"phone|mobile companion|phone pairing|mobile link|i phone companion");
            tool(PersonalTool.Files,"file search|document finder|find files by description|description finder");
            tool(PersonalTool.Screen,"window chat|screen chat|window questions|live window conversation");
            tool(PersonalTool.Films,"films|movies|flicks|movie collection|film collection|local movies|film shelf|movie shelf|local cinema");
            tool(PersonalTool.Progress,"stories|story tracker|story progress|story shelf|spoilers|bookmarks for shows|comic progress|story bookmarks");
            tool(PersonalTool.Revision,"revision|revision practice|study coach|engineering revision|quiz coach");
            tool(PersonalTool.Inventory,"stock|workshop stock|stock list|materials|stockroom|supplies|parts inventory|offcuts");
            tool(PersonalTool.Pack,"assembly packs|drawing packs|cad packs|build sheets|build package");
            tool(PersonalTool.Measure,"measure tool|measuring tool|three dimensional measurements|3d measuring|three d measurements");
            tool(PersonalTool.Dimensions,"sliders|live dimensions|model sliders|c a d sliders|cad dimensions");
            tool(PersonalTool.Turntable,"turn table|rotation export|spinning gif|turntable gif|turn table export");
            tool(PersonalTool.Displays,"screen layouts|display positions|multi monitor layouts|monitor positions");
            tool(PersonalTool.Captions,"response captions|answer captions|floating captions|reply subtitles");

            add("cad demo of a gear","cad|c a d|see ay dee|cad demo|cad showcase|engineering demo|cad skills|engineering skills|3d cad");
            add("play the showreel","showreel|show reel|engineering showreel|engineering film");
            add("open workshop","studio|workshop|3d studio|3d workshop");
            add("open forge","forge|engineering viewer|assembly viewer|cad viewer");
            add("show off a gear","gear|spur gear|cog|gear assembly");
            add("show off a bearing","bearing|ball bearing|roller skate bearing");
            add("show off a pulley","pulley|belt pulley|flanged pulley");
            add("show off a wheel","wheel|skate wheel|skateboard wheel");
            add("show off a spool","spool|reel|cable reel");
            add("show off a yo-yo","yoyo|yo yo");
            add("show off a torch","torch|flashlight|led torch");
            add("show off a lens","lens|camera lens|lens assembly");
            add("show off a motor","motor|electric motor|dc motor");
            add("show off a speaker","speaker|loudspeaker|woofer|speaker driver");
            add("show off a drinks can","drinks can|drink can|soda can|can of coke|coke can|cola can|can of cola|aluminium can|aluminum can|aluminium drinks can|aluminum drinks can|beverage can");
            add("show off a wall bracket","wall bracket|wallbracket|angle bracket|bracket");
            add("show off a gearbox","gearbox|gear box|gear train|reduction gearbox|transmission");
            add("show off a porsche transmission","porsche transmission");
            foreach (var model in new[]{"gear","bearing","wheel","pulley","spool","yo yo","torch","camera lens","motor","speaker","drinks can"})
                add("cad demo of a "+model,"cad "+model+"|cad demo of a "+model+"|"+model+" in cad");
            add("show off a computer","computer|computers|pc|computer internals|computer hardware|pc internals|concept map|computer system|gaming pc|desktop computer");
            add("show off a circuit","electronics|electronic circuit|circuit|led circuit|series circuit");
            add("show off a gpu","gpu|gpus|graphics card|graphics processor|graphics processing unit");
            add("show off the web","internet|network|networks|computer networks|computer networking|web|world wide web|dns|http");
            add("show off a browser","browser|browser rendering|web browser|web browsers|html");
            add("show off an engine","engine|engines|car engine|petrol engine|four stroke engine|internal combustion engine|otto cycle");
            add("show off suspension","suspension|car suspension|suspension system|shock absorber|strut");
            add("show off solar panels","solar|solar panels|solar panel|solar electricity|solar cell|photovoltaics|solar power");
            add("show off the water cycle","water cycle|hydrological cycle|rain|rainfall");
            add("show off 3d printing","3d printing|3d printer|additive manufacturing|manufacturing");
            add("open globe","earth|globe|world map|planet earth|earth globe|interactive globe|atlas|3d globe");
            add("show me a flight from london to tokyo","flight demo|flight map|flight visualiser|flight visualizer");
            add("compare raspberry pi 4 and raspberry pi 5","product comparison|comparisons|comparison demo|board comparison");
            add("open music visualiser","music|song|track|this song|this track|music visualiser|music visualizer|visualiser|visualizer");
            add("wallpaper preview","wallpaper|dynamic wallpaper|animated wallpaper|wallpaper preview|environment");
            add("show live captions","live captions|captions|subtitles|video subtitles|caption overlay");
            add("tour this page","this page|this website|this site|current website|page tour|website tour");
            add("open file browser","files|file browser|local files|documents|document browser");
            add("open document studio","document studio|document editor|draft studio");
            add("open lecture search","lecture search|video search|lecture finder");
            add("open pilot","pilot|phantom|window inspector");
            add("open observatory","observatory|session activity|session monitor");
            add("mission control","mission control|jobs|job queue|background jobs|active jobs");
            add("open local link","local link|companion link|companion page");
            add("open system monitor","system|system monitor|pc stats|system metrics|computer diagnostics|system status");
            add("show startup checks","startup checks|startup status|service status");
            add("open daily planner","daily planner|day planner|day plan");
            add("open workout planner","workout planner|exercise planner|workout plan");
            add("open personal wiki","personal wiki|notebook|personal facts");
            add("open working notes","working notes|work notes|scratchpad");
            add("open project notes","project notes|project notebook");
            add("open work updates","work updates|work brief|mail brief");
            add("open schedule manager","schedule manager|scheduled work|scheduled checks");
            add("open activity timeline","activity timeline|activity log|scheduled results");
            add("open decision inbox","decision inbox|pending decisions");
            add("show usage and capacity","usage and capacity|task capacity|capacity overview");
            add("open calendar","calendar|week calendar|weekly calendar|reminders|diary|agenda");
            add("open timer panel","timer|timer menu|countdowns");
            add("open assistant settings","assistant options|assistant controls");
            add("open voice settings","voice|speech|voice options");
            add("open chat model","models|local models|local ai");
            add("open microphone settings","mic settings|mic|microphone|dictation");
            add("open wake words","hands free|handsfree|wake settings");
            add("open controls","screen guide|voice hud|voice controls");
            add("open local tools","permissions|tool permissions|pc permissions");
            add("open privacy settings","privacy|privacy controls|data privacy");
            add("open orb gallery","orb|gallery|orb designs");
            add("open button effects","animations|motion|button animations|button motion|appearance");
            add("open work chat settings","work chat|chatgpt work|chat gpt work");
            add("open research sources settings","research|research sources|public research");
            add("open soundtrack settings","soundtrack|music preferences");
            add("open dream settings","dream preferences|intro settings");
            add("open briefing settings","briefing preferences|weather settings");
            add("open website watch","website monitor|site watch|website tracking");
            add("open film protocols","movie protocols");
            add("list protocols","protocols|protocol list");
            add("open commands","help|command list|examples");
            return names;
        }

        private static readonly Regex Address = new Regex(
            @"\A(?:(?:hey|all right|alright|okay|ok) )?" + RoninIdentity.Key + @" +");
        private static readonly Regex ExtendedAddress = new Regex(
            @"\A(?:all right|alright|okay|ok) " + RoninIdentity.Key + @" +");
        private static readonly Regex Courtesy = new Regex(
            @"\A(?:please )?(?:(?:can|could|would|will) you (?:please )?)?");
        private static readonly Regex Request = new Regex(
            @"\A(?<verb>" + string.Join("|",Verbs.Select(Regex.Escape)) +
            @"|showoff|show of|show|open|bring up|pull up|take me to|go to|give|fire) (?<target>.+)\z");
        private static readonly Regex Filler = new Regex(@"\A(?:(?:um+|erm+|uh+|er|ah) ){1,3}");
        private static readonly Regex Article = new Regex(@"\A(?:the|an?|my|your|our) ");
        private static readonly Regex Spaces = new Regex(@"[ ,]+");
        private static readonly Regex Stumble = new Regex(@"\A(?:(?:sh|show)[ -]+(?=show )|dem[ -]+(?=demo )|dis[ -]+(?=display )|rev[ -]+(?=reveal ))");
        private static readonly Regex Navigation = new Regex(@"\A(?:open|show|bring up|pull up|take me to|go to)\z");
        private static readonly Regex Cut = new Regex(@"\A(?:show (?:of|me|off (?:my|a|an|the|your))|give it(?: a(?: spin)?)?|fire it(?: up)?|display|demo|flaunt|parade|reveal)\z");
        private static readonly Regex Overlap = new Regex(@"\b(?:don't|do not|rather than|instead of|never|except|not|cancel|stop|wait|no|or|(?:and|then) (?:open|display|fire|show|launch|run|close|delete|start|reveal|demo))\b");
        private static readonly Regex Fragment = new Regex(@"(?:[.…]{2,}|[,…–—-])\s*\z");
        private static readonly Regex Aim = new Regex(@"\A(?:" + string.Join("|",Verbs.Select(Regex.Escape)) +
            @"|show|showoff|give|fire|bring up|pull up|take me to|go to|open)\b");

        internal static bool IsShowcase(string words)
        {
            if (string.IsNullOrEmpty(words) || words.Length>CommandRequest.MaxTextLength || words.Any(char.IsControl)) return false;
            var match = Request.Match(words.ToLowerInvariant());
            return match.Success && Verbs.Contains(match.Groups["verb"].Value) &&
                targets.ContainsKey(Article.Replace(match.Groups["target"].Value,""));
        }

        // null leaves existing intent handlers in charge. Empty asks for a
        // complete target locally. A nonempty result is a fixed local command.
        // Informal display phrases resolve only to exact local catalogue names.
        // Do not rewrite any part of a file, saved note or application command.
        private static readonly Regex Informal = new Regex(
            @"\A(?:yo |mate |oi |hey mate |hey ronin |ronin )?(?:lemme see|gimme a look at|whack up|chuck up|bring me up|pop up|stick on screen|giz a look at|show us|give us a look at|show me yer|can ya show me|could ya show me|wanna see|let me have a gander at|give us a gander at|let's have a look at|show us yer|show meh|shwo me|dipslay|dispaly) (?:the |my |your |yer )?(?<thing>.+?)(?: mate| cheers| pls| plz| ta| for us| for me mate)?\z",
            RegexOptions.CultureInvariant);
        private static readonly Dictionary<string,string> CommonMisspellings=new Dictionary<string,string>{
            {"calender","calendar"},{"calandar","calendar"},{"callendar","calendar"},{"calander","calendar"},
            {"setings","settings"},{"settigns","settings"},{"settins","settings"},{"galery","gallery"},
            {"orb galery","orb gallery"},{"orbs gallery","orb gallery"},{"voice setings","voice settings"},
            {"setting search","settings search"},{"mic set up","mic setup"},{"mike setup","mic setup"},
            {"interuption practice","interrupt practice"},{"interupt practice","interrupt practice"},
            {"flims","films"},{"moives","movies"},{"flick","films"},{"stocks","stock"},{"inventry","inventory"},
            {"invetory","inventory"},{"mesurements","measure tool"},{"glboe","globe"},{"glob","globe"},
            {"computor","computer"},{"comptuer","computer"},{"compter","computer"},{"captinos","captions"},
            {"web broswer","web browser"},{"brower","web browser"},{"setttings","settings"}
        };
        internal static string Resolve(string input)
        {
            if (string.IsNullOrWhiteSpace(input) || input.Length > CommandRequest.MaxTextLength ||
                input.Any(char.IsControl)) return null;
            string q = Spaces.Replace(input.ToLowerInvariant().Replace('’','\'').Trim(), " ").TrimEnd('.','!','?',' ');
            q = IntentRouter.WithoutClosingPlease(q);
            q = Filler.Replace(q,"");
            bool showcaseOnly = ExtendedAddress.IsMatch(q);
            for (int i=0; i<2; i++)
            {
                var next = Address.Replace(q,"");
                if (next == q) break;
                q = Filler.Replace(next,"");
            }
            q = Courtesy.Replace(q,"");
            q = Stumble.Replace(q,"");
            var informal=Informal.Match(q);
            if(informal.Success)
            {
                string item=informal.Groups["thing"].Value;
                string plain;
                if(CommonMisspellings.TryGetValue(item,out plain))item=plain;
                string action;
                if(targets.TryGetValue(item,out action) &&
                    (action.StartsWith("open ",StringComparison.Ordinal) || action.StartsWith("show off ",StringComparison.Ordinal)))
                    return action;
            }
            if (Fragment.IsMatch(input) && Aim.IsMatch(q)) return "";
            if (Cut.IsMatch(q)) return "";
            if (q=="show off") return showcaseOnly ? "" : "play the showreel";
            var match = Request.Match(q);
            if (!match.Success) return null;
            var verb = match.Groups["verb"].Value;
            var target = Filler.Replace(match.Groups["target"].Value,"");
            if (verb=="give" || verb=="fire")
            {
                string suffix = verb=="give" ? " a spin" : " up";
                if (!target.EndsWith(suffix,StringComparison.Ordinal)) return null;
                target = target.Substring(0,target.Length-suffix.Length);
            }
            if (target.StartsWith(verb+" ",StringComparison.Ordinal) && !targets.ContainsKey(target))
                target = target.Substring(verb.Length+1);
            target = Article.Replace(target,"").Replace("-"," ");
            string spelling;
            if(CommonMisspellings.TryGetValue(target,out spelling))target=spelling;
            string result;
            if (targets.TryGetValue(target,out result))
            {
                // "Show me my reminders" asks for their contents, whereas
                // "Demo calendar" opens a view. Preserve the daily briefing
                // when the user asks for their own agenda.
                if (verb=="show me" && (target=="calendar" || target=="diary" || target=="reminders" || target=="agenda"))
                    return q.EndsWith(" my agenda",StringComparison.Ordinal) ? "show me my agenda" : "list reminders";
                // Preserve direct app launches, existing in-scene commands,
                // scoped files and active tools. Extra navigation aliases are
                // for Personal pages only.
                if (Navigation.IsMatch(verb))
                {
                    if (!result.StartsWith("open ",StringComparison.Ordinal) ||
                        !PersonalToolInfo.All.Any(p=>string.Equals(p.Title,result.Substring(5),StringComparison.OrdinalIgnoreCase)))
                        return null;
                }
                return result;
            }
            // Unrecognised variants cannot borrow a generic "show off" public
            // research route or turn into an app launch. Preserve the original
            // variable-slot requests (places, comparisons, CAD and research).
            if (showcaseOnly && !Navigation.IsMatch(verb)) return "";
            if (!Navigation.IsMatch(verb) && verb!="show off" && verb!="show me")
            {
                if (Overlap.IsMatch(target) || targets.Keys.Any(k=>k.StartsWith(target,StringComparison.Ordinal)) ||
                    verb=="give it a spin" || verb=="fire it up" || verb=="flaunt" || verb=="parade" ||
                    verb=="showoff" || verb=="show of") return "";
                return null;
            }
            if (verb=="show off" || verb=="show me")
            {
                if (Overlap.IsMatch(target) || target.EndsWith(" and") || target.EndsWith(" then") ||
                    targets.Keys.Any(k=>k.StartsWith(target,StringComparison.Ordinal)) ||
                    target.Split(new[]{" and "},StringSplitOptions.None).Count(targets.ContainsKey)>1 ||
                    Regex.IsMatch(target,@"^(?:films|stories|stock|cad|movies|inventory|workshop stock) (?:and|plus|but|as well|or|please|show|display|reveal|demo|delete|launch|open|start|close|run)\b"))
                    return "";
            }
            return null;
        }
    }
}
