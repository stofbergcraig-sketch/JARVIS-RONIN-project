using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly List<WorkspaceMove> workspaceUndo = new List<WorkspaceMove>();

        internal static bool WorkspaceIntent(string text, out string name, out bool capture)
        {
            string phrase = IntentRouter.CommandText(text).Trim().TrimEnd('.', '?', '!').ToLowerInvariant();
            var save = Regex.Match(phrase, @"^(?:please )?(?:save|remember|capture) (?:this |my |the )?(?:layout|workspace)(?: as (?:my )?(.+?)(?: workspace)?)?$");
            var restore = Regex.Match(phrase, @"^(?:please )?(?:prepare|restore|show|open|preview|load|manage) (?:my |the )?(?:(.+?) )?workspaces?(?: (.+))?$");
            capture = save.Success;
            name = WorkspaceSlot.Name(capture ? save.Groups[1].Value : restore.Groups[1].Value + restore.Groups[2].Value) ?? "default";
            return capture || restore.Success || phrase == "workspaces" || phrase == "undo workspace";
        }

        private bool TryWorkspace(string text, CommandSource source)
        {
            string name;
            bool capture;
            if (!WorkspaceIntent(text, out name, out capture)) return false;
            Append("You", text, ink);
            OpenWorkspaceManager(name, capture, source);
            return true;
        }

        private void ShowWorkspaces()
        {
            OpenWorkspaceManager("default", false, CommandSource.Desktop);
        }

        private void OpenWorkspaceManager(string name, bool capture, CommandSource source)
        {
            if(layoutAction!=null){ShowState("Finish restoring the display layout or say Stop first.");return;}
            if (!storageAvailable || settings == null || hasTurn || launchRequest != null || RoutineActive)
            {
                SayRoutine("Workspaces need local storage and an idle session.", source);
                return;
            }
            if (voice != null) { CancelVoice(); voice.SuspendWake(true); }
            string result = "Workspace preview closed. Nothing was moved.";
            try
            {
                using (var dialog = new WorkspaceDialog(this, name, capture))
                {
                    dialog.ShowDialog(this);
                    result = dialog.Outcome ?? result;
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                result = "I couldn’t read the saved workspaces.";
            }
            finally { if (voice != null && !closing) voice.SuspendWake(false); }
            if (!closing) SayRoutine(result, source);
        }

        private sealed class WorkspaceDialog : Form
        {
            private readonly MainWindow host;
            private readonly ComboBox names;
            private readonly CheckedListBox preview;
            private readonly Label status;
            private readonly Button save, restore, undo, cancel, capture, remove, tile;
            private readonly HermesCheckBox multi, launch;
            private Dictionary<string,LaunchCandidate> apps;
            private List<WorkspaceSlot> layout = new List<WorkspaceSlot>();
            private CancellationTokenSource pending;
            private bool closeOnStop;
            internal string Outcome;

            internal WorkspaceDialog(MainWindow owner, string initial, bool startCapture)
            {
                host = owner;
                Text = RoninIdentity.Display + "  ·  Workspaces";
                BackColor = host.surface;
                ForeColor = host.ink;
                SuspendLayout();
                WindowEntrance.Prepare(this);
                AutoScaleDimensions = new SizeF(96,96);
                Font = new Font("Segoe UI",10);
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.CenterParent;
                AutoScaleMode = AutoScaleMode.Dpi;
                MinimumSize = new Size(580, 425);
                ClientSize = new Size(735, 508);
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 7, Padding = new Padding(16) };
                Controls.Add(grid);
                for (int i = 0; i < 6; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f/6));
                foreach (int height in new[] {36,46,38,0,43,60,48})
                    grid.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.Absolute,height));
                Span(grid,new Label {Text="Workspaces   /   Review windows before applying",ForeColor=Paper.Ink,
                    TextAlign=ContentAlignment.MiddleLeft},0,0,6);
                names = new ComboBox { FlatStyle=FlatStyle.Flat, BackColor=host.surface, ForeColor=host.ink,
                    AccessibleName="Workspace name", MaxLength=40 };
                Span(grid,names,0,1,3);
                capture = host.MakeButton("Capture layout",false);
                Span(grid,capture,3,1,2);
                remove = host.MakeButton("Delete",false);
                grid.Controls.Add(remove,5,1);
                Span(grid,new Label {Text="Select up to eight apps, one window each.", ForeColor=host.subdued,
                    TextAlign=ContentAlignment.MiddleLeft},0,2,4);
                tile = host.MakeButton("Preview tiles",false);
                Span(grid,tile,4,2,2);
                preview = new CheckedListBox {BackColor=host.BackColor,ForeColor=host.ink, BorderStyle=BorderStyle.None,
                    CheckOnClick=true, HorizontalScrollbar=true, IntegralHeight=false, AccessibleName="Workspace preview"};
                Span(grid,preview,0,3,6);
                multi = new HermesCheckBox { Text="Allow other displays this time", ForeColor=host.ink };
                launch = new HermesCheckBox { Text="Open missing apps", ForeColor=host.ink, Checked=Screen.AllScreens.Length==1 };
                Span(grid,multi,0,4,3);
                Span(grid,launch,3,4,3);
                multi.Enabled = Screen.AllScreens.Length > 1;
                status = new Label {ForeColor=host.subdued,Text="Checking available apps…"};
                Span(grid,status,0,5,6);
                save = host.MakeButton("Save layout",false);
                ((DesktopButton)save).CompactLabel="Save";
                undo = host.MakeButton("Undo moves",false);
                restore = host.MakeButton("Apply selected",true);
                cancel = host.MakeButton("Close",false);
                Span(grid,save,0,6,1);
                Span(grid,undo,1,6,2);
                Span(grid,restore,3,6,2);
                Span(grid,cancel,5,6,1);
                CancelButton = cancel;
                names.Text = initial;
                RefreshNames();
                names.SelectionChangeCommitted += delegate { PreviewSaved(names.SelectedItem as string); };
                capture.Click += delegate { Scan(false); };
                tile.Click += delegate {
                    var selected = SelectedSlots();
                    if (selected == null) return;
                    Display(WorkspaceSlot.Tile(selected));
                    status.Text="Tile preview only. Apply to arrange these windows or save as a new layout. Capture again to reset.";
                };
                save.Click += delegate { ChangeSaved(false); };
                remove.Click += delegate { ChangeSaved(true); };
                restore.Click += delegate { Apply(false); };
                undo.Click += delegate { Apply(true); };
                cancel.Click += delegate { if (pending == null) Close(); else pending.Cancel(); };
                FormClosing += (s,e) => {
                    if (pending == null) return;
                    pending.Cancel();
                    if (e.CloseReason == CloseReason.UserClosing) { e.Cancel=true; closeOnStop=true; }
                };
                Shown += delegate { Scan(!startCapture); };
                ResumeLayout(true);
            }

            private static void Span(TableLayoutPanel grid,Control control,int x,int y,int width)
            {
                control.Dock=DockStyle.Fill;
                grid.Controls.Add(control,x,y);
                grid.SetColumnSpan(control,width);
            }

            private void RefreshNames()
            {
                string keep = names.Text;
                names.Items.Clear();
                foreach(var key in host.settings.WorkspaceNames()) names.Items.Add(key);
                names.Text=keep;
            }

            private void ChangeSaved(bool deleting)
            {
                var name = WorkspaceSlot.Name(names.Text);
                if (name == null) { status.Text="Use a name with letters, numbers, spaces or hyphens."; return; }
                var selected = SelectedSlots();
                if (!deleting && selected == null) return;
                bool exists = names.Items.Contains(name);
                if (deleting && !exists) { status.Text="Choose a saved layout to delete."; return; }
                if (exists && !SanityCheck.Confirm(this,deleting ? "Delete layout" : "Replace layout",
                    "This removes the saved window positions for “" + name + "”. The apps themselves are unaffected.",
                    "Cancel and save the layout under another name to keep both arrangements.")) return;
                try
                {
                    bool done = deleting ? host.settings.DeleteWorkspace(name) : host.settings.SaveWorkspace(name,selected);
                    RefreshNames();
                    if (done && deleting) Display(new List<WorkspaceSlot>());
                    if (done) Outcome = status.Text = "Workspace “" + name + "” " + (deleting ? "deleted." : "saved.");
                    else status.Text = "Couldn’t save this change. You can keep up to 20 layouts.";
                }
                catch (Exception ex) { if (!Program.IsStorageError(ex)) throw; status.Text="Couldn’t update workspace storage."; }
            }

            private List<WorkspaceSlot> SelectedSlots()
            {
                var selected = preview.CheckedIndices.Cast<int>().Select(index => layout[index]).ToList();
                if (selected.Count > 0 && selected.Count <= 8) return selected;
                status.Text="Select one to eight apps.";
                return null;
            }

            private void PreviewSaved(string key)
            {
                try
                {
                    var saved = host.settings.GetWorkspace(WorkspaceSlot.Name(key) ?? "default");
                    Display(saved ?? new List<WorkspaceSlot>());
                }
                catch (Exception ex) { if (!Program.IsStorageError(ex)) throw; Display(new List<WorkspaceSlot>()); status.Text="Couldn’t load this layout."; }
            }

            private void Display(List<WorkspaceSlot> slots)
            {
                layout = slots;
                preview.Items.Clear();
                foreach(var slot in layout)
                {
                    LaunchCandidate target;
                    string identity = apps.TryGetValue(slot.Alias, out target) ? target.Target : "Unavailable";
                    string pos = slot.Maximised ? "maximised" : string.Format("{0:0}% × {1:0}% at {2:0}%, {3:0}%",
                        slot.Relative.Width/100d,slot.Relative.Height/100d,slot.Relative.X/100d,slot.Relative.Y/100d);
                    preview.Items.Add(slot.Alias+"    ·    display "+slot.Monitor+"    ·    "+pos+"    ·    "+identity,
                        target != null && preview.Items.Count < 8);
                }
                status.Text = slots.Count == 0 ? "Arrange a single window per app on display 1, then capture. Use Always when opening a custom app in " + RoninIdentity.Spoken + " first."
                    : "Only display 1 by default. Undo restores positions without closing apps. Newly opened apps may appear on their last display.";
                UpdateButtons();
            }

            private void UpdateButtons()
            {
                bool idle = pending == null;
                names.Enabled=preview.Enabled=capture.Enabled=launch.Enabled=idle;
                multi.Enabled=idle && Screen.AllScreens.Length>1;
                remove.Enabled=idle && names.Items.Count>0;
                tile.Enabled=save.Enabled=restore.Enabled=idle && layout.Count>0;
                undo.Enabled=idle && host.workspaceUndo.Count>0;
                cancel.Text=idle ? "Close" : "Stop";
            }

            private async void Scan(bool useSaved)
            {
                bool all = multi.Checked;
                await Run(async token => {
                    status.Text="Checking apps and window positions…";
                    apps=await Task.Run(() => WindowsLocalTools.WorkspaceTargets(host.settings), token);
                    token.ThrowIfCancellationRequested();
                    if (useSaved && names.Items.Contains(names.Text)) PreviewSaved(names.Text);
                    else
                    {
                        var slots=await Task.Run(() => WindowsLocalTools.CaptureWorkspace(apps.Values,all,token),token);
                        token.ThrowIfCancellationRequested();
                        Display(slots);
                    }
                });
            }

            private async Task Run(Func<CancellationToken,Task> work)
            {
                if (pending != null) return;
                pending = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                UpdateButtons();
                try { await work(pending.Token); }
                catch (OperationCanceledException) { Outcome=status.Text="Stopped. Use Undo moves for any completed steps."; }
                catch (Exception ex)
                {
                    if (!Program.IsStorageError(ex) && !(ex is System.ComponentModel.Win32Exception) &&
                        !(ex is System.Security.SecurityException)) throw;
                    Outcome=status.Text="Windows couldn’t verify this layout. Check the apps and capture again.";
                }
                finally
                {
                    pending.Dispose(); pending=null;
                    if (!IsDisposed) { UpdateButtons(); if (closeOnStop) Close(); }
                }
            }

            private async void Apply(bool reverting)
            {
                var selected = reverting ? host.workspaceUndo.Select(m => m.Previous).ToList() : SelectedSlots();
                if (selected == null) return;
                bool all = multi.Checked, open = launch.Checked && !reverting;
                if (selected.Any(s => !WorkspaceSlot.Allowed(s.Monitor,all)))
                { status.Text="This layout includes a protected display. Deselect that app or allow other displays."; return; }
                if (open && selected.Count >= 3 && !SanityCheck.Confirm(this,"Apply layout",
                    "Opening up to " + selected.Count + " apps could slow your PC. Undo restores positions but leaves launched apps open.",
                    "Cancel and uncheck opening missing apps to arrange only the windows you have open.")) return;
                if (open && Screen.AllScreens.Length > 1 && !all &&
                    MessageBox.Show(this,"Windows may open an app on its previous display. " + RoninIdentity.Spoken + " will never move a protected window. Allow launching missing apps this time?",
                    RoninIdentity.Display,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                var moves = reverting ? host.workspaceUndo.ToList() : new List<WorkspaceMove>();
                int verified=0;
                var failed = new List<string>();
                await Run(async token => {
                    for (int i=0; i<selected.Count; ++i)
                    {
                        token.ThrowIfCancellationRequested();
                        var slot = selected[i];
                        status.Text=string.Format("{0} of {1}    ·    {2}", i+1,selected.Count,slot.Alias);
                        try
                        {
                            LaunchCandidate app;
                            if (reverting) app=moves[i].App;
                            else if (!apps.TryGetValue(slot.Alias,out app)) throw new InvalidOperationException();
                            if (!Screen.AllScreens.Any(s => WorkspaceSlot.ScreenNumber(s.DeviceName)==slot.Monitor))
                                throw new InvalidOperationException();
                            var move = await Task.Run(() => {
                                var current = WindowsLocalTools.FindWorkspaceWindow(app,all,token);
                                if (current != null || !open) return current;
                                WindowsLocalTools.OpenWorkspaceApp(host.settings,app,token);
                                for (int poll=0; poll<30; ++poll)
                                {
                                    if (token.WaitHandle.WaitOne(200)) token.ThrowIfCancellationRequested();
                                    current=WindowsLocalTools.FindWorkspaceWindow(app,all,token);
                                    if (current!=null) break;
                                }
                                return current;
                            },token);
                            if (move==null || (reverting && !moves[i].SameAs(move))) throw new InvalidOperationException();
                            if (!reverting)
                            {
                                if (moves.Count==0) host.workspaceUndo.Clear();
                                moves.Add(move);
                                host.workspaceUndo.Add(move);
                            }
                            bool ok = await Task.Run(() => WindowsLocalTools.PlaceWorkspaceWindow(move,slot,
                                reverting && moves[i].Minimized,all,token),token);
                            if (!ok) throw new InvalidOperationException();
                            if (reverting) host.workspaceUndo.Remove(moves[i]);
                            verified++;
                        }
                        catch (Exception ex)
                        {
                            if (!Program.IsStorageError(ex) && !(ex is System.ComponentModel.Win32Exception) &&
                                !(ex is System.Security.SecurityException)) throw;
                            failed.Add(slot.Alias);
                        }
                    }
                    Outcome = status.Text = (reverting ? "Restored " : "Arranged ") + verified + " of " + selected.Count + " windows." +
                        (failed.Count==0 ? "" : " Check for missing, duplicate or protected windows for " + string.Join(", ",failed)+".");
                });
            }
        }
    }
}
