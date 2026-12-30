using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal enum PersonalTool
    {
        Corrections, Checks, Microphone, Interruptions, Heard, Recap, Phone, Files, Screen,
        Films, Progress, Revision, Inventory, Pack, Measure, Dimensions, Turntable, Displays, Captions
    }

    // One set of view names for the command guide, Settings search, voice and keyboard.
    // Opening a view never starts capture, grants access or marks a check as passed.
    internal sealed class PersonalToolInfo
    {
        internal readonly PersonalTool Key;
        internal readonly string Group, Title, Aliases, Hint, Example;
        internal PersonalToolInfo(PersonalTool key, string group, string title, string aliases, string hint, string example)
        {
            Key=key; Group=group; Title=title; Aliases=aliases; Hint=hint; Example=example;
        }
        internal string Names { get { return Title.Replace("-"," ").ToLowerInvariant()+"|"+Aliases; } }
        public override string ToString() { return Title; }

        internal static readonly PersonalToolInfo[] All = {
            new PersonalToolInfo(PersonalTool.Microphone,"Voice","Microphone calibration","calibrate microphone|mic calibration","Choose an input and balance the level against the room.","Open microphone calibration"),
            new PersonalToolInfo(PersonalTool.Interruptions,"Voice","Interruption practice","stop practice|interruption controls","Adjust how readily Ronin responds and time a spoken stop.","Open interruption practice"),
            new PersonalToolInfo(PersonalTool.Heard,"Voice","Heard phrases","heard history|heard phrases history|hearing history","Review recent voice turns and opt into short, temporary replays.","Show heard phrases"),
            new PersonalToolInfo(PersonalTool.Corrections,"Voice","Phrase corrections","corrections|personal dictionary","Teach a correction after a misheard phrase. Review it before saving.","I said orcas"),
            new PersonalToolInfo(PersonalTool.Captions,"Voice","Reply captions","floating replies|floating reply captions","Keep replies visible over other windows while sound is muted.","Show reply captions"),
            new PersonalToolInfo(PersonalTool.Checks,"Personal","Guided checks","personal checks|testing checklist|guided testing checklist","Record your own results for this build. Start with seven essentials or try all 19 personal tools.","Open my testing checklist"),
            new PersonalToolInfo(PersonalTool.Recap,"Personal","Away recap","while you were away|while i was away","Catch up on reminders, updates and finished work.","What did I miss?"),
            new PersonalToolInfo(PersonalTool.Phone,"Personal","Phone companion","iphone companion|phone link","Pair a private phone browser and review its requests here.","Open phone companion"),
            new PersonalToolInfo(PersonalTool.Files,"Personal","Find by description","description search|file finder","Find a document in a folder you choose by subject and date.","Find that welding assignment from October"),
            new PersonalToolInfo(PersonalTool.Screen,"Personal","Window conversation","screen conversation|live screen conversation","Choose a window and ask questions about its current contents.","Open screen conversation"),
            new PersonalToolInfo(PersonalTool.Displays,"Personal","Display layouts","monitor layouts|monitor aware layouts","Remember window positions for each combination of displays.","Open display layouts"),
            new PersonalToolInfo(PersonalTool.Films,"Library","Film library","movie library|local films|local film library","Choose a local collection and carry on from your last scene.","Open my film library"),
            new PersonalToolInfo(PersonalTool.Progress,"Library","Spoiler tracker","spoiler settings|reading progress|show progress","Set a spoiler boundary for a show or comic as you go.","I'm on season 2 episode 4 of The Expanse"),
            new PersonalToolInfo(PersonalTool.Revision,"Library","Revision coach","engineering quiz|spoken revision coach","Practise engineering with worked answers or try an offline quiz on fiction, sport or science.","Quiz me on engineering"),
            new PersonalToolInfo(PersonalTool.Inventory,"Workshop","Workshop inventory","inventory|materials inventory","Keep track of stock, offcuts, fixings, tools and locations.","Open workshop inventory"),
            new PersonalToolInfo(PersonalTool.Pack,"Workshop","Build packs","build pack|cad to build packs|cad build pack","Export drawings, a parts list and an assembly sequence from your model.","Open build packs"),
            new PersonalToolInfo(PersonalTool.Measure,"Workshop","3D measurements","measurements|measurement tool|3d measurement tool","Measure model distances and inspect gaps between parts.","Open measurements"),
            new PersonalToolInfo(PersonalTool.Dimensions,"Workshop","CAD sliders","live cad sliders|dimension sliders","Preview a parameter change before creating a revision.","Open CAD sliders"),
            new PersonalToolInfo(PersonalTool.Turntable,"Workshop","Turntable export","turntable|turntable exports","Make a rotating GIF of the current Workshop model.","Open turntable export")
        };
        internal static PersonalToolInfo Find(PersonalTool key) { return All.Single(x=>x.Key==key); }
        internal static string Request(string text)
        {
            string t = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).Trim().TrimEnd(' ','.','?','!')).Replace('’','\'');
            return Regex.Replace(t,@"^(?:(?:hey )?ronin[ ,]+)?(?:please[ ,]+)?(?:(?:can|could|would) you (?:please )?)?", "", RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
    }
}
