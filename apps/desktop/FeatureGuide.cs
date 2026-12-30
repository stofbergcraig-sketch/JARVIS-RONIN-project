using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // The title is searchable too. Only examples are copied, never executed.
        internal static readonly string[] Guide = new string[] {
            "Assignment checker   /   Drop brief first, then draft|Check my assignment",
            "Assignment gaps|What am I missing from my assignment?",
            "Switch the assignment brief|Check my assignment with file two as the brief",
            "Movie mode|I'm watching a film",
            "Quiet timer|Movie mode for an hour and a half",
            "Quiet time remaining|How long is left in movie mode?",
            "Extend a movie timer|Add 15 minutes to movie mode",
            "Restore speech|Movie mode off",
            "Music visualiser   /   choose a WAV or connect Windows output|Show off this song",
            "Dynamic wallpaper   /   local preview only|Change my environment",
            "Local files   /   Choose a project folder for this view|Open file browser",
            "Find a document by name inside an approved search folder|Bring up the test file in projects",
            "Local files   /   Expand the chosen preview|Open the first file",
            "Local files   /   Find a passage in the preview|Highlight torque",
            "Local files   /   Inspect two documents or pictures side by side|Compare the first two",
            "Local files   /   Review before opening Explorer|Show in folder",
            "Captions   /   Open subtitles or a local WAV, then pin or follow a player|Show live captions",
            "Translate WAV speech   /   on this PC, automatically into English|Translate audio into English",
            "Translate selected captions locally, with the Spanish pack|Translate subtitles into Spanish",
            "Switch back without losing your place|Show original subtitles",
            "Close the caption overlay and discard the text|Stop captions",
            "Save music|Save that song",
            "Music memory|Show my music memory",
            "Saved songs|Show my saved songs",
            "Saved music by day|What songs did I save yesterday?",
            "Music last night|What was that song I liked last night?",
            "Remove music|Forget saved song 2",
            "Brave · open a site|Say “Open Brave and go to YouTube” or “Open BBC dot co dot UK in Brave”.",
            "Brave · copied link|Copy one HTTPS link. Say “Open this website”. Check the address, then say “Open it once” or “Cancel”.",
            "Website watch|Track Letterboxd",
            "Watch for a phrase   /   Choose Open, then Watch|Track IMDb for coming soon",
            "Website watch status|Has the page changed?",
            "Stop website watch|Stop watching the website",
            "Website alerts|Watch changes while the window stays open or minimised.",
            "Website by URL|Track https://example.org/",
            "Website presets|Choose IMDb, Google or Trainline, open a page, then Watch.",
            "Watch a phrase|Settings > Daily tools > Website watch. Enter a phrase before Watch.",
            "Hands-free|Say \u201cHey " + RoninIdentity.Spoken + "\u201d, wait for the cue, then ask.",
            "Talk / dictation|F8 to talk or Shift+F8 to dictate",
            "Interrupt a reply|Say “Stop” or click Stop during speech to silence it and keep your task running. Say “Oi” or “Hang on”, or press F8, to speak next.",
            "Mute both|Ctrl+M toggles the microphone and speech.",
            "Repeat the answer|Please repeat that",
            "Mic test|Test your ears",
            "Practise interruptions|Test interruptions",
            "Calendar|What's on my calendar this week?",
            "Calendar by voice|Read out tomorrow\u2019s calendar",
            "Plans|How busy am I next Tuesday?",
            "Reminder|Remind me tomorrow at 9 am to pack my bag",
            "Countdown|How long until college?",
            "Travel time|When should I leave for college if it takes 20 minutes?",
            "Live trains|Next trains from Brighton to London Victoria",
            "Train countdown|How long until the next train from Brighton to London Victoria?",
            "Train platform|Which platform does the next train from Brighton to London Victoria leave from?",
            "Arrival estimates|When will I get to Reading on the next train from London Paddington?",
            "Booked train times|Scheduled trains from Reading to London Paddington",
            "System monitor|Show me my system · Show startup checks · Skip intro. Samples run while System is open. Allow RAM readings separately.",
            "Local link   /   Same PC only|Open local link. Pair a browser from Mission control with a short-lived code. Text and stop requests are off by default. No phone, LAN access or voice.",
            "Disconnect a paired browser|Say “Disconnect local link” or close Mission control. Jobs continue.",
            "Studio · Concept map|Show off how a computer works",
            "Studio · Bearing cross-section|Dissect a bearing",
            "Studio · Editable wall bracket|Show off a wall bracket",
            "Studio · Review an editable copy in FreeCAD|Open this model in FreeCAD",
            "Studio · Review an animation in Blender|Open this animation in Blender",
            "Offline · Word meanings|What does knackered mean?",
            "Offline · Plain English|Translate slang: ngl that laptop is dodgy",
            "Offline · Synonyms|Give me another word for automobile",
            "Offline · Opposites|What is the opposite of quiet?",
            "Offline · Informal language|What does what's up mean in slang?",
            "Offline · Chemical elements|What is the symbol for aluminium?",
            "Offline · Race results|Who won the 2024 British Grand Prix?",
            "Offline · Check a reference|What's your source?",
            "Offline · Geography|Which country is Kyoto in?",
            "Offline · Quiz|Quiz me on science",
            "Studio · Browse the assembly catalogue|Show the model catalogue",
            "Studio · Aircraft systems|Show off an aeroplane and explode it",
            "Studio · Jet engine stages|Show off a jet engine and explode it",
            "Studio · Inside a V8|Show me an exploded view of a V8",
            "Studio · 3D reference study|Show off an acoustic guitar",
            "Studio · Match the current preview|Now make it in Blender",
            "Studio · Car components|Show off a car engine and explode it",
            "Studio · Keyboard layers|Show off a keyboard and explode it",
            "Studio · FreeCAD study|Make me a brake disc in Free CAD",
            "Studio · Blender animation|Make me a mouse in Blender",
            "Studio · Offline concept map|Show off a computer",
            "Studio · Mechanical pen|Show off a mechanical pen and explode it",
            "Studio · Exploded drinks can|Show off a can of Coke and explode it",
            "Studio · Gearbox   /   Next shows the moving gears|Show off a gearbox",
            "Studio · Porsche transmission   /   illustrative model|Show off a Porsche transmission",
            "Studio · Inspect the model|Scan the model",
            "Studio · See inside the housing|X-ray mode",
            "Studio · Explode a design|Explode it to 35 percent",
            "Studio · Reassemble the parts|Reassemble it",
            "Studio · Return to the last assembly|Go back to the workshop",
            "Studio · Save a Blender project|Save the animation",
            "Studio · Globe|Take me to Tokyo",
            "Studio · Illustrative flight|Show me a flight from London to Tokyo",
            "Studio · Real sources   /   public web search|Find me a real one online",
            "Studio · Picture search|Bring up pictures of aluminium",
            "Studio · Compare two boards|Compare Raspberry Pi 4 and Raspberry Pi 5",
            "Studio · Replay the scene|Replay the scene",
            "Studio · Close the scene and keep the work|Clear the deck",
            "Studio controls|Pause and Resume control the scene. Stop speaking silences narration. Cancel task stops one job. Stop all tasks also cancels queued jobs.",
            "Studio sources|Public lookups use the web. Review links before opening them. Say “Show that again” to replay a scene.",
            "System readings|Show me my system",
            "Review active jobs|Mission control",
            "Page and window help|Guide me through this page · Take over Calculator. Pick the intended window in Phantom. No action runs just from opening it.",
            "Mission control|Tasks → Mission control. See jobs and local model use. Proactive notices are optional. Say “Pause proactive mode” or “Resume proactive mode”.",
            "Workshop pack|Prepare a workshop pack · Pause workshop pack · Resume workshop pack · Cancel workshop pack. Each design is checked before moving on. Open a saved model in Mission control.",
            "Morning briefing|Brief me · or choose Settings → Daily tools → Brief me now for today's agenda, priority and tasks.",
            "Weather / priorities|Settings > Daily tools > Morning briefing",
            "List reminders|List reminders",
            "Calendar window|Tasks > This week",
            "Save one reminder|Calendar > select a future reminder > Save .ics… (Ctrl+S). Only the title and time go into a local calendar file.",
            "Time|What time is it?",
            "Timer|Set a timer for 10 minutes",
            "Clear my screen|Say “Clear my screen” to minimise eligible windows. Say “Restore my screen” to bring them back during this session.",
            "Calendar conflicts|Check my calendar for conflicts tomorrow",
            "Evening briefing|Completed reviews, pending decisions, tomorrow’s reminders, saved priority and unfinished tasks.",
            "Calendar overlaps|Check my calendar for conflicts tomorrow. Add “for 45 minutes” to a reminder title for an estimated end time.",
            "Parallel requests|Compare these files, check Tuesday and play music",
            "Wait for checks|Check RAM and calculate 4 * 7 then check CPU",
            "Teach a routine|Teach " + RoninIdentity.Spoken + " study time. Demonstrate two to five supported actions. Review lesson, then Save lesson.",
            "Pilot and Phantom|Open Pilot for Calculator on screen two on the left. Move the mouse more than 15 pixels to take over.",
            "Explain an error|Explain this error. Pick a display and draw around the message.",
            "Read a screen selection|Translate selected screen text, or Identify this part. Select the exact area to inspect.",
            "Screen guide|Walk me through this. Select the visible instructions. Say “Step complete” after each action. Select again if the screen changes.",
            "End screen guide|Say “End screen guide” to finish. Clear the attachment to remove the image.",
            "Website research|Website watch > Find menus or Find offers. Check the address and open the results. Add a selection on each page, then Compare sources.",
            "Private website checks|Use Take over and Resume in Website watch. Open Findings for private results.",
            "Workshop measurements|Forge > Drawing > Compare span. Match the view and units to the model.",
            "Editable drafts|Document Studio > Draft report or Draft slides. Review the generated sections before saving.",
            "Plot measurements or frame times|Document Studio → Plot CSV. Select a numeric series or a PresentMon export with MsBetweenPresents for one process.",
            "Select a window|In Pilot, choose an app and display, then Inspect window. Review each action.",
            "Numbered controls|Highlight 3 · Explain 3 · Click four",
            "Pointer help|Point and ask",
            "Type in a blank field|Inspect Notepad in Pilot, then say “Dictate first draft”. Review before applying.",
            "Busy Room|Voice settings → Listening → Busy Room. Read the three enrolment lines. Stop remains available to everyone.",
            "Daily planner|Open my daily planner",
            "Workout time|Open workout planner",
            "Personal facts|Open personal wiki",
            "Source of a fact|Show saved fact tea · How do you know?",
            "Project memory|Show project notes for Engine",
            "Working notes|Open working notes",
            "Scheduled checks|Open schedule manager",
            "Scheduled results|Show activity timeline",
            "Work updates|Tasks > Work updates. Choose up to two local Jira or customer support CSV or TSV exports for one digest.",
            "Read-only email brief|Tasks > Work updates. Choose a mail CSV or TSV with read status. Daily checks run while open. No inbox access.",
            "Connector catalogue|Work updates > Connector catalogue. Choose, pause or resume each local export. Online accounts are disconnected.",
            "Pending decisions|Open decision inbox. Review blocked work, sign-ins and website requests held for later.",
            "Change a deadline|Move the deadline for College to 21 December 2027. Use the exact schedule name.",
            "Website review|Check the destination and search terms before choosing Open once, Review later or Cancel.",
            "Session activity|Open the Observatory. Select a task to see its result.",
            "Wait for a download|Attachments → Wait for a download. Pick the .crdownload or .part file. Stop cancels the wait and leaves the browser alone.",
            "Voice and detail preferences|Assistant settings → Chat (Conversation) → Personal instructions.",
            "Assistant settings|Chat for reply style, Appearance for cinematic research, Project for tools and bookmarks, Tasks for recent work, Exchanges for saved chats and Ledger for notes.",
            "Voice settings|Open Source, mic & greeting. Listening includes wake words, Busy Room and interruptions. Speech uses only the verified local HERMES voice.",
            "Capacity|Show usage and capacity",
            "Second opinion|Describe your plan, then ask “What’s the catch?” or “What am I missing?”",
            "First step|Describe the job, then ask “Where would you start?” for one practical step.",
            "Engineering perspectives|Ask the council: should I use steel or aluminium for a bracket?",
            "Forge views|Front view · Side view · Top view · Explode assembly · Reset view",
            "Preview geometry|Preview width 120 mm. Review before saving a new OBJ.",
            "Drawings and parts|Open the Forge. Use a drawing or saved photo to inspect labels and catalogue parts.",
            "Editable Word, spreadsheet or slides|Open document studio",
            "Search spoken words|Search a video. Choose a local MP4 or WebM with SRT or VTT captions.",
            "Compare prices and menus|Website watch → highlight price and delivery or rating and miles → Add selection on each page → Compare sources.",
            "Price exception|Website watch → Phrase → below £300. Use a page with a single unambiguous price.",
            "Break countdown|Take a five-minute break",
            "Focus countdown|Lock in for 45 minutes. Routine reminders wait while focus is active.",
            "Pause or resume a countdown|Pause focus timer · Resume focus timer",
            "Check or cancel a countdown|How long is left on my break? · Cancel break timer",
            "Button hover effects|Settings → Hover cycles through Liquid Fill, Impact Ripple, Light Sweep, Iris, Underline and Off.",
            "Move the minimalist orb|Drag its grip, or use Normal to return to the mini-player.",
            "Codex handoff|Prepare a Codex brief. Use Project to open a local folder. Review and copy the brief yourself.",
            "Review tests|In Codex handoff, choose Review tests and select up to three local reports. Confirm to add test counts to the draft.",
            "Clipboard preview|Say “Calculate my clipboard”, “Tidy my clipboard” or “Explain my clipboard”. The preview stays local.",
            "Voice HUD|Settings → Controls / Functions shows a compact voice indicator. Preview it without recording.",
            "Read an error|Read this error",
            "Next visible step|What do I click next?",
            "Active window labels|Inspect the active window",
            "Last local route|Which model did you use?",
            "Screen Guide|Enable it in Controls / Functions. Press your shortcut, point or drag, then ask a question. Escape clears the highlight.",
            "Pause and resume|Stopping speech leaves tasks running. Say “Hey " + RoninIdentity.Spoken + ", go on” to resume. “Cancel that” targets pending work.",
            "Search saved exchanges|Search my saved conversations for engineering. " + RoninIdentity.Display + " searches explicitly saved exchanges in Settings.",
            "Engineering viewer|Open the Forge. Open an OBJ assembly to orbit, zoom, select parts and explore the Explode slider.",
            "Resume an interrupted reply|Type “Go on” or use Talk. " + RoninIdentity.Display + " resumes the unfinished sentence or replays the clip if timing is uncertain.",
            "Changed headset or microphone|If Windows changes the default microphone, press F8 to talk using the new input.",
            "Adaptive speaking|Open voice settings and enable slower speech for dates, times and technical details.",
            "Active timers|List timers",
            "Capture a thought|Catch that, check the college timetable",
            "Review inbox|Review my thoughts",
            "Turn into reminder|During inbox review, say \u201cMake it a reminder\u201d.",
            "Bookmark a task|Hold that thought",
            "Resume a task|Where was I?",
            "Step away|One sec, " + RoninIdentity.Spoken,
            "Return|I'm back",
            "Remember a detail|Remember that I prefer short replies",
            "Review memory|Open my memory ledger",
            "Save a conversation|Save this exchange",
            "Correct my last question|In an empty message box, press Alt+Up to edit a previous question. Alt+Down moves forward. Nothing sends until you press Enter.",
            "Search 15 messages|Ctrl+F opens Find in conversation.",
            "Files and images|Drop up to four files on the orb, including in Minimalist.",
            "Compare up to four files|Compare these, compare all four or clear both attachments",
            "Word count|How many words is the file?",
            "Reading time|How long to read both of these files aloud?",
            "Word target|How many more words do I need to reach 1,500?",
            "Draft lengths|Which draft is longer?",
            "Presentation timing|Will this fit in a five-minute presentation?",
            "Custom speaking pace|Can I read this in 5 minutes at 120 words per minute?",
            "File summary|Summarise both files",
            "Read attachment|Read this",
            "Save a file to inbox|Save this for later",
            "Select a screenshot|Take a screenshot",
            "Paste an image|Tasks > Attachments > Paste screenshot",
            "Private replies   /   Read aloud|Right-click the reply. With an online source, review private text before sharing it with Microsoft. Conversion stays local.",
            "View the last reply|Attachments > View last reply",
            "Detach a file|Remove file one",
            "Clear the orb|Clear attachments",
            "Image help|Drop a screenshot. Ask \u201cWhat does this warning mean?\u201d",
            "Hints|Give me a clue",
            "Sanity Check|Sanity check deleting files",
            "Tactical pause|I'm stuck",
            "Challenge an assumption|Challenge this: my database will scale linearly",
            "Find the first blocker|Triage this log",
            "Paste a long log|Paste multiple lines in the message box. Choose Draft fix or Breakdown. Close to discard.",
            "Session planner|Plan my next 45 minutes",
            "Walkthrough plan|Plan a walkthrough",
            "Review the current view|With a model, diagram, globe, comparison, research card or page guide open, ask for a walkthrough plan. Local suggestions are optional in Session planner settings.",
            "Project settings|Open project settings",
            "Tactical pause settings|Open tactical pause settings",
            "Show off settings|Open cinematic research settings",
            "Local project notes|Edit project context",
            "Current goal|Set my project goal to reduce startup time",
            "Immediate bookmark|Save session",
            "Record a milestone|Project update: I fixed the audio delay",
            "Plan a restart|The next step is testing a cold start",
            "Save three bullets|I'm done",
            "Resume a session|Where did we leave off?",
            "Remove a handoff|Forget session bookmark",
            "Decision support|Give me both takes on Wi-Fi or Ethernet",
            "Random choice|Pick between pizza, pasta or ramen",
            "Another choice|Pick again",
            "Coin toss|Flip a coin",
            "Calculator|What's the square root of 125?",
            "Conversions|Convert 100 knots to km/h",
            "Open up to four apps|Open Prime, Calculator, Netflix and Disney Plus",
            "Close an app|Close Netflix",
            "PC favourites|Use Edit in PC controls to replace shortcuts.",
            "Apps and folders|Settings > Local tools to approve a target",
            "RAM usage|What's using the most RAM?",
            "Monitor RAM|Monitor RAM for 15 seconds",
            "PC snapshot|Take a PC snapshot",
            "Compare PC status|What changed on my PC?",
            "Save a workspace|Save my workspace as study",
            "Undo a layout|Undo workspace",
            "Workspaces|Prepare the workspace",
            "Monitor layout|Settings > Daily tools > Workspaces",
            "Work chat|Tasks > Work chat. Voice draft records in the empty RONIN composer. Review it, then copy and paste into Work yourself.",
            "Work panel|Ctrl+Shift+W",
            "Routines|Routine help",
            "Saved routines|List routines",
            "Action preview|Show me what you're about to do",
            "Windows volume|Lower the volume by 15 percent",
            "Voice volume|Use the slider under the orb.",
            "Music reactive orb|React to music",
            "Disable music reaction|Stop reacting to music",
            "Now playing|What's playing right now?",
            "Playback|Use the music bar to pause, skip or seek.",
            "Music soundtrack|Suggest a song for studying",
            "Music recommendations|Recommend me five songs",
            "Film recommendation · review on Letterboxd|Open Letterboxd and recommend a film",
            "Explore a recommendation|Why the second one?",
            "Save a recommendation|Save song two",
            "Search for a recommendation|Find song two on YouTube in Brave",
            "More recommendations|Three more please",
            "Fold PC controls|Hide PC controls",
            "Expand PC controls|Show PC controls",
            "CAD demonstration|Make a bearing in CAD and explode it",
            "Engineering showreel|" + RoninIdentity.Spoken + ", show off",
            "Inspect the current assembly|Inspect this",
            "Cinematic research|Show off your research skills on aluminium",
            "Read the article|During a film, select Read to see the extract and credits. Select Film to go back. Esc closes either view.",
            "Browse research|Next picture",
            "Look up the open CAD demo|Research this design",
            "Check the official release archive|Find the latest Blender version",
            "Search public sources   /   Optional Exa in Project tools|Search public sources for ball bearings",
            "Website watch   /   A private guided read|Give me a tour of this page",
            "Guide the page   /   Back, pause, resume or stop tour|Next section",
            "Pause the slideshow|Pause slides",
            "Resume the slideshow|Resume slides",
            "Review the article|Open the source",
            "Search the web|Search the internet for aluminium alloys",
            "Rate a suggestion|I like that song",
            "Another suggestion|Another track",
            "Find a suggestion|Find that song",
            "Mini-player|Ctrl+Shift+M",
            "Minimalist orb|Select Minimalist. Ctrl+plus or Ctrl+minus resizes it.",
            "Orb gallery|Ctrl+G to preview a design. Apply sends its colour across the window. Reduce motion switches instantly.",
            "Orb colours|Settings > Orb effects > Orb colour",
            "Change the look|Switch to Triangle",
            "Living marble|Choose an emotion below to preview it.",
            "Dream settings|Open dream settings. Dream starts after five idle minutes with " + RoninIdentity.Display + " visible on display 1. Move the mouse continuously for over two seconds, click or press Esc to return.",
            "Find a setting by voice|Open microphone and dictation",
            "Feature guide|What can you do for me?",
            "Change the orb by voice|Switch to Aura",
            "Change the theme colour|Make yourself blue",
            "Voice controls|Open voice settings",
            "Timers menu|Open timers",
            "ChatGPT Work|Open work chat settings",
            "Open your linked conversation|Connect to Work chat",
            "Today’s forecast|What’s the weather like today?",
            "Train time window|Trains from Brighton to London Victoria between 8 am and 9:30 am",
            "Commands for settings|Say Open followed by a page name, such as Open film protocols.",
            "Wake and reply|Say Hey " + RoninIdentity.Spoken + " and wait for a greeting, or ask your question in one go.",
            "Dream mode|Start dream mode",
            "Celebration|Start celebration mode",
            "Film protocols · Quick guide|List protocols",
            "Film protocols · Homecoming and Back in Black in Brave|" + RoninIdentity.Spoken + ", wake up. Daddy's home!",
            "Film protocols · AC/DC on YouTube in Brave|" + RoninIdentity.Spoken + ", play a tune",
            "Film protocols · Mic, voice and files|Run a systems check",
            "Film protocols · Enable voice HUD|Suit up",
            "Film protocols · Disable voice HUD|Stand down",
            "Film protocols · Preview workspace|Avengers, assemble!",
            "Film protocols · Daily agenda|Mission briefing",
            "Film protocols · Next reminder|Time to impact?",
            "Film protocols · Fireworks|Initiate house party protocol",
            "Film protocols · End fireworks|Party's over",
            "Boot sequence|Settings > Dream & startup > Animate startup greeting",
            "Find a setting|Press Ctrl+, and search for wake words, memory, voice, motion or another setting.",
            "Media preferences|Settings > Music and movies for your personal soundtrack, saved songs and movie mode.",
            "Voice and chat|Settings > Voice settings or Assistant settings",
            "Report a bug|Settings > Preview bug report",
            "Find a command|Ctrl+K to search examples and put one in the message box for review.",
            "This guide|Press F1 or say \u201cShow me your features\u201d."
        }.Concat(Hermes.Core.PersonalToolInfo.All.Select(info =>
            "Personal tools · "+info.Title+"   /   "+info.Hint+"|"+info.Example)).ToArray();

        // Titles refer to the F1 guide so editing an example updates both places.
        // Keep prose, multi-step instructions and keyboard shortcuts out of the composer.
        internal static string[] CommandExamples()
        {
            const string titles = "Assignment checker   /   Drop brief first, then draft|Assignment gaps|Movie mode|Quiet time remaining|" +
                "Mic test|Practise interruptions|Music memory|Saved music by day|Repeat the answer|Calendar|Plans|Reminder|Countdown|Live trains|Train platform|" +
                "List reminders|Time|Timer|Calendar conflicts|Daily planner|Workout time|Personal facts|Working notes|" +
                "Session planner|Walkthrough plan|Project settings|Tactical pause settings|Immediate bookmark|Show off settings|Local project notes|Resume a session|Find the first blocker|Challenge an assumption|Sanity Check|" +
                "System readings|Review active jobs|Music visualiser   /   choose a WAV or connect Windows output|Captions   /   Open subtitles or a local WAV, then pin or follow a player|" +
                "Open your linked conversation|Today’s forecast|Train time window|Film recommendation · review on Letterboxd|" +
                "Capacity|Engineering perspectives|Editable Word, spreadsheet or slides|Break countdown|Active timers|Review inbox|" +
                "Resume a task|Review memory|Compare up to four files|Word count|Reading time|Word target|File summary|Hints|Coin toss|" +
                "Calculator|Conversions|Open up to four apps|RAM usage|Monitor RAM|PC snapshot|Compare PC status|Workspaces|" +
                "Saved routines|Windows volume|Now playing|Music soundtrack|Music recommendations|Change the theme colour|Fold PC controls|Expand PC controls|CAD demonstration|Engineering showreel|Inspect the current assembly|Cinematic research|Browse research|Look up the open CAD demo|Pause the slideshow|Resume the slideshow|Review the article|Search the web|Dream mode|Celebration|Voice controls|Timers menu";
            var allowed = titles.Split('|');
            return Guide.Where(line => line.StartsWith("Film protocols · ",StringComparison.Ordinal) ||
                line.StartsWith("Studio · ",StringComparison.Ordinal) ||
                line.StartsWith("Personal tools · ",StringComparison.Ordinal) ||
                allowed.Contains(line.Split('|')[0]))
                .Concat(AppNames.SelectMany(name => new[] {
                    "PC controls · Open " + name + "|" + LaunchQuestion(name),
                    "PC controls · Close " + name + "|Close " + name
                })).ToArray();
        }

        private bool TryInsertCommand(string example)
        {
            if (closing || !command.Enabled || command.ReadOnly || command.TextLength != 0 ||
                hasTurn || launchRequest != null || VoiceIsActive) return false;
            if (orbActive) minimalBox.Checked = false;
            command.Text = example;
            command.SelectionStart = command.TextLength;
            return true;
        }

        private void FindCommand()
        {
            using (var form = UtilityWindow("Find a command",new Size(588,472)))
            {
                var layout = Grid(2,6);
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
                var title = MakeLabel(form,"Find a command",16,FontStyle.Bold,ink,ContentAlignment.MiddleLeft);
                layout.Controls.Add(title,0,0);
                layout.SetColumnSpan(title,2);
                var hint = MakeLabel(form,"Enter adds a draft. Review it before sending.",10,FontStyle.Regular,subdued,ContentAlignment.MiddleLeft);
                AddGuide(layout,form,example => {
                    if (TryInsertCommand(example)) form.DialogResult = DialogResult.OK;
                    else hint.Text = "Finish the current request or clear your draft first.";
                });
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,37));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,0));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
                layout.Controls.Add(hint,0,3);
                layout.SetColumnSpan(hint,2);
                var cancel = MakeButton("Cancel",false);
                cancel.DialogResult = DialogResult.Cancel;
                layout.Controls.Add(cancel,0,5);
                form.CancelButton = cancel;
                form.Controls.Add(layout);
                form.ResumeLayout(true);
                if (form.ShowDialog(this) == DialogResult.OK) command.Focus();
            }
        }

        private void AddGuide(TableLayoutPanel layout, Form form, Action<string> insert = null)
        {
            var search = new TextBox { Name = "FeatureSearch", AccessibleName = "Search features and examples",
                BackColor = surface, ForeColor = ink, Dock = DockStyle.Fill, MaxLength = 100 };
            var caption = new Label { Text = "Search features", TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Paper.Note, Dock = DockStyle.Fill };
            var rows = new ListBox { Name = "FeatureExamples", AccessibleName = "Feature examples", Dock = DockStyle.Fill,
                ForeColor = ink, BackColor = BackColor, IntegralHeight = false, BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawVariable };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(caption, 0, 1);
            layout.Controls.Add(new SettingsField(search,true), 1, 1);
            Paper.NativeDetail(rows);
            layout.Controls.Add(rows, 0, 2);
            layout.SetColumnSpan(rows, 2);
            var action = insert == null ? "Copy selected example" : "Insert command";
            var copy = MakeButton(action, insert != null);
            if (insert != null) form.AcceptButton = copy;
            layout.Controls.Add(copy, 1, 5);
            var ordered = (insert == null ? Guide : CommandExamples()).OrderBy(line => line.Split('|')[0],StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(line => line,StringComparer.Ordinal).ToArray();
            var headerFont = new Font(rows.Font,FontStyle.Bold);
            rows.FontChanged += delegate {
                var old=headerFont;
                headerFont=new Font(rows.Font,FontStyle.Bold);
                old.Dispose();
            };
            form.Disposed += delegate { headerFont.Dispose(); };
            Action filter = delegate {
                var words = search.Text.Split(new[] {' '},StringSplitOptions.RemoveEmptyEntries);
                rows.BeginUpdate();
                rows.Items.Clear();
                rows.Items.AddRange(ordered.Where(line => words.All(w => line.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (w.Equals("music",StringComparison.OrdinalIgnoreCase) && line.IndexOf("song",StringComparison.OrdinalIgnoreCase)>=0))).ToArray());
                if (rows.Items.Count > 0) rows.SelectedIndex = 0;
                rows.EndUpdate();
                caption.Text = (insert == null ? "Features" : "Commands") + "   ·   " + rows.Items.Count;
                copy.Enabled = rows.Items.Count > 0;
                copy.Text = copy.Enabled ? action : "No matches. Try another word.";
            };
            const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            rows.MeasureItem += (s,e) => {
                if (e.Index < 0 || e.Index >= rows.Items.Count) return;
                var parts = rows.Items[e.Index].ToString().Split('|');
                int width = Math.Max(80, rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 20);
                var box = new Size(width,Int32.MaxValue);
                int title = TextRenderer.MeasureText(e.Graphics,parts[0],headerFont,box,wrap).Height;
                int detail = TextRenderer.MeasureText(e.Graphics,parts[1],rows.Font,box,wrap).Height;
                e.ItemHeight = Math.Min(255,title + detail + 20);
            };
            rows.DrawItem += (s,e) => {
                if (e.Index < 0 || e.Index >= rows.Items.Count) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                var parts = rows.Items[e.Index].ToString().Split('|');
                SettingsSheet.SearchRow(e,selected,Paper.Ground);
                var rect = Rectangle.Inflate(e.Bounds, -10, -7);
                rect.Height = TextRenderer.MeasureText(e.Graphics,parts[0],headerFont,new Size(rect.Width,Int32.MaxValue),wrap).Height;
                const TextFormatFlags flags = wrap | TextFormatFlags.EndEllipsis;
                Color fg = selected && SystemInformation.HighContrast ? SystemColors.HighlightText : ink;
                TextRenderer.DrawText(e.Graphics,parts[0],headerFont,rect,fg,flags);
                rect.Y += rect.Height + 4;
                rect.Height = e.Bounds.Bottom - rect.Y - 4;
                var detail=selected || SystemInformation.HighContrast ? fg : Paper.Shade(190);
                TextRenderer.DrawText(e.Graphics,parts[1],e.Font,rect,detail,flags);
                e.DrawFocusRectangle();
            };
            search.TextChanged += delegate { filter(); };
            search.KeyDown += (s,e) => {
                if (rows.Items.Count == 0 || (e.KeyCode != Keys.Down && e.KeyCode != Keys.Up)) return;
                if (insert == null) rows.Focus();
                else rows.SelectedIndex = Math.Max(0,Math.Min(rows.Items.Count-1,rows.SelectedIndex+(e.KeyCode==Keys.Down ? 1 : -1)));
                e.SuppressKeyPress = true;
            };
            copy.Click += delegate {
                if (rows.SelectedItem == null) return;
                if (insert != null) { insert(rows.SelectedItem.ToString().Split('|')[1]); return; }
                try { Clipboard.SetText(rows.SelectedItem.ToString().Split('|')[1]); copy.Text = "Copied"; }
                catch (System.Runtime.InteropServices.ExternalException) { copy.Text = "Clipboard busy. Try again."; }
            };
            rows.SelectedIndexChanged += delegate { copy.Text = action; };
            rows.DoubleClick += delegate { copy.PerformClick(); };
            form.Shown += delegate { filter(); search.Focus(); };
        }
    }
}
