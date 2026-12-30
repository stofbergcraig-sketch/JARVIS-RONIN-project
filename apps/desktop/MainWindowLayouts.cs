using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;
using Timer=System.Windows.Forms.Timer;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Timer layoutDelay;
        private CancellationTokenSource layoutAction;
        private string layoutSignature;
        private bool displayRules;
        private Action displayRefresh;
        private DateTime layoutDeadline;
        private bool LayoutBusy {get{return !Enabled || hasTurn || launchRequest!=null || RoutineActive;}}
        internal static bool SameLayout(DisplayProfiles.Binding reviewed,DisplayProfiles.Binding saved)
        {
            return reviewed!=null && saved!=null && reviewed.Topology==saved.Topology && reviewed.Name==saved.Name &&
                reviewed.Automatic==saved.Automatic && reviewed.OtherScreens==saved.OtherScreens &&
                reviewed.Layout==saved.Layout && reviewed.Targets==saved.Targets;
        }
        private static bool CheckLayoutWindows(WorkspaceMove move,List<WorkspaceMove> moves)
        {
            return move!=null && !move.Minimized && !moves.Any(m=>m.Handle==move.Handle);
        }
        private void StartDisplayLayouts()
        {
            try
            {
                displayRules=settings.ReadPersonal<DisplayProfiles>().Rules.Count>0;
                if(displayRules)layoutSignature=DisplayTopology.Read().Id;
            }
            catch(Exception e){if(!Program.IsStorageError(e))throw;}
            layoutDelay=new Timer{Interval=1600};
            layoutDelay.Tick+=delegate {CheckDisplayChange();};
            personalCancel+=StopPendingLayout;
        }
        private void StopPendingLayout()
        {
            if(layoutDelay!=null)layoutDelay.Stop();
            layoutDeadline=DateTime.MinValue;
        }
        private void CheckDisplayChange()
        {
            if(layoutDelay==null)return;
            layoutDelay.Stop();
            if(closing || IsDisposed || layoutDeadline==DateTime.MinValue)return;
            bool expired=DateTime.UtcNow>=layoutDeadline;
            if(!expired && (LayoutBusy || layoutAction!=null))
            {
                // A short voice turn or launch prompt must not swallow the only reconnect event.
                layoutDelay.Interval=500;layoutDelay.Start();return;
            }
            layoutDeadline=DateTime.MinValue;
            if(displayRefresh!=null)displayRefresh();
            if(!displayRules || VoicePolicy.PrivateReview)return;
            try
            {
                var setup=DisplayTopology.Read();
                if(setup.Id==layoutSignature)return;
                layoutSignature=setup.Id;
                var rule=settings.ReadPersonal<DisplayProfiles>().Find(setup.Id);
                if(rule==null)return;
                if(expired || !setup.Identified || !rule.Automatic)
                {DisplayNote("Saved layout available. Open Display layouts to restore "+rule.Name+".");return;}
                ApplyDisplayRule(true);
            }
            catch(Exception ex){if(!Program.IsStorageError(ex))throw;DisplayNote("Check saved layouts. No windows moved.");}
        }
        private void DisplayArrangementChanged()
        {
            DismissReplyCaption();
            if(closing || layoutDelay==null || !displayRules && displayRefresh==null)return;
            if(layoutAction!=null)layoutAction.Cancel();
            if(layoutDeadline==DateTime.MinValue)layoutDeadline=DateTime.UtcNow.AddSeconds(15);
            layoutDelay.Interval=1600;
            layoutDelay.Stop();layoutDelay.Start();
        }
        private void EndDisplayLayouts()
        {
            personalCancel-=StopPendingLayout;
            if(layoutAction!=null)layoutAction.Cancel();
            if(layoutDelay!=null){layoutDelay.Dispose();layoutDelay=null;}
        }
        private void DisplayNote(string message)
        {
            if(closing || IsDisposed)return;
            ShowState(message);
            if(personal!=null && !personal.IsDisposed && personal.Page==PersonalTool.Displays)personal.Current.Note(message);
        }
        private async void ApplyDisplayRule(bool automatic)
        {
            if(closing || IsDisposed)return;
            if(layoutAction!=null || LayoutBusy){DisplayNote("Finish the current action before restoring windows.");return;}
            if(VoicePolicy.PrivateReview){DisplayNote("Window movement is disabled during isolated checks.");return;}
            using(var job=new CancellationTokenSource())
            {
                layoutAction=job;job.CancelAfter(14000);
                Action stop=job.Cancel;personalCancel+=stop;
                int moved=0;
                try
                {
                    var token=job.Token;
                    var current=DisplayTopology.Read();
                    var selected=settings.ReadPersonal<DisplayProfiles>().Find(current.Id);
                    if(selected==null || automatic && !current.Identified){DisplayNote("Save a workspace for these screens first.");return;}
                    var slots=settings.GetWorkspace(selected.Name);
                    var apps=await Task.Run(()=>WindowsLocalTools.WorkspaceTargets(settings),token);
                    token.ThrowIfCancellationRequested();
                    if(LayoutBusy || closing || current.Id!=DisplayTopology.Read().Id)throw new OperationCanceledException();
                    if(!DisplayProfiles.Allowed(selected,current.Id,slots,apps,current.Numbers,automatic))
                    {DisplayNote("The workspace, app access or screens changed. Review the link again.");return;}
                    if(!automatic && (personal==null || personal.IsDisposed || personal.Page!=PersonalTool.Displays ||
                        !personal.Current.Confirm("Restore only the open, unambiguous windows for "+String.Join(", ",slots.Select(s=>s.Alias))+"? You can undo this in Workspaces.")))return;
                    var previous=new List<WorkspaceMove>();
                    using(var guard=PilotGuard.Arm())
                    {
                        foreach(var slot in slots)
                        {
                            token.ThrowIfCancellationRequested();
                            if(guard.Paused || LayoutBusy || closing || current.Id!=DisplayTopology.Read().Id)throw new OperationCanceledException();
                            var move=await Task.Run(()=>{
                                try{return WindowsLocalTools.FindWorkspaceWindow(apps[slot.Alias],selected.OtherScreens,token);}
                                catch(InvalidOperationException){return null;}
                                catch(System.ComponentModel.Win32Exception){return null;}
                            },token);
                            if(!CheckLayoutWindows(move,previous))continue;
                            // A modal approval or the last move may have outlived a permission or workspace edit.
                            var fresh=await Task.Run(()=>WindowsLocalTools.WorkspaceTargets(settings),token);
                            token.ThrowIfCancellationRequested();
                            if(guard.Paused || LayoutBusy || closing || current.Id!=DisplayTopology.Read().Id ||
                                !SameLayout(selected,settings.ReadPersonal<DisplayProfiles>().Find(current.Id)) ||
                                !DisplayProfiles.Allowed(selected,current.Id,settings.GetWorkspace(selected.Name),fresh,current.Numbers,automatic))
                                throw new OperationCanceledException();
                            try
                            {
                                if(previous.Count==0)workspaceUndo.Clear();
                                previous.Add(move);workspaceUndo.Add(move);
                                bool ok=await Task.Run(()=>!guard.Paused && WindowsLocalTools.PlaceWorkspaceWindow(move,slot,false,selected.OtherScreens,token),token);
                                if(ok)moved++;
                            }
                            catch(InvalidOperationException){ /* ambiguous or protected, never guess */ }
                            catch(System.ComponentModel.Win32Exception){ /* unavailable window */ }
                        }
                    }
                    string summary="Restored "+moved+" of "+slots.Count+" windows. "+(moved==slots.Count?"Undo in Workspaces.":"Skipped closed, minimised, duplicate or unavailable windows.");
                    DisplayNote(summary);AddRecap("Display layout",summary,DateTime.UtcNow);
                }
                catch(OperationCanceledException){DisplayNote("Layout stopped after "+moved+" verified moves. Use Undo in Workspaces if needed.");}
                catch(Exception e)
                {
                    if(!Program.IsStorageError(e))throw;
                    DisplayNote("Couldn’t finish this layout. Review the windows in Workspaces.");
                }
                finally{personalCancel-=stop;layoutAction=null;}
            }
        }
        private void LayoutRequest(string prompt,CommandSource source,ref bool handled)
        {
            switch(prompt.ToLowerInvariant())
            {
                case "restore this layout":case "restore my monitor layout":case "restore display layout":
                    handled=true;OpenPersonalTool(PersonalTool.Displays);ApplyDisplayRule(false);break;
                case "stop restoring my layout":
                    handled=true;StopPendingLayout();if(layoutAction!=null)layoutAction.Cancel();break;
            }
        }
        private void LayoutsPage(ToolSheet sheet)
        {
            sheet.Section("Connected screens");
            var screens=sheet.Label("");
            var names=sheet.Choice("Saved workspace");
            var preview=sheet.Readout("Layout preview",85);
            var multi=sheet.Check("Allow this layout to move windows on other screens",false);
            var automatic=sheet.Check("Restore on reconnect or disconnect for this exact setup",false);
            sheet.Label("Only already-open, unambiguous windows move. Closed or minimised apps stay put. Move the mouse more than 15 pixels, click or press a key to take over.");
            var links=sheet.List("Display links",82);
            string shownSetup=null,shownLayout=null;
            Action refresh=()=>{
                var current=DisplayTopology.Read();
                var rules=settings.ReadPersonal<DisplayProfiles>();
                var rule=rules.Find(current.Id);
                screens.Text=current.Label;
                shownSetup=current.Id;
                links.Items.Clear();links.Items.AddRange(rules.Rules.Cast<object>().ToArray());
                if(rule!=null)links.SelectedItem=rule;
                shownLayout=null;preview.Text="No saved workspace selected.";
                names.Items.Clear();names.Items.AddRange(settings.WorkspaceNames().Cast<object>().ToArray());
                names.SelectedIndex=rule==null?-1:names.Items.IndexOf(rule.Name);
                if(names.SelectedIndex<0 && names.Items.Count>0)names.SelectedIndex=0;
                automatic.Enabled=current.Identified;
                multi.Checked=rule!=null && rule.OtherScreens;automatic.Checked=current.Identified && rule!=null && rule.Automatic;
                displayRules=rules.Rules.Count>0;
                sheet.Note(names.Items.Count==0?"Save an arrangement in Workspaces first.":!current.Identified?
                    "This display can’t be identified reliably. You can restore it manually.":rule==null?"Choose a workspace, then link this setup.":"This setup is linked to "+rule.Name+".");
            };
            names.SelectedIndexChanged+=delegate {
                try
                {
                    var slots=names.SelectedIndex<0?null:settings.GetWorkspace((string)names.SelectedItem);
                    shownLayout=slots==null?null:DisplayProfiles.LayoutStamp(slots);
                    preview.Text=slots==null?"No saved workspace selected.":String.Join(Environment.NewLine,slots.Select(s=>s.Alias+"    →    Screen "+s.Monitor+(s.Maximised?"    ·    Maximised":"")));
                }
                catch(Exception e){if(!Program.IsStorageError(e))throw;shownLayout=null;preview.Text="Layout unavailable.";}
            };
            sheet.Line(sheet.Button("Workspaces…",()=>{
                OpenWorkspaceManager(names.SelectedItem as string??"default",names.SelectedIndex<0,CommandSource.Desktop);
                if(!sheet.IsDisposed)refresh();
            }),sheet.Button("Link this setup",()=>{
                if(VoicePolicy.PrivateReview){sheet.Note("Linking windows is disabled during isolated checks.");return;}
                if(layoutAction!=null || names.SelectedIndex<0){sheet.Note("Choose a saved workspace first.");return;}
                var setup=DisplayTopology.Read();
                if(shownSetup!=setup.Id){refresh();return;}
                var name=(string)names.SelectedItem;
                var slots=settings.GetWorkspace(name);
                if(slots==null || shownLayout!=DisplayProfiles.LayoutStamp(slots)){refresh();sheet.Note("Workspace changed. Review the new positions first.");return;}
                if(slots==null || slots.Any(s=>!setup.Numbers.Contains(s.Monitor) || !WorkspaceSlot.Allowed(s.Monitor,multi.Checked)))
                {sheet.Note("Check the destination screens and your other-screen permission.");return;}
                if(automatic.Checked && !setup.Identified){sheet.Note("Use manual restore on these displays.");return;}
                var targets=DisplayProfiles.TargetStamp(slots,WindowsLocalTools.WorkspaceTargets(settings));
                if(targets==null){sheet.Note("An approved app has changed. Review the workspace before linking.");return;}
                var rules=settings.ReadPersonal<DisplayProfiles>();var prior=rules.Find(setup.Id);
                var proposed=new DisplayProfiles.Binding{Topology=setup.Id,Label=setup.Label,Name=name,OtherScreens=multi.Checked,
                    Automatic=automatic.Checked,Layout=DisplayProfiles.LayoutStamp(slots),Targets=targets};
                if(!sheet.Confirm((prior==null?"Link":"Replace the link to")+" this screen setup with "+name+"? "+
                    (automatic.Checked?"When this setup returns, Ronin can move "+String.Join(", ",slots.Select(i=>i.Alias))+" without asking again.":"Ronin will ask before restoring.")))return;
                if(sheet.IsDisposed || closing)return;
                rules=settings.ReadPersonal<DisplayProfiles>();
                var saved=rules.Find(setup.Id);
                if(layoutAction!=null || setup.Id!=DisplayTopology.Read().Id || (prior==null?saved!=null:!SameLayout(prior,saved)) ||
                    !DisplayProfiles.Allowed(proposed,setup.Id,settings.GetWorkspace(name),WindowsLocalTools.WorkspaceTargets(settings),setup.Numbers,proposed.Automatic))
                {refresh();sheet.Note("The setup or permissions changed. Review the link again.");return;}
                if(saved!=null)rules.Rules.Remove(saved);
                rules.Rules.Add(proposed);
                settings.SavePersonal(rules);layoutSignature=setup.Id;refresh();
            }),sheet.Button("Restore now",()=>ApplyDisplayRule(false)),sheet.Button("Remove link",()=>{
                if(links.SelectedItem==null || layoutAction!=null)return;
                var key=(DisplayProfiles.Binding)links.SelectedItem;
                var rules=settings.ReadPersonal<DisplayProfiles>();
                rules.Rules.RemoveAll(r=>r.Topology==key.Topology);
                settings.SavePersonal(rules);refresh();sheet.Note("Link removed. Your saved workspace is unchanged.");
            }));
            displayRefresh=()=>{
                if(sheet.IsDisposed)return;
                try {refresh();}catch(Exception e){if(!Program.IsStorageError(e))throw;sheet.Note("Display setup unavailable.");}
            };
            sheet.Disposed+=delegate {displayRefresh=null;};
            refresh();
        }
    }
}
