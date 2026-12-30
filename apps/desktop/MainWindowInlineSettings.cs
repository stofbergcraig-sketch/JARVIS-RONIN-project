using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private TableLayoutPanel railOptions, railSpeech;
        private DesktopButton detailChoice, motionChoice, openPreferences, voiceDetails;
        private HermesCheckBox listenSwitch, handsFreeSwitch, paceSwitch;
        private Label railIdentity;
        private Form activeSheet;
        private bool syncingRail;
        private static readonly string[] depthNames = {"Auto","Short","Full"};

        private HermesCheckBox RailSwitch(string title, Action<bool> change)
        {
            var control = new HermesCheckBox { Text=title, Name=title.Replace(" ",""), Dock=DockStyle.Fill,
                AccessibleName=title, SwitchFace=true, RightSwitch=true, Margin=Padding.Empty,
                BackColor=Paper.Card, ForeColor=Paper.Ink, TextAlign=ContentAlignment.MiddleLeft };
            control.CheckedChanged+=delegate {
                if (!syncingRail) ChangePreference(()=>change(control.Checked));
            };
            return control;
        }

        private void ChangePreference(Action change)
        {
            try { if (!closing && assistant!=null && !hasTurn) change(); }
            catch(Exception e)
            {
                if(!Program.IsStorageError(e)) throw;
                voiceStatus.Text="Could not save that preference.";
            }
            finally { SyncInlineSettings(); }
        }

        private void InstallInlineSettings(TableLayoutPanel switches)
        {
            railOptions=Grid(1,4);
            railSpeech=Grid(1,5);
            railOptions.BackColor=railSpeech.BackColor=Paper.Card;
            settingsCard.Content.Controls.Add(railOptions);
            voiceCard.Content.Controls.Add(railSpeech);
            railOptions.RowStyles.Add(new RowStyle(SizeType.Percent,52));
            for(int i=0;i<3;i++)railOptions.RowStyles.Add(new RowStyle(SizeType.Percent,16));
            for(int i=0;i<5;i++)railSpeech.RowStyles.Add(new RowStyle(SizeType.Percent,20));
            railOptions.Controls.Add(switches,0,0);
            detailChoice=ActionLink("RailDepth","Reply length","Switch between automatic, short and full replies.",()=>ChangePreference(()=>{
                var current=assistant.Store.ReadDialogue();
                current.Depth=(current.Depth+1)%depthNames.Length;
                assistant.Store.SaveDialogue(current);
                assistant.PublishDialogue();
            }));
            motionChoice=ActionLink("RailHover","Hover","Cycle through button effects. Reduce motion takes precedence.",()=>ChangePreference(()=>{
                var next=assistant.EditPreferences();
                next.ButtonHover=(next.ButtonHover+1)%DesktopButton.HoverNames.Length;
                assistant.Apply(next);
            }));
            openPreferences=ActionLink("RailPreferences","All preferences  ›","Conversation, appearance, project tools and privacy.",()=>assistantItem.PerformClick());
            railOptions.Controls.Add(detailChoice,0,1);
            railOptions.Controls.Add(motionChoice,0,2);
            railOptions.Controls.Add(openPreferences,0,3);
            railIdentity=new Label{Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty,
                Name="RailIdentity",AutoEllipsis=true,BackColor=Paper.Card,ForeColor=Paper.Title};
            listenSwitch=RailSwitch("Wake listening", value=>{
                wakeEnabled=value;
                SavePlayerOptions();
                ApplyVoiceSettings();
            });
            handsFreeSwitch=RailSwitch("Hands-free",value=>{
                var prefs=assistant.EditPreferences();
                prefs.HandsFree=value;
                assistant.Apply(prefs);
                if(!value) followUps=0;
            });
            paceSwitch=RailSwitch("Adaptive pace",value=>{
                var prefs=assistant.EditPreferences();
                prefs.AdaptiveSpeech=value;
                assistant.Apply(prefs);
            });
            voiceDetails=ActionLink("VoicePreferences","Source, mic & greeting  ›","Local HERMES voice, microphone and greeting options.",()=>voiceItem.PerformClick());
            railSpeech.Controls.Add(railIdentity,0,0);
            railSpeech.Controls.Add(listenSwitch,0,1);
            railSpeech.Controls.Add(handsFreeSwitch,0,2);
            railSpeech.Controls.Add(paceSwitch,0,3);
            railSpeech.Controls.Add(voiceDetails,0,4);
            settingsCard.Header.Click+=delegate {SyncInlineSettings();};
            voiceCard.Header.Click+=delegate {SyncInlineSettings();};
            SyncInlineSettings();
        }

        private void SyncInlineSettings()
        {
            if(railSpeech==null || railSpeech.IsDisposed || closing)return;
            syncingRail=true;
            try
            {
                bool available=assistant!=null && !hasTurn;
                detailChoice.Enabled=openPreferences.Enabled=available;
                motionChoice.Enabled=available && !assistant.Preferences.ReduceMotion;
                if(assistant==null) return;
                var options=assistant.Preferences;
                detailChoice.Text="Replies   ·   "+depthNames[assistant.Dialogue.Depth];
                motionChoice.Text="Hover   ·   "+(options.ReduceMotion?"Reduced":DesktopButton.HoverNames[options.ButtonHover]);
                railIdentity.Text="HERMES   ·   Local voice";
                dockTips.SetToolTip(railIdentity,WindowsVoice.ActiveProfile(options.Voice));
                listenSwitch.Checked=wakeEnabled;
                handsFreeSwitch.Checked=options.HandsFree;
                paceSwitch.Checked=options.AdaptiveSpeech;
            }
            finally { syncingRail=false; }
        }

        private void FitInlineSettings()
        {
            int pad=U(shortGutters?7:12);
            int line=Math.Max(U(32), DashboardFont(13).Height+U(9));
            settingsCard.ContentHeight=line*8+pad;
            voiceCard.ContentHeight=line*5+pad;
            railIdentity.ForeColor=Paper.Title;
            foreach(Control c in new Control[]{detailChoice,motionChoice,openPreferences,railIdentity,listenSwitch,handsFreeSwitch,paceSwitch,voiceDetails})
            {
                c.Font=DashboardFont(13);
                if(c is Button)c.Margin=new Padding(0,U(2),0,U(2));
            }
        }

        // Keep the real editors, permission checks and save handlers. They occupy
        // the current client area as child controls, including in the mini-player.
        private async Task<DialogResult> ShowInlineSheet(Form page, string title)
        {
            if(activeSheet!=null || closing)return DialogResult.Cancel;
            activeSheet=page;
            var ended=new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var host=Grid(1,2);
            var viewport=new Panel { Dock=DockStyle.Fill, BackColor=Paper.Ground, AutoScroll=true, Margin=Padding.Empty };
            bool enabled=root.Enabled;
            DesktopButton back=null;
            try
            {
                host.Name="InlinePreferences";
                host.AccessibleName=title;
                host.BackColor=Paper.Ground;
                host.RowStyles.Add(new RowStyle(SizeType.Absolute,ScalePixels(48)));
                host.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                var headerRow=Grid(2,1);
                headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,ScalePixels(102)));
                headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                back=ActionLink("ClosePreferences","‹  Back","Return to RONIN. Esc.",page.Close);
                back.Margin=new Padding(ScalePixels(6));
                headerRow.Controls.Add(back,0,0);
                headerRow.Controls.Add(new Label {Text=title, TextAlign=ContentAlignment.MiddleLeft,
                    ForeColor=Paper.Title, BackColor=Paper.Ground, Font=DashboardFont(15,FontStyle.Bold),
                    Dock=DockStyle.Fill, AutoEllipsis=true, Padding=new Padding(ScalePixels(8),0,0,0)},1,0);
                host.Controls.Add(headerRow,0,0);
                host.Controls.Add(viewport,0,1);
                // MinimumSize has already been scaled by WinForms on some monitors.
                // Scale the original logical size exactly once when the owner moves.
                var minimum=page is VoiceSettingsDialog ? VoiceSettingsDialog.LogicalMinimum : AssistantSettingsDialog.LogicalMinimum;
                page.MinimumSize=Size.Empty;
                page.StartPosition=FormStartPosition.Manual;
                page.FormBorderStyle=FormBorderStyle.None;
                // A new Framework editor otherwise inherits the primary monitor's
                // scale even when the dashboard is on a high-DPI display. Let
                // Windows initialise it at the correct DPI before mounting it.
                // It stays hidden until parented, so no second window appears.
                if (page.DeviceDpi!=DeviceDpi)
                {
                    page.Location=Screen.PrimaryScreen.WorkingArea.Location;
                    var handle=page.Handle;
                    page.Location=Screen.FromControl(this).WorkingArea.Location;
                }
                page.TopLevel=false;
                page.Name="RoninInlineEditor";
                page.AccessibleName=title;
                page.KeyPreview=true;
                page.KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(e.KeyCode==Keys.Escape && !page.IsDisposed){
                        var combo=page.ActiveControl as ComboBox;
                        if(combo!=null && combo.DroppedDown)return;
                        e.SuppressKeyPress=true;
                        page.Close();
                    }
                };
                page.FormClosed+=delegate {ended.TrySetResult(page.DialogResult);};
                page.Disposed+=delegate {ended.TrySetResult(DialogResult.Cancel);};
                bool fitting=false;
                Action fit=()=>{
                    if(fitting || page.IsDisposed || closing || viewport.ClientSize.Width<1)return;
                    fitting=true;
                    try
                    {
                        int width=viewport.ClientSize.Width,height=viewport.ClientSize.Height;
                        int w=Math.Max(ScalePixels(minimum.Width),Math.Min(ScalePixels(910),width));
                        int h=Math.Max(ScalePixels(minimum.Height),height-(w>width?SystemInformation.HorizontalScrollBarHeight:0));
                        page.SetBounds(Math.Max(0,(width-w)/2)+viewport.AutoScrollPosition.X,viewport.AutoScrollPosition.Y,w,h);
                    }
                    finally {fitting=false;}
                };
                viewport.SizeChanged+=delegate {fit();};
                root.Enabled=false;
                Controls.Add(host);
                host.BringToFront();
                viewport.Controls.Add(page);
                fit();
                page.Show();
                fit();
                if(!page.IsDisposed && !page.ContainsFocus)page.SelectNextControl(null,true,true,true,true);
                return await ended.Task;
            }
            finally
            {
                activeSheet=null;
                // The window's ToolTip holds the temporary button and its page.Close delegate.
                if (back!=null && !closing) dockTips.SetToolTip(back,null);
                host.Dispose();
                if(!closing && !IsDisposed && !Disposing)
                {
                    root.Enabled=enabled;
                    // Flush cached layout arguments that reference the discarded sheet.
                    PerformLayout();
                    SyncInlineSettings();
                    if(command.CanFocus)command.Focus();
                }
            }
        }
    }
}
