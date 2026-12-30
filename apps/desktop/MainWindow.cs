using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using VoicePolicy = Hermes.Platform.VoicePolicy;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow : Form
    {
        private readonly TurnSession session;
        private readonly SettingsStore settings;
        private readonly AssistantRuntime assistant;
        private readonly RedactedLog log;
        private readonly TextBox command;
        private readonly TranscriptView conversation;
        private readonly Label status;
        private readonly Button send, stop, calendar;
        private Button quick;
        private readonly Button settingsButton;
        private readonly ContextMenuStrip settingsMenu;
        private readonly ToolStripItem toolsItem, assistantItem, voiceItem;
        private readonly Label mode, miniStatus;
        private readonly GradientHeader footer;
        private Guid previewTurn;
        private readonly object previewGate = new object();
        private readonly StringBuilder pendingPreview = new StringBuilder();
        private bool previewPosted;
        private readonly ToolStripMenuItem permission;
        private readonly CoreGraphic core;
        private readonly Font transcriptBody, transcriptHeading;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip trayMenu;
        private readonly ToolStripItem trayStop;
        private Icon icon;
        private readonly Timer scheduleTimer;
        private readonly Color ink;
        private Color subdued, surface, border, accent, accentFill, highlight;
        private bool allowed, closing, hasTurn, minimized, storageAvailable, logAvailable = true;

        internal MainWindow(TurnSession session, SettingsStore settings, bool allowed, RedactedLog log)
            : this(session, settings, allowed, log, null, null, false) { }

        internal MainWindow(TurnSession session, SettingsStore settings, bool allowed, RedactedLog log, AssistantRuntime assistant,
            WorkShortcut workShortcut, bool startInWorkPanel)
        {
            this.session = session;
            watch = new MemoryWatch(session, () => this.allowed && !closing);
            this.settings = settings;
            this.allowed = allowed;
            this.log = log;
            this.assistant = assistant;
            this.workShortcut = workShortcut;
            this.startInWorkPanel = startInWorkPanel;
            storageAvailable = settings != null;
            SuspendLayout();

            bool highContrast = SystemInformation.HighContrast;
            HermesTheme.Select(OrbDesign.Gold);
            bool styleUnavailable = false;
            try
            {
                if (settings != null)
                {
                    colourOverride = settings.OrbColour;
                    controlOptions = settings.GetControlOptions();
                    HermesTheme.Select(settings.OrbStyle, colourOverride);
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                styleUnavailable = true;
            }
            ink = Paper.Ink;
            subdued = Paper.Note;
            surface = Paper.Control;
            border = highContrast ? SystemColors.WindowText : HermesTheme.Line;
            accent = highContrast ? SystemColors.Highlight : HermesTheme.Amber;
            accentFill = highContrast ? SystemColors.Highlight : HermesTheme.Amber;
            highlight = highContrast ? SystemColors.HighlightText : HermesTheme.ActionInk;

            Text = RoninIdentity.Display;
            Name = "HermesWindow";
            BackColor = highContrast ? SystemColors.Window : HermesTheme.Canvas;
            ForeColor = ink;
            Font = new Font("Segoe UI", 11F);
            transcriptBody = new Font(Font.FontFamily, 12F);
            transcriptHeading = new Font(transcriptBody, FontStyle.Bold);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1100, 710);
            MinimumSize = new Size(790, 620);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            DoubleBuffered = true;
            icon = CoreGraphic.CreateIcon();
            Icon = icon;

            root = Grid(1, 4);
            root.Padding = new Padding(24, 8, 24, 12);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 121));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
            Controls.Add(root);

            header = new GradientHeader { ColumnCount = 7, RowCount = 2 };
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 103));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            compactCoreHost = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 7, 0) };
            miniCommandHost = new Panel { Dock=DockStyle.Fill, Margin=Padding.Empty };
            root.Controls.Add(miniCommandHost,0,2);
            brand = new HermesWordmark { Text = HermesTheme.AssistantName, Font = new Font(Font.FontFamily, 27, FontStyle.Bold),
                Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = ink };
            brand.AccessibleDescription = HermesTheme.Expansion;
            dockTips.SetToolTip(brand, HermesTheme.Expansion);
            brand.MouseDown += DragMiniPlayer;
            brand.BackColor = Color.Transparent;
            brand.TextAlign = ContentAlignment.MiddleLeft;
            headerIdentity = Grid(1, 2);
            headerIdentity.BackColor = Color.Transparent;
            headerIdentity.Margin = Padding.Empty;
            headerIdentity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            headerIdentity.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            headerIdentity.Controls.Add(brand, 0, 0);
            header.Controls.Add(headerIdentity, 0, 0);
            greeting = MakeLabel(GreetingForHour(DateTime.Now.Hour), 9, FontStyle.Regular, subdued, ContentAlignment.MiddleLeft);
            greeting.BackColor = Color.Transparent;
            greeting.UseMnemonic = false;
            greeting.SizeChanged += delegate {
                if (IsHandleCreated && !closing && !Disposing)
                    BeginInvoke(new Action(delegate { if (!closing && !IsDisposed) UpdateGreetingCaption(); }));
            };
            dockTips.SetToolTip(greeting, "F8   Talk     ·     Ctrl+M   Mute both");
            greeting.Margin = new Padding(2,0,0,0);
            greeting.MouseDown += DragMiniPlayer;
            headerIdentity.Controls.Add(greeting, 0, 1);
            status = MakeLabel("", 11, FontStyle.Bold, accent, ContentAlignment.MiddleRight);
            status.Name = "Status";
            status.AccessibleName = "Status";
            status.AccessibleRole = AccessibleRole.StatusBar;
            status.Margin = new Padding(0, 14, 12, 14);
            status.Padding = new Padding(8, 0, 9, 0);
            status.BackColor = Color.Transparent;
            status.Paint += Glass.Signal;
            status.MouseDown += DragMiniPlayer;
            header.Controls.Add(status, 2, 0);
            compactToggle = MakeButton("Mini-player", false);
            compactToggle.Dock = DockStyle.None;
            compactToggle.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            compactToggle.Height = 36;
            compactToggle.Margin = new Padding(0, 13, 0, 13);
            compactToggle.AccessibleDescription = "Switch to or from the compact window. Control, Shift and M.";
            compactToggle.Click += delegate { SetCompact(!compact); };
            header.Controls.Add(compactToggle, 4, 0);
            AddMiniPlayerControls();
            InitializeMediaPill();
            header.MouseDown += DragMiniPlayer;
            root.Controls.Add(header, 0, 0);

            body = Grid(3, 1);
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61));
            root.Controls.Add(body, 0, 1);

            console = Grid(1, 5);
            console.BackColor = BackColor;
            console.Padding = new Padding(16, 11, 16, 12);
            console.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            console.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            console.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            console.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            console.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            core = new CoreGraphic(highContrast ? accent : Color.FromArgb(253,164,50), border);
            core.GlassStage = true;
            core.SetDesign(HermesTheme.Design, colourOverride);
            InitializeOrbVolume();
            console.Controls.Add(orbStack, 0, 0);
            BuildDock();
            settingsMenu = HermesTheme.Menu();
            ((ToolStripMenuItem)settingsMenu.Items.Add("Find a setting…", null, delegate { FindSetting(); })).ShortcutKeyDisplayString = "Ctrl+,";
            AddSettingsHeading("Preferences");
            assistantItem = settingsMenu.Items.Add("Assistant settings", null, OpenAssistantSettings);
            voiceItem = settingsMenu.Items.Add("Voice settings", null, OpenVoiceSettings);
            personalEntry=settingsMenu.Items.Add("Personal tools…",null,delegate {OpenPersonalTool(PersonalTool.Checks);});
            personalEntry.Enabled=settings!=null && assistant!=null;
            settingsMenu.Items.Add("Controls / Functions", null, delegate { ShowFunctionControls(); }).Enabled = settings != null;
            settingsMenu.Items.Add("Audio controls", null, delegate { ShowAudio(settingsButton); });
            settingsMenu.Items.Add("Film protocols", null, delegate { ShowFilmProtocols(); }).Enabled = settings != null && assistant != null;
            AddSettingsHeading("Appearance");
            ((ToolStripMenuItem)settingsMenu.Items.Add("Orb gallery…", null, delegate { OpenOrbGallery(); })).ShortcutKeyDisplayString = "Ctrl+G";
            var effects = SettingsGroup("Orb effects");
            AddOrbStyleMenu(effects);
            AddEmotionMenu(effects);
            effects.Add("Celebration mode", null, delegate { core.Celebrate(!core.Celebrating); });
            AddLivingTools();
            AddSettingsHeading("PC and permissions");
            toolsItem = settingsMenu.Items.Add("Local tools", null, OpenLocalTools);
            permission = new ToolStripMenuItem("Allow RAM readings") {
                CheckOnClick = true, Checked = allowed, Enabled = storageAvailable
            };
            permission.CheckedChanged += ChangePermission;
            settingsMenu.Items.Add(permission);
            var changeShortcut = new ToolStripMenuItem("Change app shortcut") { DropDown = HermesTheme.Menu() };
            changeShortcut.DropDownItems.Add("Netflix…", null, delegate { ChangeAppShortcut("netflix"); });
            changeShortcut.DropDownItems.Add("Prime…", null, delegate { ChangeAppShortcut("prime"); });
            changeShortcut.DropDownItems.Add("Disney+…", null, delegate { ChangeAppShortcut("disney plus"); });
            settingsMenu.Items.Add(changeShortcut);
            AddSettingsHeading("Help");
            AddUtilityMenu();
            StyleSettingsMenu();
            settingsButton = MakeButton("", false);
            settingsButton.Name = "Settings";
            settingsButton.AccessibleName = "Settings";
            settingsButton.AccessibleDescription = "Preferences, appearance, daily tools, permissions and help. Press Ctrl+comma to search.";
            PaintSettingsIcon();
            settingsButton.Click += delegate { PresentMenu(settingsButton, settingsMenu); };
            var workActions = Grid(3, 1);
            workActions.Font = SystemFonts.MessageBoxFont;
            for (int column = 0; column < 3; column++)
                workActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            var openWork = MakeButton("Open Work", false);
            openWork.ForeColor = accent;
            ((DesktopButton)openWork).CompactLabel = "Work";
            openWork.Margin = new Padding(0, 5, 3, 2);
            openWork.Click += delegate
            {
                if (!OpenWork()) ShowState("Browser unavailable");
            };
            workActions.Controls.Add(openWork, 0, 0);
            var edge = MakeButton("Work panel", false);
            ((DesktopButton)edge).CompactLabel = "Panel";
            edge.Margin = new Padding(3, 5, 0, 2);
            edge.Click += delegate { ShowWorkPanel(); };
            workActions.Controls.Add(edge, 1, 0);
            calendar = MakeButton("Calendar", false);
            calendar.Margin = new Padding(3, 5, 0, 2);
            calendar.Click += OpenWeekCalendar;
            workActions.Controls.Add(calendar, 2, 0);
            console.TabIndex = 1;
            console.Controls.Add(workActions, 0, 4);

            compactCoreHost.Controls.Add(console);
            body.Controls.Add(compactCoreHost, 0, 0);

            chat = new ConversationGlass();
            chat.BackColor = highContrast ? BackColor : Glass.Smoke;
            chat.Padding = new Padding(15, 7, 15, 13);
            chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            chat.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            AddLaunchReview(chat);
            chat.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            chatTitle = Grid(2, 1);
            chatTitle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            undoColumn = new ColumnStyle(SizeType.Absolute, 0);
            chatTitle.ColumnStyles.Add(undoColumn);
            chatTitle.Controls.Add(new SectionCaption { Text="Conversation", AccessibleName="Conversation",
                AutoSize=false, Dock=DockStyle.Fill, Margin=Padding.Empty, TextAlign=ContentAlignment.MiddleLeft }, 0, 0);
            undoButton = MakeButton("Undo", false);
            undoButton.Margin = Padding.Empty;
            undoButton.Visible = false;
            undoButton.Click += delegate { Submit("Undo that"); };
            ((DesktopButton)undoButton).Quiet = true;
            chatTitle.Controls.Add(undoButton, 1, 0);
            chat.Controls.Add(chatTitle, 0, 0);
            conversation = new TranscriptView(() => assistant != null && assistant.Preferences.ReduceMotion)
            {
                Dock = DockStyle.Fill, Name = "Conversation", AccessibleName = "Conversation",
                Font = transcriptBody,
                BackColor = chat.BackColor, ForeColor = ink, BorderStyle = BorderStyle.None, Margin = new Padding(0),
                ReadOnly = true, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical,
                TabIndex = 1
            };
            // Keep reply commands within reach without duplicating controls across
            // the header and transcript. Reading shared text still requires a click.
            var replies = HermesTheme.Menu();
            var find = new ToolStripMenuItem("Find", null, delegate { OpenFind(); }) { ShortcutKeyDisplayString = "Ctrl+F" };
            copyReply = new ToolStripMenuItem("Copy reply", null, delegate { CopyReply(); }) { ShortcutKeyDisplayString = "Ctrl+Shift+C" };
            replay = new ToolStripMenuItem("Read aloud", null, delegate { ReadDisplayedReply(); });
            replies.Items.AddRange(new ToolStripItem[] { find, copyReply, replay });
            conversation.ContextMenuStrip = replies;
            conversation.Disposed += delegate { replies.Dispose(); };
            conversation.Runs=transcriptStyles;
            conversation.DpiChangedAfterParent += (_, __) => QueueShellFit(true);
            chat.Controls.Add(conversation, 0, 1);
            revealTimer.Tick += delegate { RevealPair(); };

            controls = Grid(2, 1);
            controls.TabIndex = 0;
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            command = new ThinkingComposer(ShowLogTriage)
            {
                BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.None,
                Name = "Command", AccessibleName = "Command", MaxLength = CommandRequest.MaxTextLength, TabIndex = 0
            };
            commandShortcut = Pill(MakeButton("Ctrl+K",false));
            commandShortcut.Face=ButtonFace.Shortcut;
            commandShortcut.Name="FindCommand";
            commandShortcut.AccessibleName="Find a command (Ctrl+K)";
            commandShortcut.AccessibleDescription="Insert an example for review without sending it.";
            commandShortcut.Dock=DockStyle.None;
            commandShortcut.ForeColor=Paper.Note;
            commandShortcut.Click+=delegate { FindCommand(); };
            send = new ComposerButton();
            send.Click += UseComposer;
            var inputPanel = new CommandField((ThinkingComposer)command,commandShortcut,DraftButton) { Dock = DockStyle.Fill, Margin = Padding.Empty, TabIndex = 0 };
            controls.Controls.Add(inputPanel, 0, 0);
            stop = MakeButton("Stop", false);
            stop.Margin = new Padding(0, 0, 8, 0);
            stop.TabIndex = 2;
            taskMenu = HermesTheme.Menu();
            var appsMenu = new ToolStripMenuItem("Open an app or service");
            appsMenu.DropDown = HermesTheme.Menu();
            taskMenu.Items.Add(appsMenu);
            PopulateApps(appsMenu.DropDown.Items);
            var assistantMenu = new ToolStripMenuItem("Assistant tools") { DropDown = HermesTheme.Menu() };
            foreach (string prompt in new[] { "Hold that thought", "Where was I?", "Empty my inbox", "One sec, " + RoninIdentity.Spoken,
                "I'm back", "Take a PC snapshot", "What changed on my PC?", "Give me a clue", "Test your ears",
                "Take a screenshot", "Clear image", "Give me both takes" })
            {
                string question = prompt;
                assistantMenu.DropDownItems.Add(question, null, delegate { Submit(question); });
            }
            taskMenu.Items.Add(assistantMenu);
            AddRoutineMenu(taskMenu);
            AddOrbAttachmentMenu(taskMenu);
            taskMenu.Items.Add(new ToolStripSeparator());
            foreach (var example in new[] {"Check RAM", "What time is it?", "Set a timer for 15 minutes",
                "List timers", "List reminders", "Turn down the volume", "Turn up the volume"})
            {
                string question = example;
                taskMenu.Items.Add(question, null, delegate { Submit(question); });
            }
            taskMenu.Items.Add(new ToolStripSeparator());
            ((ToolStripMenuItem)taskMenu.Items.Add("Find a command…", null, delegate { FindCommand(); })).ShortcutKeyDisplayString = "Ctrl+K";
            taskMenu.Items.Add("Dictate a task…", null, delegate { BeginDictation(); });
            var memoryTask = taskMenu.Items.Add("Monitor RAM for 15 seconds", null, delegate {
                HandleMemoryCheck(watch.Running ? "cancel ram check" : "monitor ram", false);
            });
            taskMenu.Opening += delegate {
                memoryTask.Text = watch.Cancelling ? watch.Status : watch.Running ? "Cancel " + watch.Status : "Monitor RAM for 15 seconds";
                memoryTask.Enabled = (allowed || watch.Running) && !watch.Cancelling;
            };
            taskMenu.Items.Add("This week", null, OpenWeekCalendar);
            taskMenu.Items.Add("Daily planner", null, OpenDayPlanner);
            taskMenu.Items.Add("Mission control",null,delegate { ShowMissions(); });
            taskMenu.Items.Add("System monitor",null,delegate {SystemRequest("show me my system");});
            taskMenu.Items.Add("Schedule manager", null, OpenResponsibilities);
            taskMenu.Items.Add("Personal wiki and working notes", null, OpenNotebook);
            taskMenu.Items.Add("Work updates and read-only mail brief", null, OpenWorkUpdates);
            taskMenu.Items.Add("Observatory", null, delegate { OpenObservatory(); });
            taskMenu.Items.Add("Search a lecture", null, delegate { Submit("Search a video"); });
            taskMenu.Items.Add("Document studio", null, OpenStudio);
            taskMenu.Items.Add("Work chat", null, delegate { ShowWorkChat(); });
            // Record intent at press time too. A clip can finish between
            // mouse-down and click. Never turn that click into Cancel task.
            bool pressedForSpeech = false;
            stop.MouseDown += (_, e) => {
                if (e.Button == MouseButtons.Left) pressedForSpeech = SpeechToStop;
            };
            stop.MouseUp += (_, __) => pressedForSpeech = false;
            stop.KeyDown += (_, e) => {
                if (e.KeyCode == Keys.Space && SpeechToStop) pressedForSpeech = true;
            };
            stop.KeyUp += (_, __) => pressedForSpeech = false;
            stop.LostFocus += (_, __) => pressedForSpeech = false;
            stop.Click += delegate {
                bool speechEnded = pressedForSpeech && !SpeechToStop;
                pressedForSpeech = false;
                if (speechEnded) return;
                if (SpeechToStop)
                {
                    PausePilot();
                    StopSpeakingOnly();
                    return;
                }
                if (downloadWait == null && multiWork == null && !ResearchPending && !missions.Busy && !CadShowAnimating && planWork == null && !BriefingPending && !hasTurn && !RoutineActive && !checkpoint.Pending && !InboxActive && launchRequest == null && (voice == null || !voice.IsTurnActive))
                    PresentMenu(stop,taskMenu);
                else StopTurn();
            };
            controls.Controls.Add(stop, 1, 0);
            foreach (DesktopButton action in new[] { stop, compactToggle, openWork, edge, calendar, miniPin, undoButton })
                action.GlassIcon = true;
            dockTips.SetToolTip(compactToggle, "Ctrl+Shift+M to switch view");
            var liveTalk=new ToolStripMenuItem("Talk to "+HermesTheme.AssistantName,null,delegate {BeginTalk();})
            { Name="Talk", AccessibleDescription="Start one microphone turn. F8.", ShortcutKeyDisplayString="F8" };
            taskMenu.Items.Insert(0,liveTalk);
            talk=liveTalk;
            taskMenu.Items.Insert(1,new ToolStripMenuItem("Dictate for review",null,delegate {BeginDictation();})
                {ShortcutKeyDisplayString="Shift+F8"});
            command.TextChanged += delegate {
                if (!browsingQuestions) recalledQuestion = null;
                UpdateActions();
            };
            SetupComposer();
            chat.TabIndex = 0;
            body.Controls.Add(chat, 2, 0);

            mode = MakeLabel("Local commands", 9, FontStyle.Regular, subdued, ContentAlignment.MiddleLeft);
            mode.AccessibleName = "Assistant activity";
            mode.Click += delegate { if (status.Text == "Ready") OpenOrbGallery(); };
            mode.BackColor = Color.Transparent;
            footer = new GradientHeader { ColumnCount = 5, RowCount = 3, BottomEdge = true };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 122));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            footer.Controls.Add(mode, 0, 0);
            minimalBox = new HermesCheckBox {Text="Minimalist", AccessibleDescription="Show only the orb. Click the orb to talk, or use Normal to restore the player.", Dock=DockStyle.Fill, ForeColor=ink, BackColor=surface};
            footer.Controls.Add(minimalBox,3,0);
            microphoneMute = new HermesCheckBox { Text = "Mute mic", AccessibleName = "Mute microphone",
                AccessibleDescription = "Stop microphone capture and wake listening. Sound can still play.",
                Dock = DockStyle.Fill, Margin = new Padding(9, 0, 0, 0), ForeColor = ink, BackColor = surface };
            microphoneMute.CheckedChanged += delegate {
                if (trayStop == null) return;
                ApplyMicrophoneState();
                // The boot caption is a snapshot. Keep it consistent with the
                // switch even if a draft is started during the opening seconds.
                if (core.Booting) core.UpdateIntro(BootLines());
                SavePlayerOptions();
                UpdateActions();
            };
            footer.Controls.Add(microphoneMute, 4, 0);
            voiceStatus = MakeLabel("Voice ready", 9, FontStyle.Regular, subdued, ContentAlignment.MiddleLeft);
            voiceStatus.BackColor = Color.Transparent;
            voiceStatus.AccessibleName = "Voice status";
            footer.Controls.Add(voiceStatus, 0, 1);
            miniStatus = MakeLabel("Ready", 9, FontStyle.Regular, subdued, ContentAlignment.MiddleLeft);
            miniStatus.BackColor = Color.Transparent;
            miniStatus.AccessibleName = "Mini-player activity";
            miniStatus.Visible = false;
            footer.Controls.Add(miniStatus, 0, 2);
            footer.SetColumnSpan(miniStatus, 5);
            readReplies = new HermesCheckBox { Text = "Read replies", AccessibleName = "Read typed replies aloud",
                AccessibleDescription = "Speak typed answers using the selected reply voice.", Dock = DockStyle.Fill,
                Margin = new Padding(2, 0, 0, 0), ForeColor = ink, BackColor = surface };
            readReplies.CheckedChanged += delegate { SaveReadReplies(); };
            footer.Controls.Add(readReplies, 3, 1);
            mute = new HermesCheckBox { Text = "Mute sound", AccessibleName = "Mute sound", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(9, 0, 0, 0), ForeColor = ink, BackColor = surface };
            mute.CheckedChanged += delegate { ChangeSoundMute(); SavePlayerOptions(); if (trayStop != null) UpdateActions(); };
            footer.Controls.Add(mute, 4, 1);
            settingsButton.Margin = new Padding(3, 3, 0, 3);
            AddTimerButton();
            dockTips.SetToolTip(settingsButton, "Settings and tools");
            dockTips.SetToolTip(mute, "Mute " + RoninIdentity.Spoken + " speech only. Ctrl+M toggles both mic and speech.");
            ((DesktopButton)settingsButton).ToolFace = true;
            footer.Controls.Add(settingsButton, 2, 0);
            footer.SetRowSpan(settingsButton, 2);
            root.Controls.Add(footer, 0, 3);
            foreach (var label in new Control[] { brand, greeting, mode, voiceStatus,
                miniStatus, microphoneMute, minimalBox, mute, readReplies })
                label.FontChanged += delegate { RefreshShellCaptionRows(); };
            root.DpiChangedAfterParent += delegate { QueueShellFit(true); };
            Shown += delegate
            {
                FitShell();
                RestoreTranscriptTypography();
            };
            InitializeDashboard(openWork,edge);
            SyncReadReplies();
            InitializeOrb();
            InitializeOrbDrop();
            ActiveControl = command;

            trayMenu = HermesTheme.Menu();
            trayMenu.Items.Add("Open " + RoninIdentity.Display, null, delegate { RestoreWindow(); });
            trayMenu.Items.Add("Show Work panel", null, delegate { ShowWorkPanel(); });
            trayMenu.Items.Add("Talk to " + RoninIdentity.Spoken, null, delegate { TalkLocally(); });
            trayMenu.Items.Add("Show mini-player", null, delegate { RestoreWindow(); SetCompact(true); });
            trayMenu.Items.Add("Open Work chat", null, delegate { ShowWorkChat(); });
            trayStop = trayMenu.Items.Add("Stop current task", null, delegate { StopTurn(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Exit", null, delegate { Close(); });
            tray = new NotifyIcon { Icon = icon, Text = RoninIdentity.Display, ContextMenuStrip = trayMenu };
            tray.DoubleClick += delegate { RestoreWindow(); };

            ShowState(styleUnavailable ? "Orb style unavailable" : storageAvailable ? "Ready" : "Settings unavailable");
            RestoreRecentMessages();
            if (!storageAvailable)
                Append(HermesTheme.AssistantName, "Settings could not be opened. RAM readings are disabled. Check local storage and restart " + RoninIdentity.Display + ".", ink);
            UpdateActions();
            if (settings != null)
            {
                scheduleTimer = new Timer();
                scheduleTimer.Tick += RefreshSchedule;
                settings.ScheduleChanged += ScheduleChanged;
            }
            ResumeLayout(true);
        }

        private static TableLayoutPanel Grid(int columns, int rows)
        {
            var grid = new TableLayoutPanel
            {
                ColumnCount = columns, RowCount = rows, Dock = DockStyle.Fill, Margin = new Padding(0),
                GrowStyle = TableLayoutPanelGrowStyle.FixedSize
            };
            // Unspecified axes use the children's last preferred size. After a DPI
            // change that can be wider than the client, even with DockStyle.Fill.
            if (columns == 1) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (rows == 1) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            return grid;
        }

        private static Label MakeLabel(Form owner, string text, float size, FontStyle style, Color color, ContentAlignment align)
        {
            return Paper.DialogLabel(owner,new Label {
                Text=text, ForeColor=color, TextAlign=align, Dock=DockStyle.Fill,
                Margin=Padding.Empty, AutoEllipsis=true
            },size/10f,style);
        }

        private Label MakeLabel(string text, float size, FontStyle style, Color color, ContentAlignment align)
        {
            return new Label
            {
                Text = text, Font = new Font(Font.FontFamily, size, style), ForeColor = color,
                TextAlign = align, Dock = DockStyle.Fill, Margin = new Padding(0), AutoEllipsis = true
            };
        }

        private Button MakeButton(string title, bool primary)
        {
            var button = new DesktopButton(surface, subdued, border)
            {
                GradientFill = primary,
                Text = title, Name = title.Replace(" ", ""), AccessibleName = title, Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat, BackColor = primary ? accentFill : surface,
                ForeColor = primary ? highlight : ink, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = primary ? accentFill : border;
            button.FlatAppearance.MouseDownBackColor = primary ? accent : border;
            button.FlatAppearance.MouseOverBackColor = primary ? HermesTheme.Apricot : border;
            if (SystemInformation.HighContrast)
                button.FlatAppearance.MouseOverBackColor = button.BackColor;
            return button;
        }

        protected override void OnLoad(EventArgs args)
        {
            base.OnLoad(args);
            // Prepare the requested layout and the first orb pose before
            // Windows presents the client area. Never show a dashboard and
            // then shrink it into the requested mini-player.
            if(WindowState==FormWindowState.Normal)
            {
                MinimumSize=DashboardMinimumSize;
                Bounds=MiniPlayerGeometry.DashboardBounds(Bounds,Screen.FromControl(this).WorkingArea,DeviceDpi);
            }
            if(StartInMiniPlayer || restoreOrb) SetCompact(true);
            else FitShell();
            if(!startInWorkPanel && !restoreOrb && CanBeginIntro(false))
                core.PrepareIntro(BootLines());
        }

        protected override void OnShown(EventArgs args)
        {
            base.OnShown(args);
            Application.Idle += SyncDialogIcons;
            SyncLauncherIcon();
            tray.Visible = !VoicePolicy.Isolated;
            if (settings != null && !VoicePolicy.PrivateReview) SubscribeOutput();
            StartPersonalTools();
            StartVoice();
            ApplyVoiceHud();
            command.Focus();
            RefreshSchedule(this, EventArgs.Empty);
            if (restoreOrb) RestoreSavedOrb();
            else if (startInWorkPanel) BeginInvoke(new Action(() => ShowWorkPanel(false, true)));
            StartLiving();
            StartMissionNotices();
            if (!VoicePolicy.Isolated) StartResponsibilities();
            QueueShellFit();
        }

        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            ApplyDarkFrame(Handle);
            ApplyShellCaptionPalette();
            if (!VoicePolicy.Isolated)
            {
                RegisterWorkHotkeys(Handle);
                RegisterControlShortcuts();
            }
        }

        protected override void OnHandleDestroyed(EventArgs args)
        {
            DiscardDraft(false);
            ReleaseControlShortcuts();
            UnregisterWorkHotkeys();
            base.OnHandleDestroyed(args);
        }

        internal static void ApplyDarkFrame(IntPtr handle)
        {
            if (Environment.OSVersion.Version.Major >= 10 && !SystemInformation.HighContrast)
            {
                int enabled = 1;
                SetWindowAttribute(handle, 20, ref enabled, sizeof(int));
                int rounded = 2;
                SetWindowAttribute(handle, 33, ref rounded, sizeof(int));
            }
        }

        [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int SetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (tray == null || closing) return;
            bool next = WindowState == FormWindowState.Minimized;
            if (!next && !orbActive && ShellNeedsFit) QueueShellFit();
            if (minimized == next) return;
            minimized = next;
            ApplyMicrophoneState();
            if (core.Booting) core.UpdateIntro(BootLines());
            UpdateActions();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if(activeSheet!=null)
            {
                if(keyData==Keys.Escape && !activeSheet.IsDisposed)
                {
                    var choice=activeSheet.ActiveControl as ComboBox;
                    if(choice!=null && choice.DroppedDown)return false;
                    activeSheet.Close();return true;
                }
                return base.ProcessCmdKey(ref message,keyData);
            }
            if(command!=null && command.Focused && ((ThinkingComposer)command).Composing)return false;
            // One activation per press for switches and dialogs. Holding a
            // geometry shortcut must still move or resize continuously.
            bool repeated = (message.LParam.ToInt64() & (1L << 30)) != 0;
            if(keyData==Keys.Escape && draft!=null && !draft.Discarded){DiscardDraft(true);return true;}
            if(keyData==Keys.Enter && command!=null && command.Focused &&
                (draft!=null || String.IsNullOrWhiteSpace(command.Text) || repeated))return true;
            if(keyData==Keys.Enter && send!=null && send.Focused && repeated)return true;
            if (core != null && core.Booting)
            {
                core.EndIntro();
                if (keyData == Keys.Escape && !VoiceIsActive && !hasTurn) return true;
            }
            if (!changingShortcut && command.Focused && (keyData == (Keys.Alt | Keys.Up) || keyData == (Keys.Alt | Keys.Down)))
            {
                if (!repeated) RecallQuestion(keyData == (Keys.Alt | Keys.Up));
                return true;
            }
            if (keyData == Keys.F1 && !changingShortcut) { if (!repeated) ShowAbout(); return true; }
            if (keyData == (Keys.Control | Keys.Oemcomma) && !changingShortcut && !orbActive)
            {
                if (!repeated) FindSetting();
                return true;
            }
            if (keyData == (Keys.Control | Keys.K) && !changingShortcut)
            {
                if (!repeated) FindCommand();
                return true;
            }
            if (keyData == (Keys.Control | Keys.G) && !changingShortcut)
            {
                if (!repeated) OpenOrbGallery();
                return true;
            }
            if (keyData == (Keys.Control | Keys.F) && !changingShortcut && !orbActive) { if (!repeated) OpenFind(); return true; }
            if (keyData == (Keys.Control | Keys.Shift | Keys.C) && !changingShortcut && !orbActive)
            {
                if (!repeated && copyReply.Enabled) CopyReply();
                return true;
            }
            if (ReportShortcut(keyData, ActiveControl)) { if (!repeated) PreviewReport(); return true; }
            if (orbActive && keyData == Keys.Escape) { minimalBox.Checked = false; return true; }
            var key = keyData & Keys.KeyCode;
            var modifiers = keyData & Keys.Modifiers;
            if (orbActive && (modifiers == Keys.Control || modifiers == (Keys.Control | Keys.Shift)) &&
                (key == Keys.Add || key == Keys.Oemplus || key == Keys.Subtract || key == Keys.OemMinus))
            {
                ResizeOrb(key == Keys.Add || key == Keys.Oemplus ? 1 : -1);
                return true;
            }
            if (compact && !orbActive && MiniPlayerGeometry.Adjust(this,keyData)) return true;
            // A held F8 must not start a second capture. The first press can
            // interrupt speech while leaving independent work running.
            if ((keyData == Keys.F8 || keyData == (Keys.Shift | Keys.F8)) && voice != null && Visible)
            {
                if (!repeated)
                {
                    if (keyData == Keys.F8) BeginTalk();
                    else BeginDictation();
                }
                return true;
            }
            if (keyData == (Keys.Control | Keys.Shift | Keys.W))
            {
                if (!repeated) ShowWorkPanel(true);
                return true;
            }
            if (keyData == (Keys.Control | Keys.M))
            {
                if (!repeated)
                {
                    bool silence = !(microphoneMute.Checked && mute.Checked);
                    mute.Checked = silence;
                    microphoneMute.Checked = silence;
                }
                return true;
            }
            if (keyData == (Keys.Control | Keys.Shift | Keys.M) && launchRequest == null)
            {
                if (!repeated) SetCompact(!compact);
                return true;
            }
            if (keyData == Keys.Escape && (downloadWait != null || multiWork != null || ResearchPending || missions.Busy || CadShowAnimating || planWork != null || BriefingPending || checkpoint.Pending || InboxActive || RoutineActive || hasTurn || launchRequest != null || VoiceIsActive))
            {
                StopTurn();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        private void OpenWeekCalendar(object sender, EventArgs args) { ShowWeek(null); }

        private void ShowWeek(ScheduledItem selected)
        {
            if (settings == null || hasTurn || launchRequest != null) return;
            CancelVoice();
            if (voice != null) voice.SuspendWake(true);
            try
            {
                using (var window = new WeekCalendar(settings, text => SubmitAsync(text, fromCalendar: true)))
                {
                    window.InitialReminder=selected;
                    window.BriefingStyle=assistant == null ? new DialogueOptions { Address = "" } : assistant.Dialogue;
                    window.ShowDialog(this);
                }
            }
            finally
            {
                if (voice != null && !closing)
                {
                    ApplyVoiceSettings();
                    if (!hasTurn) voice.SuspendWake(false);
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs args)
        {
            base.OnFormClosing(args);
            if (!args.Cancel)
            {
                EndWindowConversation();
                if (compact && Visible && !orbActive) SaveMiniPlacement();
                CloseSurface();
                closing = true;
                DiscardDraft(false);
                missions.CancelAll();
                CancelThinkingTools();
                EndResearch();
                EndScreenGuide();
                if(pendingScreenRead!=null) pendingScreenRead.Cancel();
                StopScreenExpiry();
                CloseVoiceHud();
                if (multiWork != null) multiWork.Cancel();
                EndLesson();
                CancelBriefing();
                if (chatWarmup != null) chatWarmup.Cancel();
                watch.Cancel();
                CancelRoutine();
                CancelAttachmentWork();
                session.Stop();
                if (voice != null)
                    voice.Stop();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && IsDisposed) return;
            var windowRegion = disposing ? Region : null;
            if (disposing)
            {
                // Direct disposal can bypass FormClosing during startup or a failed file drop.
                if (!closing)
                {
                    closing = true;
                    CancelAttachmentWork();
                }
                Application.Idle -= SyncDialogIcons;
                EndPersonalTools();
                StopScreenExpiry();
                if (pendingScreenRead!=null) pendingScreenRead.Cancel();
                EndScreenGuide();
                CloseVoiceHud();
                missions.CancelAll();
                StopStudio(true);
                CancelStartup();
                EndMissionNotices();
                StopResponsibilities();
                DisposeLiving();
                watch.Cancel();
                if (taskMenu != null) taskMenu.Dispose();
                if (settingsMenu != null) settingsMenu.Dispose();
                if (settingsButton != null && settingsButton.Image != null)
                {
                    var settingsArtwork = settingsButton.Image;
                    settingsButton.Image = null;
                    settingsArtwork.Dispose();
                }
                if (warmingVision != null) warmingVision.Cancel();
                revealTimer.Dispose();
                DisposeDock();
                DiscardDraft(false);
                if (workChat != null) workChat.Dispose();
                if (orbMenu != null) orbMenu.Dispose();
                if (orbTip != null) orbTip.Dispose();
                if (workPanel != null)
                    workPanel.Dispose();
                if (voice != null)
                    voice.Dispose();
                if (scheduleTimer != null)
                {
                    settings.ScheduleChanged -= ScheduleChanged;
                    scheduleTimer.Dispose();
                }
                if (tray != null)
                {
                    tray.Visible = false;
                    tray.Dispose();
                }
                if (trayMenu != null)
                    trayMenu.Dispose();
            }
            base.Dispose(disposing);
            // Windows can paint child controls while their HWNDs are being destroyed.
            if (disposing)
            {
                if (windowRegion != null) windowRegion.Dispose();
                if (icon != null) icon.Dispose();
                if (launcherMark != null) launcherMark.Dispose();
                if (transcriptHeading != null) transcriptHeading.Dispose();
                if (transcriptBody != null) transcriptBody.Dispose();
                ReleaseShellFonts();
            }
        }

        private void RestoreWindow()
        {
            if (minimalBox.Checked) minimalBox.Checked = false;
            Show();
            WindowState = FormWindowState.Normal;
            SetCompact(false);
            ApplyVoiceSettings();
            Activate();
            command.Focus();
        }

        private void RefreshActivityLabel()
        {
            bool ready = status.Text == "Ready";
            string label = ready ? StyleNames[(int)core.Design] + "   \u00b7   Orb gallery   Ctrl+G" : status.Text;
            if (movieMode) label = "Movie mode";
            string focus = ready ? FocusCaption : null;
            if (focus != null) label = focus;
            if (mode.Text == label) return;
            mode.Text = label;
            mode.AccessibleName = focus ?? (ready ? "Orb gallery, " + StyleNames[(int)core.Design] : "Assistant activity");
            mode.Cursor = ready ? Cursors.Hand : Cursors.Default;
            mode.ForeColor = ready ? accent : subdued;
        }

        private void ShowState(string text)
        {
            if (status.Text != text) status.Text = text;
            RefreshActivityLabel();
            UpdateCoreActivity();
            string tip = RoninIdentity.Display + " · " + text;
            // .NET Framework NotifyIcon allows 63 UTF-16 units. Keep the full
            // status in the window, and never split a surrogate in the tray.
            if (tip.Length > 63) tip = tip.Substring(0, char.IsHighSurrogate(tip[61]) ? 61 : 62) + "…";
            if (tray.Text != tip) tray.Text = tip;
        }

        private void UpdateActions()
        {
            FlushSessionPlan();
            var reversible = session.UndoCreation;
            undoMedia = undoMedia && session.CanResumeMedia;
            bool canUndo = undoMedia || reversible != null;
            int undoWidth = canUndo ? ScalePixels(65) : 0;
            if (undoColumn.Width != undoWidth) undoColumn.Width = undoWidth;
            undoButton.Visible = canUndo;
            undoButton.Enabled = !hasTurn && launchRequest == null;
            if (reversible != null) undoButton.AccessibleDescription = "Cancel the " + (reversible.Timer ? "timer" : "reminder") + " you just set.";
            if (undoMedia) undoButton.AccessibleDescription = "Resume the media " + RoninIdentity.Spoken + " paused and restore its volume.";
            if (compact)
            {
                chatTitle.Visible = canUndo;
                chat.RowStyles[0].Height = canUndo ? ScalePixels(40) : 0;
            }
            bool hasText = !string.IsNullOrWhiteSpace(command.Text);
            ActionForDraft(hasText,(!hasTurn || IsInterruptionCommand(command.Text) || IntentRouter.IsStop(command.Text) || IsAudioRequest(command.Text) || MemoryRequest(command.Text) != CheckRequest.None));
            quick.Enabled = !hasTurn;
            RefreshWatch();
            // A collapsed PC rail disables its children. Do not inherit that visual
            // state when updating the independent calendar card.
            bool canBrowseCalendar = storageAvailable && !hasTurn && launchRequest == null;
            calendar.Enabled = canBrowseCalendar;
            foreach (var pin in pins) pin.Enabled = !hasTurn && launchRequest == null;
            SyncWorkshopActivity();
            bool mayStop = downloadWait != null || multiWork != null || ResearchPending || missions.Busy || CadShowAnimating || planWork != null || BriefingPending || checkpoint.Pending || InboxActive || RoutineActive || hasTurn || launchRequest != null || VoiceIsActive;
            bool hasActiveTurn = downloadWait != null || multiWork != null || ResearchPending || missions.Busy || CadShowAnimating || planWork != null || BriefingPending || checkpoint.Pending || InboxActive || RoutineActive || hasTurn || launchRequest != null || (voice != null && voice.IsTurnActive);
            stop.Text = hasActiveTurn ? "Stop" : "Tasks";
            string stopAction = SpeechToStop ? "Stop speaking" : hasActiveTurn ? "Stop current task" : "Tasks";
            if (stop.AccessibleName != stopAction)
            {
                stop.AccessibleName = stopAction;
                stop.AccessibleDescription = SpeechToStop ? "Silence this reply and keep the task running." :
                    hasActiveTurn ? "Stop the current activity." : "Show available actions.";
                dockTips.SetToolTip(stop, stop.AccessibleDescription);
            }
            stop.Enabled = true;
            trayStop.Enabled = mayStop;
            permission.Enabled = storageAvailable && !hasTurn;
            toolsItem.Enabled = storageAvailable && !hasTurn;
            assistantItem.Enabled = assistant != null && !hasTurn;
            voiceItem.Enabled = assistant != null && voice != null && !hasTurn;
            talk.Enabled = voice != null && !MicrophoneBlocked && (launchRequest == null || VoiceLaunchReview);
            readReplies.Enabled = assistant != null && !hasTurn;
            if (dashboard!=null)
            {
                voiceCard.ContentAvailable=voiceItem.Enabled;
                tasksCard.ContentAvailable=assistantItem.Enabled;
                historyButton.Enabled=assistantItem.Enabled;
                calendarCard.ContentAvailable=canBrowseCalendar;
            }
            replay.Enabled = voice != null && !QuietSpeech && !hasTurn && !string.IsNullOrWhiteSpace(lastReply);
            compactToggle.Enabled = launchRequest == null;
            copyReply.Enabled = !string.IsNullOrWhiteSpace(lastReply);
        }

        private void ChangePermission(object sender, EventArgs args)
        {
            if (!storageAvailable)
                return;
            try
            {
                settings.SetRamAllowed(permission.Checked);
                if (!permission.Checked && missionWindow!=null&&!missionWindow.IsDisposed)missionWindow.ClearRam();
                if (!permission.Checked) { watch.Cancel(); watch.ForgetResult(); session.ClearSnapshot(); }
                allowed = permission.Checked;
                RefreshWatch();
                Record(Guid.Empty, LogEvent.SettingsChanged);
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error))
                    throw;
                storageAvailable = false;
                allowed = false;
                permission.Checked = false;
                UpdateActions();
                ShowState("Settings unavailable");
                Record(Guid.Empty, LogEvent.SettingsUnavailable);
                Append(HermesTheme.AssistantName, "Settings could not be saved. RAM readings are disabled for this session.", ink);
            }
        }

        private async void Submit(string text, CommandSource source = CommandSource.Desktop, CommandRequest continuation = null, bool fromComposer = false)
        {
            await SubmitAsync(text, source, continuation, fromComposer);
        }

        private async Task<TurnResult> SubmitAsync(string text, CommandSource source = CommandSource.Desktop,
            CommandRequest continuation = null, bool fromComposer = false, bool fromCalendar = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            DiscardDraft(false);
            if (SanityCheck.Open(this))
            {
                if (IntentRouter.IsStop(text)) StopTurn();
                return null;
            }
            if (!fromCalendar && continuation == null && (source == CommandSource.Desktop || source == CommandSource.Voice) &&
                TryResumeSpeech(text, source, fromComposer)) return null;
            if (voice != null) voice.DiscardResume();
            bool choosingCad = cadChoiceUntil > DateTime.UtcNow;
            cadChoiceUntil = default(DateTime);
            var pendingRail=railUntil>DateTime.UtcNow && railSource==source ? railQuestion : null;
            railQuestion=null;
            // Invalidate a pending read before it can replace a newer reply.
            CancelBriefing();
            if (continuation == null && !fromCalendar && DreamIntent.Stops(text,source))
            {
                if (fromComposer) command.Clear();
                bool wasDreaming = dream != null;
                ExitDream();
                ShowState(wasDreaming ? "Dream Mode stopped." : "Dream Mode is already off.");
                return null;
            }
            ExitDream();
            core.ReactTo(text);
            if (!fromCalendar && continuation == null && (source == CommandSource.Desktop || source == CommandSource.Voice) &&
                HandleMemoryCheck(text, fromComposer, source)) return null;
            if (continuation == null && !fromCalendar && (source == CommandSource.Desktop || source == CommandSource.Voice)
                && HandleAudioRequest(text,source,fromComposer)) return null;
            if (IntentRouter.IsStop(text))
            {
                if (fromComposer) command.Clear();
                StopTurn();
                return null;
            }
            if (hasTurn && readingGuide && continuation == null && !fromCalendar &&
                (source == CommandSource.Desktop || source == CommandSource.Voice))
            {
                string guideCommand = PilotPanel.Command(text).ToLowerInvariant();
                if (guideCommand == "stop screen guide" || guideCommand == "end screen guide")
                {
                    TryVisualHelp(guideCommand,source,fromComposer);
                    return null;
                }
            }
            if (hasTurn)
                return null;
            if (!fromCalendar && continuation == null && (source == CommandSource.Desktop || source == CommandSource.Voice)
                && System.Text.RegularExpressions.Regex.IsMatch(IntentRouter.CommandText(text).Trim(),
                    @"^(?:please[ ,]+)?(?:(?:may|can|could|would) you )?(?:please )?(?:repeat(?: (?:that|it|your (?:last )?(?:reply|answer)))?|say (?:it|that) again)(?:,? please)?[.?!]*$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            {
                if (fromComposer) command.Clear();
                var previous = string.IsNullOrWhiteSpace(lastReply) ? "Nothing to repeat yet." : lastReply;
                Append("You", text, ink);
                if (ReplyOrigin != ReplySource.Ordinary)
                    ReportFileText(previous, ShouldReadAttachment(source), ReplyOrigin);
                else ReportLocalReply(previous, source, previous==localDisplay ? localSpeech : null);
                return null;
            }
            if (!fromCalendar && continuation == null && !RoutineActive && !InboxActive && !checkpoint.Pending &&
                !waitingForReminderTitle && launchRequest == null && assistant != null &&
                (source == CommandSource.Desktop || source == CommandSource.Voice))
            {
                if (TryShowcase(ref text,source,fromComposer)) return null;
                if (TryPersonalRequest(text,source,fromComposer)) return null;
                if (TryMission(text,source) || TrySanityCheck(text,source) || TryProjectSession(text,source) || TryThinkingTools(text,source))
                {
                    if (fromComposer) command.Clear();
                    return null;
                }
                text=CapturedDeskRequest(text,source);
                if (TryWorkChat(text,source,fromComposer)) return null;
                if (TrySettingsNavigation(text, fromComposer)) return null;
                var protocol = FilmProtocols.Match(text);
                if (protocol == FilmProtocol.HomeTune || protocol == FilmProtocol.Tune)
                {
                    if (protocol == FilmProtocol.HomeTune && settings != null) BeginIntro(false);
                    return await RunSessionTurn(text, source, null, fromComposer, false, protocol);
                }
                if (TryFilmProtocol(protocol, text, source) || TryLesson(text, source))
                {
                    if (fromComposer) command.Clear();
                    return null;
                }
                if (StudioCommand(text,source) || TourCommand(text) || TopicNavigation(text) || TryShowReel(text,source))
                {
                    if (fromComposer) command.Clear();
                    return null;
                }
                var topic = DemoResearch(text) ?? TopicSearch.Parse(text);
                if (topic != null)
                {
                    LocalRouting.Note(new RoutePlan(ReplyTier.Direct,topic.Browser ? "Web search · Brave review" : "Public research · explicit request"));
                    if (fromComposer) command.Clear();
                    if (topic.Browser)
                    {
                        var web = BraveVisit.Parse("Open " + topic.WebUrl + " in Brave",null);
                        if (web == null || web.Error != null)
                        {
                            ReportLocalReply("Try a shorter web search.",source);
                            return null;
                        }
                        return await RunSessionTurn("Search the web in Brave",source,null,false,false,FilmProtocol.None,web);
                    }
                    topic.IncludeExa=topic.Extended && assistant!=null && assistant.Preferences.PublicSources;
                    await ResearchTopic(topic,text,source);
                    return null;
                }
                if (TryCadShow(text, source, choosingCad))
                {
                    if (fromComposer) command.Clear();
                    return null;
                }
                BraveVisit visit;
                string followUp;
                if ((TryFilmPick(text, source, out followUp, out visit) || TryMusicFollowUp(text, out followUp, out visit)) && visit == null)
                {
                    if (fromComposer) command.Clear();
                    Append("You",text,ink);
                    ReportLocalReply(followUp,source);
                    return null;
                }
                if (visit == null) visit = BraveVisit.Parse(text, () => Clipboard.GetText(TextDataFormat.UnicodeText));
                if (visit != null)
                {
                    if (visit.Error != null)
                    {
                        if (fromComposer) command.Clear();
                        ReportLocalReply(visit.Error, source);
                        return null;
                    }
                    string display = visit.Address == null ? text : "Open a website in Brave";
                    return await RunSessionTurn(display,source,null,fromComposer,false,FilmProtocol.None,visit);
                }
                if (await TryMultiAsync(text, source, fromComposer)) return null;
                if (TryCompanion(text, source, fromComposer)) return null;
                string note = IntentRouter.CommandText(text).TrimEnd('.', '!', '?');
                if (note.Equals("open document studio", StringComparison.OrdinalIgnoreCase) || note.Equals("document studio", StringComparison.OrdinalIgnoreCase))
                {
                    if (fromComposer) command.Clear();
                    OpenStudio(null, EventArgs.Empty);
                    return null;
                }
                string savedSearch;
                if (TrySavedExchangeSearch(text, out savedSearch))
                {
                    if (fromComposer) command.Clear();
                    ShowAssistantSettings(null, savedSearch);
                    return null;
                }
                var trains = (pendingRail==null?null:pendingRail.FollowUp(text)) ?? LiveTrains.Parse(text);
                if (trains != null)
                {
                    if (fromComposer) command.Clear();
                    Append("You", text, ink);
                    workQuestion = null;
                    if(trains.Address==null)
                    {
                        if(trains.NeedsOrigin)
                        {
                            railSource=source;railQuestion=trains;
                            railUntil=DateTime.UtcNow.AddSeconds(90);
                        }
                        ReportLocalReply(trains.Prompt,source);
                    }
                    else await CheckPublicAnswer("Checking Trainiac",trains.Fetch,source);
                    return null;
                }
                string town;
                if (DailyWeather.Request(text,out town))
                {
                    if (fromComposer) command.Clear();
                    Append("You",text,ink);
                    workQuestion=null;
                    if (town=="")
                    {
                        try { town=settings==null?null:settings.ReadBriefing().Town; }
                        catch(Exception ex){if(!Program.IsStorageError(ex))throw;town=null;}
                    }
                    if(String.IsNullOrWhiteSpace(town))
                        ReportLocalReply("Which town? Try “Weather in Brighton” or save your town in Morning briefing.",source);
                    else await CheckPublicAnswer("Checking today's weather",
                        token=>BriefingSources.Extras(new BriefingSettings{Town=town},token),source);
                    return null;
                }
                if (System.Text.RegularExpressions.Regex.IsMatch(note, @"^(?:search (?:a |the |my )?(?:video|lecture)|open (?:the )?lecture search)$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    if (fromComposer) command.Clear();
                    ShowPlannerWindow(() => new LectureSearch(assistant.DataDirectory, surface, ink, accent));
                    return null;
                }
                if (TryPilotCommand(text, source, fromComposer) || TryCodexHandoff(text, fromComposer) || TryClipboardReview(text, fromComposer) ||
                    TryEngineeringViewer(text, fromComposer)) return null;
                if (TryResponsibilities(text, source) || TryPlannerAndNotebook(text, source) || TryChecklistPlanning(text, source) || TryEverydayShortcut(text, source) || TryDreamCommand(text, source) || TryWorkspace(text, source) || TryBriefing(text, source) || TrySoundtrack(text, source))
                {
                    if (fromComposer) command.Clear();
                    return null;
                }
                const string prefix = "remember that ";
                if (note.Equals("open my memory ledger", StringComparison.OrdinalIgnoreCase) ||
                    note.Equals("open memory ledger", StringComparison.OrdinalIgnoreCase) ||
                    note.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    if (fromComposer) command.Clear();
                    ShowAssistantSettings(note.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ?
                        note.Substring(prefix.Length).Trim() : "");
                    return null;
                }
            }
            if (!fromCalendar && continuation == null && (RoutineActive || (!checkpoint.Pending && !InboxActive)) &&
                await HandleRoutineAsync(text, source, fromComposer)) return null;
            if (launchRequest != null)
                FinishLaunchReview(true);
            CommandRequest checkpointReview;
            if (!fromCalendar && continuation == null && !checkpoint.Pending && HandleInbox(text, source, fromComposer))
                return null;
            if (!fromCalendar && continuation == null && HandleCheckpoint(text, source, fromComposer, out checkpointReview))
            {
                if (checkpointReview == null) return null;
                continuation = checkpointReview;
                Append("You", text, ink);
            }
            string phrase = IntentRouter.CommandText(text).TrimEnd('.', '?', '!').ToLowerInvariant();
            if (!fromCalendar && continuation == null && (phrase == "test your ears" || phrase == "test my microphone" || phrase == "test interruptions"))
            {
                if (fromComposer) command.Clear();
                OpenHearingTest(phrase == "test interruptions");
                return null;
            }
            if (!fromCalendar && continuation == null && await HandleOrbAttachmentAsync(text, source, fromComposer)) return null;
            if (!fromCalendar && continuation == null && HandleVisionCommand(text, source, fromComposer)) return null;
            if (undoMedia && TurnSession.IsUndoRequest(text)) text = "I'm back";
            if (TrySetMusicReaction(phrase))
            {
                if (fromComposer) command.Clear();
                return null;
            }
            if (assistant != null && (phrase == "remember that" || phrase == "remember this exchange" || phrase == "save this exchange"))
            {
                if (fromComposer) command.Clear();
                string response;
                try { response = assistant.RememberLastExchange(); }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error) && !(error is System.Security.Cryptography.CryptographicException)) throw;
                    response = "The exchange could not be saved.";
                }
                ShowState("Ready");
                Append("You", text, ink);
                Append(HermesTheme.AssistantName, response, ink);
                lastReply = response;
                if (voice != null && !mute.Checked && (source == CommandSource.Voice || assistant.Preferences.ReadTypedReplies))
                    voice.ReadAnswer(response);
                UpdateActions();
                return null;
            }

            return await RunSessionTurn(text, source, continuation, fromComposer, fromCalendar, FilmProtocol.None);
        }

        private async Task<TurnResult> RunSessionTurn(string text, CommandSource source, CommandRequest continuation,
            bool fromComposer, bool fromCalendar, FilmProtocol protocol, BraveVisit visit = null)
        {
            // Use the normal website skill and approval checks. The selected URL
            // is bound to this request and never included in the chat text.
            bool tune = protocol == FilmProtocol.HomeTune || protocol == FilmProtocol.Tune;
            var request = continuation ?? new CommandRequest(Guid.NewGuid(), source, CommandScope.LocalSystem,
                tune ? LaunchTargets.TuneCommand : visit==null ? text : "open website " + visit.Alias,
                CultureInfo.GetCultureInfo("en-GB"), braveAddress: visit==null ? null : visit.Address);
            if (!fromCalendar && continuation == null && !ReviewScheduleChange(request))
            {
                if (fromComposer) command.Clear();
                ReportLocalReply("The calendar is unchanged.",source);
                return null;
            }
            hasTurn = true;
            lock (previewGate) { previewTurn = request.Id; }
            bool screenOrigin = ScreenInUse;
            BeginTurnVoice(source, request.Id);
            if (fromCalendar) speakTurn = false;
            if (fromComposer) command.Clear();
            UpdateActions();
            if (continuation == null)
            {
                Append("You", text, ink);
                Record(request.Id, LogEvent.Started);
            }
            var result = await session.RunAsync(request, allowed, state =>
            {
                if (state == TurnState.Routing)
                    ShowState("Checking request");
                if (state == TurnState.Executing)
                    ShowState("Running local command");
                if (state == TurnState.Thinking)
                    ShowState("Thinking");
            }, chunk => PostPreview(request.Id, chunk));
            if (closing)
                return result;
            RenderPreview(request.Id);
            ClosePreviewInput();
            hasTurn = false;
            if (tune && result.State != TurnState.Stopped)
            {
                string message = result.Message;
                if (result.State == TurnState.NeedsApproval)
                    message = "Open Back in Black by AC/DC on YouTube in Brave? Choose Always to remember this track.";
                if (protocol == FilmProtocol.HomeTune)
                {
                    string greeting = Homecoming(DateTime.UtcNow);
                    message = result.State == TurnState.Complete ? greeting : greeting + " " + message;
                }
                result = new TurnResult(request.Id, result.State, message, launch: result.Launch,
                    completedAction: result.CompletedAction);
            }
            if (visit != null && visit.FilmPick != null && result.State != TurnState.Stopped)
                result = new TurnResult(request.Id, result.State, visit.FilmPick + " " + result.Message,
                    launch: result.Launch, completedAction: result.CompletedAction);
            if (result.CompletedAction == Capability.PauseMedia || result.CompletedAction == Capability.ResumeMedia)
                SetMediaUndo(session.CanResumeMedia);
            else if (TurnSession.HasEffect(result.CompletedAction)) undoMedia = false;
            if (result.CompletedAction == Capability.VolumeWrite || result.CompletedAction == Capability.VolumeRead)
                QueueOutput(null,false,null);
            lastOutcome = result.State;
            if (!fromCalendar) ObserveDemonstration(request, result);
            ShowState(ResultStatus(result.State));
            if (result.State == TurnState.Complete)
            {
                if (result.VisualContext) MarkLocalReply(result.Message, screenOrigin ? ReplySource.Screen : ReplySource.File);
                else lastReply = result.Message;
            }
            if (result.State == TurnState.NeedsApproval)
                ShowLaunchReview(request, result.Launch);
            PresentReplyCore(request.Id, VoiceLaunchReview ? result.Message + " " + SpokenLaunchPrompt : result.Message,
                result.State == TurnState.Complete && result.CompletedAction != Capability.App && !fromCalendar, !result.VisualContext);
            workQuestion = result.OfferHandoff ? request.Text : null;
            if (assistant != null && result.VisualContext)
            {
                assistant.LastQuestion = null;
                assistant.LastAnswer = null;
            }
            if (assistant != null && !fromCalendar && result.MemoryEligible)
            {
                assistant.LastQuestion = request;
                assistant.LastAnswer = result;
            }
            if (request.Consent != null && request.Consent.Always && result.CompletedAction == Capability.App) RefreshVoiceAliases();
            CompleteTurnVoice(result);
            if ((launchRequest != null || fromCalendar) && voice != null)
                voice.SuspendWake(true);
            UpdateActions();
            Record(request.Id, EventFor(result.State));
            if (scheduleTimer != null && scheduleTimer.Enabled)
                RefreshSchedule(this, EventArgs.Empty);
            return result;
        }

        private static string ResultStatus(TurnState state)
        {
            switch (state)
            {
                case TurnState.Complete: return "Ready";
                case TurnState.NeedsApproval: return "Approval needed";
                case TurnState.Denied: return "Permission needed";
                case TurnState.TimedOut: return "Request timed out";
                case TurnState.Unsupported: return "Request not recognised";
                case TurnState.Unavailable: return "Request unavailable";
                case TurnState.Stopped: return "Stopped";
                default: return state.ToString();
            }
        }

        private void PostPreview(Guid turn, string chunk)
        {
            if (string.IsNullOrEmpty(chunk))
                return;
            lock (previewGate)
            {
                if (previewTurn != turn || pendingPreview.Length >= 6000)
                    return;
                pendingPreview.Append(chunk, 0, Math.Min(chunk.Length, 6000 - pendingPreview.Length));
                if (previewPosted)
                    return;
                previewPosted = true;
            }
            try { BeginInvoke(new Action(() => RenderPreview(turn))); }
            catch (InvalidOperationException) { }
        }

        private void RenderPreview(Guid turn)
        {
            string chunk;
            lock (previewGate)
            {
                if (closing || previewTurn != turn)
                    return;
                chunk = pendingPreview.ToString();
                pendingPreview.Clear();
                previewPosted = false;
            }
            if (chunk.Length == 0)
                return;
            if (assistant != null && !assistant.Preferences.ReduceMotion)
            {
                if (revealTurn != turn) StartReveal(turn);
                revealText += chunk;
            }
            QueueSpokenChunk(chunk);
        }

        private void HidePreview()
        {
            ClosePreviewInput();
            FinishReveal();
        }

        private void ClosePreviewInput()
        {
            lock (previewGate)
            {
                previewTurn = Guid.Empty;
                pendingPreview.Clear();
                previewPosted = false;
            }
        }

        // Address only lines we wrote, before attaching file names, project notes,
        // event titles or other quoted content. Never rewrite a transcript.
        private string AddressLine(string line)
        {
            return assistant == null ? line.Replace(", sir", "") : assistant.Dialogue.AddressReply(line);
        }

        private void OpenAssistantSettings(object sender, EventArgs args)
        {
            ShowAssistantSettings(null);
        }

        private async void ShowAssistantSettings(string ledgerDraft, string savedSearch = null, SettingLink link = null)
        {
            if (voice != null)
            {
                CancelVoice();
                voice.SuspendWake(true);
            }
            try
            {
                using (var dialog = new AssistantSettingsDialog(assistant, log, () => EditWorkShortcut(this), ledgerDraft, savedSearch))
                {
                    if (link != null) link.SelectPage(dialog);
                    await ShowInlineSheet(dialog,"Assistant settings");
                    if(closing || IsDisposed)return;
                    if (dialog.OpenGallery) OpenOrbGallery();
                    else if (dialog.ProjectTool!=null && !closing && !hasTurn)
                    {
                        string tool=dialog.ProjectTool;
                        BeginInvoke(new Action(delegate {
                            if (!closing && !IsDisposed && Visible && !hasTurn && launchRequest==null)
                                Submit(tool,CommandSource.Desktop);
                        }));
                    }
                }
                SyncReadReplies();
                UpdateGreetingCaption();
                UpdateCoreActivity();
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error) && !(error is System.Security.Cryptography.CryptographicException))
                    throw;
                if (closing || IsDisposed || conversation.IsDisposed) return;
                Append(HermesTheme.AssistantName, "Assistant settings are unavailable.", ink);
            }
            finally
            {
                if (voice != null)
                    voice.SuspendWake(false);
            }
        }

        private void OpenLocalTools(object sender, EventArgs args)
        {
            if (voice != null)
            {
                CancelVoice();
                voice.SuspendWake(true);
            }
            try
            {
                using (var dialog = new LocalToolsDialog(settings))
                    dialog.ShowDialog(this);
                if(studio!=null && !studio.IsDisposed)studio.RecheckFolder();
                QueueOutput(null,false,null);
            }
            finally
            {
                if (voice != null)
                    voice.SuspendWake(false);
            }
        }

        private void ScheduleChanged()
        {
            if (!IsHandleCreated || IsDisposed)
                return;
            try { BeginInvoke(new EventHandler(RefreshSchedule), this, EventArgs.Empty); }
            catch (InvalidOperationException) { }
        }

        private void RefreshSchedule(object sender, EventArgs args)
        {
            if (scheduleTimer == null || closing)
                return;
            scheduleTimer.Stop();
            if (FocusQuiet) return;
            try
            {
                DateTime now = DateTime.UtcNow;
                IList<ScheduledItem> items = settings.ListScheduled();
                PresentAgenda(items);
                int delivered = 0;
                foreach (var item in items)
                {
                    if (item.DueUtc > now)
                    {
                        scheduleTimer.Interval = Math.Max(1,
                            (int)Math.Min(60000, Math.Ceiling((item.DueUtc - now).TotalMilliseconds)));
                        scheduleTimer.Start();
                        break;
                    }
                    if (settings.RemoveScheduled(item.Id))
                    {
                        AddRecap(item.Timer?"Timer":"Reminder",item.Message,now);
                        if (assistant!=null) assistant.Engine.CalendarDelivered(item);
                        Append(HermesTheme.AssistantName, (item.Timer ? "Timer" : "Reminder") + " #" + item.Id + " · " + item.Message, ink);
                        delivered++;
                    }
                }
                if (delivered > 0 && !ContainsFocus && !QuietNotifications && !VoicePolicy.Isolated)
                    tray.ShowBalloonTip(5000, RoninIdentity.Display, delivered == 1 ? "A scheduled item is due." :
                        "Scheduled items are due.", ToolTipIcon.Info);
                if (delivered > 0) UpdateActions();
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error))
                    throw;
                PresentAgenda(null);
                Append(HermesTheme.AssistantName, "Scheduled items could not be loaded. " + RoninIdentity.Display + " will retry in one minute.", subdued);
                scheduleTimer.Interval = 60000;
                scheduleTimer.Start();
            }
        }

        private static LogEvent EventFor(TurnState state)
        {
            switch (state)
            {
                case TurnState.Complete: return LogEvent.Completed;
                case TurnState.Denied: return LogEvent.Denied;
                case TurnState.Unsupported: return LogEvent.Unsupported;
                case TurnState.Stopped: return LogEvent.Stopped;
                case TurnState.TimedOut: return LogEvent.TimedOut;
                case TurnState.NeedsApproval: return LogEvent.ApprovalRequested;
                default: return LogEvent.Unavailable;
            }
        }

        private void StopTurn(bool allJobs = false)
        {
            DismissReplyCaption();
            CancelPersonalAction();
            railQuestion=null;
            DiscardDraft(false);
            if(allJobs)missions.CancelAll();
            else if(!hasTurn && launchRequest==null && !waitingForReminderTitle && !RoutineActive && !InboxActive &&
                !checkpoint.Pending && !BriefingPending && attachmentWork==null && downloadWait==null &&
                multiWork==null && planWork==null && !readingGuide && pendingScreenRead==null && !closing &&
                !SanityCheck.Open(this))
            {
                if (speakTurn || SpeechToStop) { StopSpeakingOnly();return; }
                if(OwnedForms.OfType<PilotPanel>().Any(panel=>panel.Controlling)){ PausePilot();ShowState("Paused · control returned to you");return; }
                if((ResearchInFront || ShowingStudio && (studio.Timeline==null || studio.Timeline.Playing) ||
                    siteView!=null && !siteView.IsDisposed && siteView.Guiding) && SceneTransport("stop"))return;
                if(!VoiceIsActive && CancelWorkshopJob())return;
            }
            cadChoiceUntil = default(DateTime);
            SanityCheck.Dismiss(this);
            if(siteView!=null && !siteView.IsDisposed && siteView.Guiding)siteView.MoveTour("stop");
            CancelThinkingTools();
            StopCadShow();
            if(allJobs || !ShowingStudio || studio.Timeline==null || studio.Timeline.Playing)StopStudio(false);
            EndResearch();
            PausePilot();
            if (multiWork != null) multiWork.Cancel();
            EndLesson();
            CancelBriefing();
            core.InterruptRipple();
            ExitDream();
            CancelRoutine();
            CancelAttachmentWork();
            reviewingThought = null;
            waitingForInboxNote = waitingForInboxTime = waitingForReminderTitle = false;
            inboxReminderTitle = null;
            checkpoint.Cancel();
            ApplyVoiceSettings();
            if (launchRequest != null)
                FinishLaunchReview(true);
            if (hasTurn)
                session.Stop();
            CancelVoice();
            HidePreview();
            ShowState("Stopped");
            UpdateActions();
        }

        private void Record(Guid id, LogEvent entry)
        {
            if (logAvailable && !log.Write(id, entry))
            {
                logAvailable = false;
                Append(HermesTheme.AssistantName, "Local diagnostics could not be written.", subdued);
            }
        }

        private sealed class TranscriptStyle : TranscriptView.MessageRun
        {
            internal Color HeadingColor, BodyColor;

            internal TranscriptStyle(int length, int headingLength, Color headingColor, Color bodyColor)
            {
                Length = length;
                HeadingLength = headingLength;
                HeadingColor = headingColor;
                BodyColor = bodyColor;
            }
        }

        private readonly Queue<TranscriptStyle> transcriptStyles = new Queue<TranscriptStyle>();
        // Use the bounded visible transcript, including dictation. Never maintain
        // a second copy of the user's questions, or replace an edited draft.
        private TranscriptStyle recalledQuestion;
        private bool browsingQuestions;
        private void RecallQuestion(bool older)
        {
            if (!command.Enabled || command.ReadOnly || hasTurn || launchRequest!=null || VoiceIsActive) return;
            var rows = transcriptStyles.ToArray();
            int current = recalledQuestion == null ? rows.Length : Array.IndexOf(rows,recalledQuestion);
            if (command.TextLength!=0 && (recalledQuestion==null || current<0)) return;
            if (current<0) current = rows.Length;
            if (current==rows.Length && !older) return;
            int index = current;
            do { index += older ? -1 : 1; }
            while (index>=0 && index<rows.Length && !rows[index].User);
            if (index<0) return;
            string text = "";
            if (index<rows.Length)
            {
                int offset = 0;
                for (int i=0;i<index;i++) offset += rows[i].Length;
                string visible = conversation.Text;
                var row = rows[index];
                if (visible.Length < offset+row.Length) return;
                text = visible.Substring(offset+row.HeadingLength,row.Length-row.HeadingLength).TrimEnd('\r','\n');
                if (text.Length>command.MaxLength || text.IndexOfAny(new[]{'\r','\n'})>=0) return;
            }
            browsingQuestions=true;
            try
            {
                recalledQuestion = index<rows.Length ? rows[index] : null;
                command.Text=text;
                command.SelectionStart=command.TextLength;
            }
            finally { browsingQuestions=false; }
        }

        private bool showingWelcome;
        private GlassWelcome glassWelcome;

        private void RemoveWelcomeArt()
        {
            if (glassWelcome == null) return;
            glassWelcome.Dispose();
            glassWelcome = null;
        }

        private void RestoreTranscriptTypography()
        {
            if (closing || IsDisposed || conversation.IsDisposed) return;
            int start = conversation.SelectionStart, length = conversation.SelectionLength;
            Point scroll = conversation.ScrollPosition;
            bool follow = conversation.IsFollowingLatest && length==0;
            conversation.StopScroll();
            conversation.Font = transcriptBody;
            conversation.AdjustForSurface(compact ? .80f : U(15)*6f/DeviceDpi);
            // Framework autoscaling can overwrite the per-run sizes and weights.
            int offset = 0;
            foreach (var format in transcriptStyles)
            {
                conversation.FormatMessage(offset,format,transcriptHeading,transcriptBody,format.HeadingColor,format.BodyColor);
                offset += format.Length;
            }
            conversation.ClearUndo();
            RestoreTranscriptPosition(follow, scroll, start, length);
        }

        private void RestoreRecentMessages()
        {
            if (settings != null)
            {
                try
                {
                    foreach (var message in settings.ReadRecentMessages())
                    {
                        RenderMessage(message.Key ? "You" : HermesTheme.AssistantName, message.Value, ink, false);
                        if (!message.Key) MarkLocalReply(message.Value, ReplySource.History);
                    }
                }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error)) throw;
                    ShowState("Recent chat unavailable");
                }
            }
            if (transcriptStyles.Count != 0) return;
            RenderMessage(HermesTheme.AssistantName, "Ask me a question, drop a file on the orb, or press Ctrl+M to unmute.", ink, false);
            showingWelcome = true;
            if (!SystemInformation.HighContrast)
            {
                glassWelcome = new GlassWelcome();
                if (assistant != null)
                    glassWelcome.AddSuggestions((label, prompt) => {
                        var suggestion = (DesktopButton)MakeButton(label, false);
                        suggestion.GlassIcon = true;
                        suggestion.Font = ShellFont(13);
                        suggestion.AccessibleDescription = "Put “" + prompt + "” in the command box";
                        suggestion.Click += delegate {
                            if (command.TextLength == 0 && command.Enabled && !command.ReadOnly)
                            {
                                command.Text = prompt;
                                command.SelectionStart = prompt.Length;
                            }
                            command.Focus();
                        };
                        return suggestion;
                    });
                glassWelcome.Click += delegate { command.Focus(); };
                conversation.Controls.Add(glassWelcome);
                conversation.GotFocus += delegate { RemoveWelcomeArt(); };
            }
        }

        private void Append(string speaker, string text, Color textColor)
        {
            AppendCore(speaker,text,textColor,true);
        }

        private void AppendCore(string speaker,string text,Color textColor,bool persist)
        {
            FinishReveal();
            if (string.IsNullOrEmpty(text)) return;
            if (text.Length > SettingsStore.RecentMessageMaxChars)
            {
                int end = SettingsStore.RecentMessageMaxChars - 1;
                if (char.IsHighSurrogate(text[end - 1])) end--;
                text = text.Substring(0, end) + "…";
            }
            DisplayMessage(speaker, text, textColor);
            if (speaker==HermesTheme.AssistantName && persist) CaptionAnswer(text);
            if (persist) SaveMessage(speaker, text);
        }

        private void SaveMessage(string speaker, string text)
        {
            if (settings == null) return;
            try { settings.AddRecentMessage(speaker == "You", text); }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                ShowState("Couldn’t save recent chat");
            }
        }

        private void DisplayMessage(string speaker, string text, Color textColor)
        {
            RenderMessage(speaker,text,textColor,true);
        }

        private void RenderMessage(string speaker, string text, Color textColor, bool animate,bool pending=false)
        {
            if (showingWelcome)
            {
                RemoveWelcomeArt();
                conversation.Clear();
                transcriptStyles.Clear();
                showingWelcome = false;
            }
            bool follow = conversation.SelectionLength==0 && conversation.IsFollowingLatest;
            Point scroll = follow ? Point.Empty : conversation.ScrollPosition;
            int selected = conversation.SelectionStart, selectionLength = conversation.SelectionLength;
            conversation.StopScroll();
            // An unaccepted preview is a presentation-only tail. Never evict a
            // selected memory or re-read a different document on cancellation.
            if (!pending && transcriptStyles.Count == SettingsStore.RecentMessageLimit)
                RemoveFirstRow(ref scroll,ref selected,ref selectionLength);
            int previousLength = conversation.TextLength;
            conversation.Select(conversation.TextLength, 0);
            conversation.SelectionFont = transcriptHeading;
            Color headingColor = speaker == "You" ? subdued : accent;
            conversation.SelectionColor = headingColor;
            conversation.SelectedText = speaker + Environment.NewLine;
            int headingLength = conversation.TextLength - previousLength;
            conversation.SelectionFont = transcriptBody;
            conversation.SelectionColor = textColor;
            conversation.SelectedText = text + Environment.NewLine + Environment.NewLine;
            var run=new TranscriptStyle(conversation.TextLength - previousLength,headingLength,headingColor,textColor){User=speaker=="You",Speaker=speaker};
            transcriptStyles.Enqueue(run);
            conversation.FormatMessage(previousLength,run,transcriptHeading,transcriptBody,headingColor,textColor);
            conversation.ShowMessage(run,animate && follow);
            conversation.ClearUndo();
            RestoreTranscriptPosition(follow, scroll, selected,selectionLength);
        }

        private void RemoveFirstRow(ref Point scroll,ref int selected,ref int length)
        {
            int removed=transcriptStyles.Dequeue().Length;
            int height=conversation.GetPositionFromCharIndex(removed).Y-conversation.GetPositionFromCharIndex(0).Y;
            scroll.Y=Math.Max(0,scroll.Y-Math.Max(0,height));
            length=Math.Max(0,length-Math.Max(0,removed-selected));
            selected=Math.Max(0,selected-removed);
            conversation.ReadOnly=false;
            try
            {
                conversation.Select(0,removed);
                conversation.SelectedText="";
            }
            finally {conversation.ReadOnly=true;}
        }

        private void AcceptPreview()
        {
            if(transcriptStyles.Count<=SettingsStore.RecentMessageLimit)return;
            bool follow=conversation.SelectionLength==0 && conversation.IsFollowingLatest;
            int start=conversation.SelectionStart,length=conversation.SelectionLength;
            Point scroll=conversation.ScrollPosition;
            conversation.StopScroll();
            RemoveFirstRow(ref scroll,ref start,ref length);
            conversation.ClearUndo();
            RestoreTranscriptPosition(follow,scroll,start,length);
        }

        private void RestoreTranscriptPosition(bool follow, Point scroll, int start, int length)
        {
            if (follow)
            {
                conversation.FollowEnd();
            }
            else
            {
                conversation.Select(start, length);
                conversation.ScrollPosition = scroll;
            }
        }
    }
}
