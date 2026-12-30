using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private ToolStripMenuItem orbStyles;
        private readonly OrbDraw draw = new OrbDraw();
        internal static readonly string[] StyleNames = { "Golden orbit", "Classic", "Galaxy purple", "JARVIS blue", "Aurora tide",
            "Eclipse", "Prism", "Helix", "Pulsar", "Stardust" };

        internal static string Countdown(DateTime now, System.Collections.Generic.IEnumerable<ScheduledItem> items, string name)
        {
            // "Work" must not select "homework", or "class" select "classical".
            var title = name == null ? null : new Regex(@"\b" + Regex.Escape(name) + @"\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var item = items.Where(i => !i.Timer && i.DueUtc >= now &&
                (title == null || title.IsMatch(i.Message)))
                .OrderBy(i => i.DueUtc).FirstOrDefault();
            if (item == null) return name == null ? "There are no upcoming reminders in your calendar." :
                "I couldn't find an upcoming calendar entry for " + name + ".";
            var span = item.DueUtc - now;
            string delay = span.TotalMinutes < 1 ? "less than a minute" :
                string.Join(" ", new[] { Unit(span.Days,"day"), Unit(span.Hours,"hour"), Unit(span.Minutes,"minute") }
                    .Where(x => x != null));
            return item.Message.Trim().TrimEnd('.') + " is in " + delay + ", " +
                item.DueUtc.ToLocalTime().ToString("dddd d MMMM 'at' HH:mm",CultureInfo.GetCultureInfo("en-GB")) + ".";
        }

        private static string Unit(int count, string unit)
        {
            return count == 0 ? null : count + " " + unit + (count == 1 ? "" : "s");
        }

        private bool TryEverydayShortcut(string text, CommandSource source)
        {
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('.', '?', '!').ToLowerInvariant().Replace('’', (char)39));
            phrase = Regex.Replace(phrase, @"^(?:(?:hey )?" + RoninIdentity.Key + @"[, ]+)?(?:please )?(?:(?:can|could|would) you (?:please )?)?", "");
            var now = DateTime.UtcNow;
            string reply = draw.Answer(text, lastReply, now, core.ShowPick)
                ?? ReadingTime.Answer(phrase, orbFiles, activeOrbSlot)
                ?? LeaveBy.Answer(phrase, now, () => settings == null ? null : settings.ListScheduled());
            if (reply == null) reply = OtherEverydayShortcut(phrase, source);
            if (reply == null) return false;
            Append("You", text, ink);
            ReportLocalReply(reply, source);
            return true;
        }

        private const string ThemePrefix =
                @"\A(?:(?<direct>(?:make|turn|change|set) (?:your ?self|(?:the |my |your )?(?:orb|theme|colou?r))(?: to| into)?|turn|go)" +
                @"|switch to|use|change to|(?:change|set) (?:the |my |your )?orb style to) (?:the )?";
        private static readonly Regex ThemeCommand = new Regex(ThemePrefix +
                @"(?<design>triangle|golden orbit|gold|classic|galaxy purple|purple|blue|jarvis blue|blue jarvis|jarvis|aura|aurora|aurora tide|aura tide|eclipse|prism|helix|pulsar|stardust|star dust)(?: orb| theme| mode)?\z");
        private static readonly Regex SpokenDesign = new Regex(ThemePrefix +
            @"(?<sound>try angle|golden ?obit|palsa|start dust|an? eclipse|a raw re ?tide|a roar a ?tide|a roll or (?:a )?tide|ororityd|arorotide|or ora ?tide)(?: orb| theme| mode)?\z");

        private static Match ThemeIntent(string phrase,bool speech)
        {
            // Resolve a misheard name only in an entire, explicit appearance
            // command. Drafts, chat, searches and the wake decoder stay literal.
            Match match=ThemeCommand.Match(phrase);
            if(match.Success || !speech || phrase.Length>80)return match;
            var heard=SpokenDesign.Match(phrase).Groups["sound"];
            if(!heard.Success)return match;
            string name;
            switch(heard.Value)
            {
                case "try angle":name="triangle";break;
                case "golden obit":case "goldenobit":name="golden orbit";break;
                case "palsa":name="pulsar";break;
                case "start dust":name="stardust";break;
                case "a eclipse":case "an eclipse":name="eclipse";break;
                default:name="aurora tide";break;
            }
            return ThemeCommand.Match(phrase.Substring(0,heard.Index)+name);
        }

        private string OtherEverydayShortcut(string phrase, CommandSource source)
        {
            string reply = DockCommand(phrase);
            if (reply != null) return reply;
            if (source == CommandSource.Voice && Regex.IsMatch(phrase, @"^(?:give me,? )?make (?:a )?sub ?play$"))
                return AddressLine("I didn’t catch that, sir. Could you say it again?");
            // Direct colour requests must also release a previously pinned colour.
            var theme = ThemeIntent(phrase,source==CommandSource.Voice);
            var query = Regex.Match(phrase, @"^how (?:long|much time) (?:until|till|before) (?:my )?(?:next )?(appointment|reminder|calendar event|college|work|class|meeting|exam|training)$");
            if ((source == CommandSource.Voice || source == CommandSource.Desktop) &&
                Regex.IsMatch(phrase, @"^(?:(?:start|enter|enable|turn on|stop|end|exit|turn off) )?celebration mode$|^(?:let's |lets )?celebrate$"))
            {
                bool stop = Regex.IsMatch(phrase, @"^(?:stop|end|exit|turn off) ");
                core.Celebrate(!stop);
                reply = stop ? "Celebration over." : AddressLine("A little fanfare, sir. Well earned.");
            }
            else if (theme.Success && orbStyles != null)
            {
                string key = theme.Groups["design"].Value;
                if (key == "triangle")
                {
                    ChooseAppearance(core.Design, OrbDesign.Classic);
                    return "Triangle is active.";
                }
                int index = Array.FindIndex(StyleNames, x => x.Equals(key.Replace("star dust","stardust"), StringComparison.OrdinalIgnoreCase));
                if (index < 0) index = key.StartsWith("aur",StringComparison.Ordinal) ? 4 : key.Contains("jarvis") || key == "blue" ? 3 : key.Contains("purple") ? 2 : key == "classic" ? 1 : 0;
                if (theme.Groups["direct"].Success || colourOverride == OrbDesign.Classic || key.StartsWith("aur",StringComparison.Ordinal)) ChooseAppearance((OrbDesign)index, null);
                else orbStyles.DropDownItems[index].PerformClick();
                reply = StyleNames[index] + " is active.";
            }
            else if (query.Success && settings != null)
            {
                string key = query.Groups[1].Value;
                try { reply = Countdown(DateTime.UtcNow, settings.ListScheduled(),
                    key == "appointment" || key == "reminder" || key == "calendar event" ? null : key); }
                catch (Exception ex) { if (!Program.IsStorageError(ex)) throw; reply = "I couldn't read your calendar."; }
            }
            else if (Regex.IsMatch(phrase, @"^(?:what's playing(?: right now)?|what is playing(?: right now)?|what (?:song|track) is playing(?: right now)?|what am i listening to(?: right now)?|name this song)$"))
            {
                reply = mediaVisible && !string.IsNullOrWhiteSpace(mediaTitle.Text) ?
                    "Your player shows " + (mediaSpokenTitle ?? mediaTitle.Text) + "." :
                    "Windows isn't reporting a track title at the moment.";
            }
            else return null;
            return reply;
        }
    }
}
