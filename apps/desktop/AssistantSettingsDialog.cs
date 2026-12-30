using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed class AssistantSettingsDialog : Form
    {
        private readonly AssistantRuntime runtime;
        private readonly Color surface, ink, frame;
        private readonly Label feedback;
        private readonly TextBox search, question, answer;
        private readonly NumericUpDown retention;
        private readonly CheckBox memoryEnabled;
        private readonly ListBox history;
        private readonly Button remember, saveEdit, delete;

        internal static readonly Size LogicalMinimum = new Size(595, 500);

        internal AssistantSettingsDialog(AssistantRuntime runtime, RedactedLog log, Action editWorkShortcut,
            string ledgerDraft = null, string savedSearch = null)
        {
            this.runtime = runtime;
            SuspendLayout();
            WindowEntrance.Prepare(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(650, 570);
            MinimumSize = LogicalMinimum;
            Font = new Font("Segoe UI", 10);
            Shown += delegate { if (Owner != null) Icon = Owner.Icon; };
            Text = HermesTheme.AssistantName + " · Assistant settings";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            bool highContrast = SystemInformation.HighContrast;
            surface = highContrast ? SystemColors.Window : Paper.Control;
            ink = highContrast ? SystemColors.WindowText : Paper.Ink;
            frame = highContrast ? SystemColors.WindowText : Paper.Edge;
            BackColor = highContrast ? SystemColors.Window : Paper.Ground;
            ForeColor = ink;

            var shell = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, Padding = new Padding(14) };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
            TabControl tabs = highContrast ? new TabControl() : new SettingsTabs();
            tabs.Dock = DockStyle.Fill;
            shell.Controls.Add(tabs, 0, 0);
            feedback = new Label { Dock = DockStyle.Fill, AccessibleName = "Settings status", TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, Padding = new Padding(9,0,9,0), BackColor = surface, UseMnemonic = false };
            SettingsSheet.FitStatus(feedback);
            shell.Controls.Add(feedback, 0, 1);
            Controls.Add(shell);
            tabs.AccessibleName = "Assistant settings categories";
            tabs.Multiline = true;
            Action showHelp = () => {
                if (tabs.SelectedTab == null) return;
                switch (tabs.SelectedTab.Text)
                {
                    case "Conversation": feedback.Text = "Chat stays on this PC. Work opens separately."; break;
                    case "Appearance": feedback.Text = "Save your motion settings before opening the orb gallery."; break;
                    case "Project tools": feedback.Text = "Project files stay on this PC. Save options before opening a tool."; break;
                    case "Recent tasks": feedback.Text = "Only tasks recorded on this PC appear here."; break;
                    case "Saved exchanges": feedback.Text = "Select a saved exchange to edit it. Export creates a plain text file."; break;
                    case "Memory ledger": feedback.Text = "Review your notes before saving. Clearing the editor leaves saved notes intact."; break;
                }
            };
            tabs.SelectedIndexChanged += delegate { showHelp(); };

            var work = Page(tabs, "Conversation");
            Add(work, Title("Local chat"));
            Add(work, new Label { AccessibleName = "Automatic local chat", AutoSize = true,
                Text = RoninIdentity.Spoken + " picks an installed model for each question and starts local Ollama when needed.",
                MaximumSize = new Size(494,0) });
            var mode = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, AccessibleName = "Chat mode" };
            mode.Items.AddRange(new object[] { "Automatic · match the question", "Quick · prefer small replies on the GPU",
                "In depth · prefer the larger model when safe", "Economy · local text on the CPU" });
            mode.SelectedIndex = runtime.Preferences.ChatRoute;
            HermesTheme.StyleChoice(mode);
            Add(work, mode);
            var routeNote=Hint("Qwen 3.5 4B handles quick replies. In depth prefers Gemma 4 12B when resources allow. Offline facts work without either.");
            routeNote.AccessibleName="Local model status";
            Button inspect=null;
            inspect=Button("Check models",async delegate {
                inspect.Enabled=false;
                routeNote.Text="Checking the local Ollama service…";
                using(var stop=new System.Threading.CancellationTokenSource())
                {
                    EventHandler cancel=delegate { stop.Cancel(); };
                    Disposed+=cancel;
                    try
                    {
                        string result=await System.Threading.Tasks.Task.Run(()=>ModelStatus(new ProviderHttpTransport(),stop.Token));
                        if(!IsDisposed)routeNote.Text=result;
                    }
                    catch(OperationCanceledException){}
                    finally
                    {
                        Disposed-=cancel;
                        if(!IsDisposed)inspect.Enabled=true;
                    }
                }
            });
            Add(work,Buttons(Button("Save local route", () => {
                var options=runtime.EditPreferences();
                options.ChatRoute=mode.SelectedIndex;
                runtime.Apply(options);
                feedback.Text="Saved. Your current conversation continues.";
            }),Button("Last route", () => {
                var recentRoutes=LocalRouting.History();
                routeNote.Text=recentRoutes.Length==0 ? "No recent routes in this session." : recentRoutes[0];
            }),inspect));
            Add(work,routeNote);
            Add(work, Title("Personal instructions"));
            var style = new DialogueOptions();
            Report(() => style = runtime.Store.ReadDialogue());
            Add(work, new Label { Text = "How should Ronin address you? Leave blank for no title. Recorded greetings omit “sir” if you choose another name.",
                AutoSize = true, MaximumSize = new Size(494,0) });
            var address = Field("Name or title",style.Address,28);
            Add(work,address);
            var depth = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, AccessibleName = "Reply detail" };
            depth.Items.AddRange(new object[] { "Match detail to the question", "Prefer a short reply", "Prefer a fuller explanation" });
            depth.SelectedIndex = style.Depth;
            HermesTheme.StyleChoice(depth);
            Add(work,depth);
            var checkIn = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, AccessibleName = "Scheduled review notices" };
            checkIn.Items.AddRange(new object[] { "Scheduled updates when available", "Hold scheduled updates until 18:00", "Scheduled updates in timeline only" });
            checkIn.SelectedIndex = style.CheckIn;
            HermesTheme.StyleChoice(checkIn);
            Add(work,checkIn);
            var debrief = new HermesCheckBox { AutoSize=true, Text="Ask once about a related event earlier today", Checked=runtime.Preferences.CalendarDebrief };
            Add(work, debrief);
            Add(work, Buttons(Button("Save instructions", () => {
                try {
                    runtime.Store.SaveDialogue(new DialogueOptions {
                    Address = address.Text.Trim(), Depth = depth.SelectedIndex, CheckIn = checkIn.SelectedIndex
                    });
                    var preferences = runtime.EditPreferences();
                    preferences.CalendarDebrief = debrief.Checked;
                    runtime.Apply(preferences);
                }
                catch (InvalidDataException error) { feedback.Text = error.Message; return; }
                runtime.Engine.ClearContext(keepAttachments:true);
                feedback.Text = "Saved. Your preferences apply to chat, local replies and scheduled reviews.";
            })));
            Add(work, Title("ChatGPT Work"));
            Add(work, new Label { Text = "Say “Connect to Work chat” to open your saved conversation. You sign in and send messages yourself.", AutoSize = true, MaximumSize = new Size(494,0) });
            Add(work, Buttons(Button("Link Work chat", editWorkShortcut)));

            var appearance = Page(tabs, "Appearance");
            var reduceMotion = new HermesCheckBox { Text = "Reduce motion", AutoSize = true,
                Checked = runtime.Preferences.ReduceMotion };
            Add(appearance, Title("Motion"));
            Add(appearance, reduceMotion);
            Add(appearance, new Label { Text = "Keep the orb still and turn off interface motion, including button animation.",
                AutoSize = true, MaximumSize = new Size(490,0) });
            Add(appearance, Title("Button hover"));
            var hover = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200,
                AccessibleName = "Button hover effect", BackColor = surface, ForeColor = ink };
            HermesTheme.StyleChoice(hover);
            hover.Items.AddRange(DesktopButton.HoverNames);
            hover.SelectedIndex = runtime.Preferences.ButtonHover;
            hover.Dock = DockStyle.Top;
            hover.Enabled = !reduceMotion.Checked;
            reduceMotion.CheckedChanged += delegate { hover.Enabled = !reduceMotion.Checked; };
            Add(appearance, hover);
            Add(appearance, Title("Cinematic research"));
            var movie = new HermesCheckBox { Text="Full screen for “show off” requests", AutoSize=true,
                Checked=runtime.Preferences.FilmResearch };
            var advance = new HermesCheckBox { Text="Play the next chapter automatically", AutoSize=true,
                Checked=runtime.Preferences.AdvanceFilm };
            Action filmOptions = delegate { advance.Enabled=movie.Checked && !reduceMotion.Checked && !SystemInformation.HighContrast; };
            movie.CheckedChanged += delegate { filmOptions(); };
            reduceMotion.CheckedChanged += delegate { filmOptions(); };
            filmOptions();
            Add(appearance,movie);
            Add(appearance,advance);
            Add(appearance,Hint("“Show off” plays five local 3D assemblies. Inspect opens the current model in CAD. For live research try “Show off your research skills on Saturn”. Read shows the article. Esc closes the show. Reduce motion pauses playback."));
            Add(appearance,Buttons(Button("Save appearance",()=>{
                var next=runtime.EditPreferences();
                next.FilmResearch=movie.Checked;
                next.AdvanceFilm=advance.Checked;
                next.ReduceMotion=reduceMotion.Checked;
                next.ButtonHover=hover.SelectedIndex;
                runtime.Apply(next);
                feedback.Text="Appearance saved. Research changes apply to the next request.";
            })));

            Add(appearance, Title("Orb gallery"));
            Add(appearance, Hint("Mix ten designs with five colours. Preview changes before applying them."));
            Add(appearance, Buttons(Button("Open orb gallery", () => { OpenGallery = true; Close(); })));

            var project = Page(tabs,"Project tools");
            Add(project,Title("Local link"));
            Add(project,Hint("Share workshop status and optional short questions with one browser on this PC. A code and your approval are required. No phone or LAN connection."));
            Add(project,Buttons(Button("Review local link",()=>ChooseTool("Open local link"))));
            Add(project,Title("Mission control"));
            Add(project,Hint("See active jobs, verified steps, the current model and recent decisions. Configure quiet hours or a local agenda reminder. Say “Prepare a workshop pack” to review a three-part build."));
            Add(project,Buttons(Button("Mission control",()=>ChooseTool("Mission control")), Button("System monitor",()=>ChooseTool("Show me my system")),
                Button("Startup checks",()=>ChooseTool("Show startup checks"))));
            Add(project,Title("Current project"));
            Add(project,Hint("Save a goal, constraints and a next step in project-context.json for local chat. Folder labels grant no file access."));
            Add(project,Buttons(Button("Edit project context",()=>ChooseTool("Edit project context"))));
            Add(project,Title("Session planner"));
            Add(project,Hint("Say “Plan my next 45 minutes”. Get a suggested start, work period and check using your saved goal. No apps or timers start."));
            var planLocal = new HermesCheckBox { Text="Use Nous and Qwen on this PC for suggestions", AutoSize=true, Checked=runtime.Preferences.LocalPlanning };
            Add(project,planLocal);
            Add(project,Hint("For projects, only the saved goal, next step and constraints are used. With a model, diagram or source open, say “Plan a walkthrough”. Only its type and counts inform those suggestions. A timed outline works offline."));
            Add(project,Buttons(Button("Save planner",()=>{
                var next=runtime.EditPreferences();
                next.LocalPlanning=planLocal.Checked;
                runtime.Apply(next);
                feedback.Text=planLocal.Checked ? "Local suggestions requested for your next plan." : "Timed outline only.";
            }), Button("Plan 45 minutes",()=>ChooseTool("Plan my next 45 minutes"))));
            Add(project,Title("Public research"));
            var sources=new HermesCheckBox { Text="Include Exa results via Nous Hermes Agent", AutoSize=true, Checked=runtime.Preferences.PublicSources };
            Add(project,sources);
            Add(project,Hint("Optional. “Search public sources for …” sends only your search words to Exa, without an account. Keep them public. For “Find me a real one online”, only the demo’s catalogue subject is used. No files, screenshots or project notes."));
            Add(project,Hint("Basic research uses Wikipedia. Blender versions come from Blender’s release index. Choose Tour for a guided read of a public page in the private browser."));
            Add(project,Buttons(Button("Save research",()=>{
                var next=runtime.EditPreferences();
                next.PublicSources=sources.Checked;
                runtime.Apply(next);
                feedback.Text=sources.Checked ? "Exa requested for public source searches." : "Exa off. Direct sources remain available.";
            })));
            Add(project,Title("Session bookmark"));
            Add(project,Hint("Say “Project update” followed by a milestone, then “I’m done” or “Goodnight”. Your milestones take priority. Confirm before replacing a different three-line note in session-bookmark.txt. Ask “Where did we leave off?” to resume."));
            Add(project,Buttons(Button("Save bookmark",()=>ChooseTool("Save session")),
                Button("View bookmark",()=>ChooseTool("Where did we leave off?")),
                Button("Forget bookmark…",()=>ChooseTool("Forget session bookmark"))));
            Add(project,Title("Log triage"));
            Add(project,Hint("Paste multiple lines in the message box to find the first likely blocker. Review a fix or a breakdown privately. Closing the window discards the log."));
            Add(project,Buttons(Button("Open log triage",()=>ChooseTool("Triage this log"))));
            Add(project,Title("Tactical pause"));
            var pause = new HermesCheckBox { Text="Suggest a pause when I sound stuck", AutoSize=true, Checked=runtime.Preferences.SuggestPause };
            Add(project,pause);
            Add(project,Hint("Uses the words you type or dictate. Suggestions are at least five minutes apart. Say “Tactical pause” whenever you need one."));
            Add(project,Buttons(Button("Save pause preference",()=>{
                var next=runtime.EditPreferences();
                next.SuggestPause=pause.Checked;
                runtime.Apply(next);
                feedback.Text=pause.Checked ? "Automatic suggestions enabled." : "Pause suggestions are now by request only.";
            })));
            Add(project,Title("Challenge this"));
            Add(project,Hint("Say “Challenge this” followed by a plan. " + RoninIdentity.Display + " picks one weak assumption and suggests a small local test. It never runs the test for you."));
            Add(project,Buttons(Button("Challenge a plan",()=>ChooseTool("Challenge this"))));
            Add(project,Title("Sanity Check"));
            Add(project,Hint("Always on. Before risky changes or opening three or more apps, review the consequence and safer option. Press Esc to cancel. Saying yes cannot approve a change."));

            var tasks = Page(tabs, "Recent tasks");
            Add(tasks, Title("Recent tasks"));
            var taskHistory = new ListBox { Dock = DockStyle.Fill, BackColor = surface, ForeColor = ink,
                AccessibleName = "Recent task outcomes", IntegralHeight = false, HorizontalScrollbar = true };
            Add(tasks, new Label { Text = "Times and outcomes from the local activity log.", AutoSize = true });
            Add(tasks, taskHistory, 295);
            Action refreshTasks = () =>
            {
                taskHistory.Items.Clear();
                foreach (string entry in log.ReadRecentTasks())
                    taskHistory.Items.Add(entry);
                if (taskHistory.Items.Count == 0)
                    taskHistory.Items.Add("No recent tasks recorded.");
            };
            Add(tasks, Buttons(Button("Refresh tasks", refreshTasks)));
            tabs.SelectedIndexChanged += delegate
            {
                if (tabs.SelectedTab != null && tabs.SelectedTab.Text == "Recent tasks")
                    Report(refreshTasks);
            };

            var memory = Page(tabs, "Saved exchanges");
            Add(memory, Title("Privacy and retention"));
            var prefs = runtime.Store.GetConversationPreferences();
            memoryEnabled = new HermesCheckBox { Text = "Enable explicitly saved exchanges", Checked = prefs.Enabled, AutoSize = true };
            retention = Number("Keep exchanges for days", 1, 90, prefs.RetentionDays);
            retention.Enabled = memoryEnabled.Checked;
            memoryEnabled.CheckedChanged += delegate { retention.Enabled = memoryEnabled.Checked; };
            Add(memory, memoryEnabled);
            Add(memory, new Label { Text = "Keep exchanges for days", AutoSize = true });
            Add(memory, retention);
            remember = Button("Remember last exchange", Remember);
            Add(memory, Buttons(Button("Save privacy options", SaveMemory), remember));
            search = Field("Search saved exchanges", savedSearch ?? "", 120);
            Add(memory, Title("Search saved exchanges"));
            Add(memory, search,searchIcon:true);
            history = new ListBox { Dock = DockStyle.Fill, Height = 95, BackColor = surface, ForeColor = ink,
                AccessibleName = "Saved exchanges", IntegralHeight = false, HorizontalScrollbar = true };
            Add(memory, history, 95);
            question = Field("Saved question", "", CommandRequest.MaxTextLength);
            answer = Field("Saved answer", "", 3000);
            answer.Multiline = true;
            answer.ScrollBars = ScrollBars.Vertical;
            Add(memory, new Label { Text = "Question", AutoSize = true });
            Add(memory, question);
            Add(memory, new Label { Text = "Answer", AutoSize = true });
            Add(memory, answer, 92);
            delete = Button("Delete", Delete);
            saveEdit = Button("Save edit", SaveEdit);
            Add(memory, Buttons(saveEdit, delete, Button("Export", Export), Button("Clear all", Clear)));
            search.TextChanged += delegate { Report(RefreshHistory); };
            history.SelectedIndexChanged += delegate { ShowSelection(); };
            Report(RefreshHistory);
            if (savedSearch != null)
            {
                tabs.SelectedTab = (TabPage)memory.Parent.Parent;
                Shown += delegate { search.SelectAll(); search.Focus(); };
            }

            var ledger = Page(tabs, "Memory ledger");
            Add(ledger, Title("Memory ledger"));
            Add(ledger, new Label { Text = "Keep up to 8 notes, one per line, 150 characters each. Include preferences, decisions or what went wrong last time. Edit or remove a line and save to change it.",
                AutoSize = true, MaximumSize = new Size(520, 0) });
            var notes = Field("Memory ledger notes", "", 4096);
            notes.Multiline = true;
            notes.AcceptsReturn = true;
            notes.ScrollBars = ScrollBars.Vertical;
            Add(ledger, notes, 164);
            Add(ledger, new Label { Text = "Saved notes are encrypted for your Windows account until removed. Local chat and decisions use them separately from saved exchanges. HERMES speech stays on this PC.",
                AutoSize = true, MaximumSize = new Size(520, 0) });
            var saveNotes = Button("Save ledger", () =>
            {
                string clean = SettingsStore.NormaliseLedger(notes.Text);
                if (clean == null)
                {
                    feedback.Text = "Use up to 8 plain lines of 150 characters without ledger tags.";
                    return;
                }
                string current = runtime.Store.ReadLedger();
                if (current.Length != 0 && current != clean &&
                    !current.Split('\n').All(line => clean.Split('\n').Contains(line)) &&
                    !SanityCheck.Confirm(this, "Save ledger", clean.Length == 0 ?
                        "This permanently deletes every saved ledger note." :
                        "Saving will replace or remove existing ledger notes. " + RoninIdentity.Display + " will use the new version in future replies.",
                        "Cancel and copy the current notes, or add new lines to keep the old entries.")) return;
                runtime.Store.SaveLedger(clean);
                runtime.Engine.ClearContext(keepAttachments: true);
                notes.Text = clean.Replace("\n", Environment.NewLine);
                feedback.Text = clean.Length == 0 ? "Ledger cleared." : "Ledger saved on this PC.";
            });
            saveNotes.Enabled = false;
            Add(ledger, Buttons(saveNotes, Button("Clear editor", () => {
                notes.Clear();
                feedback.Text = "Save the empty ledger to delete all notes.";
            })));
            Action loadLedger = () =>
            {
                if (saveNotes.Enabled) return;
                string current = runtime.Store.ReadLedger().Replace("\n", Environment.NewLine);
                notes.Text = current;
                if (!string.IsNullOrWhiteSpace(ledgerDraft))
                {
                    notes.AppendText((current.Length == 0 ? "" : Environment.NewLine) + ledgerDraft);
                    feedback.Text = "Review this note, then choose Save ledger to keep it.";
                }
                saveNotes.Enabled = true;
            };
            tabs.SelectedIndexChanged += delegate {
                if (tabs.SelectedTab != null && tabs.SelectedTab.Text == "Memory ledger") Report(loadLedger);
            };
            if (ledgerDraft != null)
            {
                // Setting the initial tab before handle creation need not raise SelectedIndexChanged.
                tabs.SelectedIndex = tabs.TabCount - 1;
                Report(loadLedger);
            }
            Shown += delegate { if (feedback.Text.Length == 0) showHelp(); };
            ResumeLayout(true);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            var choice = ActiveControl as ComboBox;
            if (keys != Keys.Escape || (choice != null && choice.DroppedDown)) return base.ProcessCmdKey(ref message, keys);
            Close();
            return true;
        }

        internal string ProjectTool { get; private set; }
        internal static string ModelStatus(IProviderTransport transport,System.Threading.CancellationToken token)
        {
            try
            {
                var models=new LocalCatalogue(transport).Inspect(token,false)
                    .Where(m=>m.Completion && (m.Name==GemmaConversationProvider.FastModel || m.Name==GemmaConversationProvider.Model))
                    .Select(m=>m.Name+(m.Warm?" (loaded)":" (installed)")).ToArray();
                return models.Length==0?"No compatible chat model found. Offline facts are available.":string.Join(" · ",models);
            }
            catch(ProviderException){return "I couldn’t confirm the installed models. Check Ollama and try again.";}
            catch(System.Net.WebException){return "Open Ollama to check installed models. Nothing was started.";}
            catch(IOException){return "Ollama disconnected. Try again shortly.";}
        }

        private void ChooseTool(string command)
        {
            ProjectTool=command;
            Close();
        }
        private static Label Hint(string text)
        {
            return new Label { Text=text, AutoSize=true, MaximumSize=new Size(488,0), Margin=new Padding(3,2,3,6) };
        }

        internal bool OpenGallery { get; private set; }

        private Label Title(string text)
        {
            return Paper.SettingsHeading(this,new Label {Text=text, ForeColor=SystemInformation.HighContrast ? ink : Paper.Ink,
                AutoSize=true, Margin=new Padding(3,11,3,4)});
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MainWindow.ApplyDarkFrame(Handle);
        }

        // Keep the native selection, keyboard handling and tab accessibility.
        internal sealed class SettingsTabs : TabControl
        {
            internal SettingsTabs()
            {
                SizeMode = TabSizeMode.Fixed;
                Multiline = true;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); FitTabs(); }
            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); FitTabs(); }
            protected override void OnControlAdded(ControlEventArgs e) { base.OnControlAdded(e); FitTabs(); }

            private void FitTabs()
            {
                if (!IsHandleCreated || TabCount < 1 || ClientSize.Width < 80) return;
                var fit = new Size((ClientSize.Width - 8) / TabCount, Font.Height + 15 * DeviceDpi / 96);
                if (ItemSize != fit) ItemSize = fit;
            }

            internal string Caption(int index)
            {
                var name = TabPages[index].Text;
                switch (name)
                {
                    case "Assembly": return "Model";
                    case "Drawing": return ClientSize.Width*96 < 320*DeviceDpi ? "Draw" : name;
                    case "Dimensions": return "Size";
                    case "Notebook": return "Notes";
                    case "Conversation": return "Chat";
                    case "Project tools": return "Project";
                    case "Recent tasks": return "Tasks";
                    case "Saved exchanges": return "Exchanges";
                    case "Memory ledger": return "Ledger";
                    default: return name;
                }
            }

            protected override void OnSelectedIndexChanged(EventArgs e)
            {
                base.OnSelectedIndexChanged(e);
                Invalidate();
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            private int pointerIndex = -1;

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int index = -1;
                for (int i=0; i<TabCount; ++i)
                    if (GetTabRect(i).Contains(e.Location)) { index=i; break; }
                if (index != pointerIndex) { pointerIndex=index; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                pointerIndex=-1;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(Paper.Ground);
                if (TabCount==0 || Width<16 || Height<16) return;
                float u=DeviceDpi/96f;
                var first=GetTabRect(0);
                var last=GetTabRect(TabCount-1);
                var strip=Rectangle.FromLTRB(first.Left,first.Top,last.Right,last.Bottom-1);
                if(strip.Width<10 || strip.Height<10) return;
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var field = new SolidBrush(Paper.Card))
                using(var edge = new Pen(Paper.Edge,Math.Max(1,u*.75f)))
                using(var track=Glass.Round(strip,strip.Height*2/3))
                {
                    g.FillPath(field,track);
                    g.DrawPath(edge,track);
                    for (int i=0; i<TabCount; ++i)
                    {
                        var rect=GetTabRect(i);
                        if (rect.Width<12 || rect.Height<12) continue;
                        bool selected=i==SelectedIndex;
                        bool focused=selected && Focused && ShowFocusCues;
                        if (selected || pointerIndex==i)
                        {
                            int pad=Math.Min(4,(int)Math.Round(2*u));
                            var chip=Rectangle.Inflate(rect,-pad,-pad);
                            field.Color=selected ? Paper.Shade(44) : Paper.Shade(26);
                            edge.Color=focused ? Paper.Ink : Paper.Shade(selected ? 71 : 36);
                            using(var shape=Glass.Round(chip,chip.Height*2/3))
                            {
                                g.FillPath(field,shape);
                                g.DrawPath(edge,shape);
                            }
                        }
                        TextRenderer.DrawText(g,Caption(i),Font,rect,
                            selected || pointerIndex==i ? Paper.Ink : Paper.Shade(180),
                            TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter |
                            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                    }
                }
            }
        }

        private TableLayoutPanel Page(TabControl tabs, string name)
        {
            return Section(tabs,name,BackColor,ink,true);
        }

        internal static TableLayoutPanel Section(TabControl tabs, string name, Color canvas, Color text, bool preferences=false)
        {
            var page = new TabPage(name) { BackColor = canvas, ForeColor = text };
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            bool framed = preferences && !SystemInformation.HighContrast;
            var grid = framed ? new SettingsSheet() : new TableLayoutPanel();
            Paper.NativeDetail(scroll);
            grid.ColumnCount = 1;
            grid.Padding = framed ? new Padding(10, 6, 10, 13) : new Padding(12);
            grid.Dock = DockStyle.Top;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(grid);
            page.Controls.Add(scroll);
            tabs.TabPages.Add(page);
            return grid;
        }

        private static void Add(TableLayoutPanel grid, Control control, int height = 0,bool searchIcon=false)
        {
            var sheet = grid as SettingsSheet;
            var input = control as TextBox;
            if (sheet!=null && input!=null && !input.Multiline && height==0)
            {
                control=new SettingsField(input,searchIcon){Margin=new Padding(5,4,5,5)};
            }
            if (sheet != null) sheet.PrepareRow(control);
            int row = grid.RowCount++;
            control.TabIndex = row;
            grid.RowStyles.Add(height > 0 ? new RowStyle(SizeType.Absolute, height) : new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(control, 0, row);
        }

        private TextBox Field(string label, string text, int max)
        {
            return new TextBox { AccessibleName = label, Text = text, Dock = DockStyle.Fill, MaxLength = max,
                BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.FixedSingle };
        }

        private NumericUpDown Number(string label, int min, int max, int value)
        {
            return new NumericUpDown { AccessibleName = label, Minimum = min, Maximum = max, Value = value,
                Width = 100, BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.FixedSingle };
        }

        private Button Button(string name, Action click)
        {
            var button = new DesktopButton(surface, SystemColors.GrayText, frame) { Text = name, AutoSize = true,
                AccessibleName = name, ForeColor = ink, BackColor = surface, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            if (name.StartsWith("Save ", StringComparison.Ordinal) && !SystemInformation.HighContrast)
            {
                button.GradientFill = true;
                button.ForeColor = Paper.Ground;
            }
            button.FlatAppearance.BorderColor = frame;
            button.Padding = new Padding(8, 3, 8, 3);
            if (!SystemInformation.HighContrast) button.FlatAppearance.MouseOverBackColor = Paper.Edge;
            button.Click += delegate { Report(click); };
            FitAction(button);
            return button;
        }

        // Measure in the active monitor's pixels. Autosizing an owner-drawn
        // WinForms button can otherwise include a second DPI scaling pass.
        internal static void FitAction(Button button)
        {
            if (SystemInformation.HighContrast) return;
            button.AutoSize = false;
            Action fit = delegate {
                if (!button.IsHandleCreated) return;
                int unit = button.DeviceDpi;
                var text = TextRenderer.MeasureText(button.Text, button.Font);
                button.Size = new Size(Math.Max(76 * unit / 96, text.Width + 26 * unit / 96),
                    Math.Max(34 * unit / 96, text.Height + 12 * unit / 96));
            };
            button.HandleCreated += delegate { fit(); };
            button.TextChanged += delegate { fit(); };
            button.FontChanged += delegate { fit(); };
            button.DpiChangedAfterParent += delegate { fit(); };
        }

        private static FlowLayoutPanel Buttons(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
            row.Controls.AddRange(controls);
            return row;
        }

        private void SaveMemory()
        {
            var previous = runtime.Store.GetConversationPreferences();
            if (previous.Enabled && (!memoryEnabled.Checked || retention.Value < previous.RetentionDays) &&
                !SanityCheck.Confirm(this, "Apply change", !memoryEnabled.Checked ?
                    "Turning off saved exchanges permanently deletes all of them on this PC." :
                    "Shortening retention will immediately delete exchanges older than " + retention.Value + " days.",
                    "Cancel to keep your current setting. Export a copy first if you want to keep those conversations."))
            {
                memoryEnabled.Checked = previous.Enabled;
                retention.Value = previous.RetentionDays;
                return;
            }
            runtime.Store.SetConversationPreferences(memoryEnabled.Checked, (int)retention.Value);
            if (!memoryEnabled.Checked)
                runtime.ResetContext();
            RefreshHistory();
            feedback.Text = "Memory settings saved.";
        }

        private void Remember()
        {
            string result = runtime.RememberLastExchange();
            RefreshHistory();
            feedback.Text = result;
        }

        private void RefreshHistory()
        {
            var prefs = runtime.Store.GetConversationPreferences();
            IList<ConversationExchange> items = runtime.Store.SearchConversationExchanges(search.Text, 100);
            history.Items.Clear();
            for (int index = items.Count - 1; index >= 0; index--)
                history.Items.Add(new ExchangeItem(items[index]));
            remember.Enabled = prefs.Enabled && runtime.LastQuestion != null && runtime.LastAnswer != null;
            ShowSelection();
        }

        private void ShowSelection()
        {
            var item = history.SelectedItem as ExchangeItem;
            saveEdit.Enabled = delete.Enabled = question.Enabled = answer.Enabled = item != null;
            question.Text = item == null ? "" : item.Value.UserText;
            answer.Text = item == null ? "" : item.Value.AssistantText;
        }

        private void SaveEdit()
        {
            var item = history.SelectedItem as ExchangeItem;
            if (item != null && (item.Value.UserText != question.Text || item.Value.AssistantText != answer.Text) &&
                SanityCheck.Confirm(this,"Save edit","This replaces the stored question and answer. You cannot undo this edit.",
                    "Cancel and copy the original exchange before editing.") &&
                runtime.Store.UpdateConversationExchange(item.Value.Id, question.Text, answer.Text))
            {
                runtime.ResetContext();
                RefreshHistory();
                feedback.Text = "Saved exchange updated.";
            }
        }

        private void Delete()
        {
            var item = history.SelectedItem as ExchangeItem;
            if (item != null && SanityCheck.Confirm(this,"Delete exchange",
                "This permanently removes the selected exchange from saved history.",
                "Cancel to copy it first, or edit just the part you want to remove."))
            {
                runtime.Store.DeleteConversationExchange(item.Value.Id);
                runtime.ResetContext();
                RefreshHistory();
                feedback.Text = "Exchange deleted.";
            }
        }

        private void Clear()
        {
            if (!SanityCheck.Confirm(this,"Clear all","This permanently deletes every saved exchange, including any hidden by your search.",
                "Cancel to export a copy first, or delete just one selected exchange."))
                return;
            runtime.Store.ClearConversationHistory();
            runtime.ResetContext();
            RefreshHistory();
            feedback.Text = "Saved exchanges cleared.";
        }

        private void Export()
        {
            using (var picker = new SaveFileDialog { Title = "Export to a new plaintext file", Filter = "JSON files (*.json)|*.json",
                AddExtension = true, DefaultExt = "json", OverwritePrompt = false, FileName = RoninIdentity.Key + "-exchanges.json" })
            {
                if (picker.ShowDialog(this) != DialogResult.OK)
                    return;
                using (var content = new StringWriter())
                {
                    int count = runtime.Store.ExportConversationHistory(content);
                    using (var file = new FileStream(picker.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                        writer.Write(content.ToString());
                    feedback.Text = "Exported " + count + " saved exchanges.";
                }
            }
        }

        private void Report(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                if (!(Program.IsStorageError(error) || error is Win32Exception ||
                    error is System.Security.Cryptography.CryptographicException))
                    throw;
                feedback.Text = "Could not apply that change. Check the settings and choose a new file for exports.";
            }
        }

        private sealed class ExchangeItem
        {
            internal readonly ConversationExchange Value;
            internal ExchangeItem(ConversationExchange value) { Value = value; }
            public override string ToString()
            {
                string text = Value.UserText.Replace('\r', ' ').Replace('\n', ' ');
                return Value.CreatedUtc.ToLocalTime().ToString("g") + "   " + (text.Length > 95 ? text.Substring(0, 95) : text);
            }
        }
    }
}
