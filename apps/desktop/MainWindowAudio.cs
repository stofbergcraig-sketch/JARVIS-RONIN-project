using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Label outputText, deviceText, speechText;
        private OrbVolumeSlider outputRail, speechRail;
        private Button lower, raise, muteOutput;
        private CheckBox outputPermission;
        private OutputState output;
        private IDisposable outputWatch;
        private bool draining, refreshing;
        private readonly Queue<Change> changes = new Queue<Change>();
        private struct Change
        {
            internal string Question;
            internal int? Level;
            internal bool Relative;
            internal bool? Mute;
            internal bool Write { get { return Level.HasValue || Mute.HasValue; } }
        }

        private static bool IsAudioRequest(string text)
        {
            if (text.Length > 128) return false;
            int gain; int? level; bool relative; bool? silence;
            return LocalIntents.TryVoiceLevel(text,out gain,out relative) ||
                LocalIntents.TrySystemOutput(text,out level,out relative,out silence);
        }

        private bool HandleAudioRequest(string text,CommandSource source,bool composer)
        {
            if (text.Length > 128) return false;
            int gain; int? level; bool relative; bool? silence;
            if (assistant != null && LocalIntents.TryVoiceLevel(text,out gain,out relative))
            {
                if (composer) command.Clear();
                orbVolume.Level = relative ? orbVolume.Level + gain : gain;
                if (voice != null) voice.SetVolume(orbVolume.Level);
                SaveOrbVolume();
                RefreshGain();
                string reply = "My voice is at " + orbVolume.Level + "%." + (QuietSpeech ? " Speech is muted." : "");
                Append("You",text,ink);
                Append(HermesTheme.AssistantName,reply,ink);
                if (!hasTurn)
                {
                    lastReply = reply;
                    if (voice != null && launchRequest == null && !voice.IsTurnActive)
                    {
                        var id = Guid.NewGuid();
                        BeginTurnVoice(source, id);
                        CompleteTurnVoice(new TurnResult(id, TurnState.Complete, reply));
                    }
                }
                UpdateActions();
                return true;
            }
            if (!hasTurn || !LocalIntents.TrySystemOutput(text,out level,out relative,out silence)) return false;
            if (composer) command.Clear();
            QueueOutput(level,relative,silence,text);
            return true;
        }

        private bool CanAdjust()
        {
            try { return settings != null && settings.FindGrant(Capability.VolumeWrite, "output") != null; }
            catch (Exception e) { if (!Program.IsStorageError(e)) throw; return false; }
        }

        private async void SubscribeOutput()
        {
            try
            {
                var observer = await Task.Run(() => EndpointVolume.Watch(delegate {
                    try { if (!closing && IsHandleCreated) BeginInvoke(new Action(() => QueueOutput(null,false,null))); }
                    catch (InvalidOperationException) { }
                }));
                if (closing || IsDisposed) observer.Dispose();
                else outputWatch = observer;
            }
            catch (Exception e)
            {
                if (!(e is System.Runtime.InteropServices.COMException || e is InvalidOperationException)) throw;
                dockTips.SetToolTip(audioButton, "Reopen Audio to refresh the current output.");
            }
            if (!closing && !IsDisposed) QueueOutput(null,false,null);
        }

        // Serialize user gestures. Collapse only device notifications, never clicks.
        private async void QueueOutput(int? level, bool relative, bool? muted, string question = null)
        {
            if (closing || IsDisposed) return;
            var change = new Change { Question=question, Level=level, Relative=relative, Mute=muted };
            if (!change.Write && question == null && refreshing) return;
            if (!change.Write) refreshing = true;
            changes.Enqueue(change);
            if (draining) return;
            draining = true;
            try
            {
                while (changes.Count != 0 && !closing && !IsDisposed)
                {
                    var next = changes.Dequeue();
                    if (!next.Write) refreshing = false;
                    if (next.Write && !CanAdjust())
                    {
                        if (next.Question != null) Append(HermesTheme.AssistantName, "Enable Windows changes in Audio.", ink);
                        ShowState("Allow changes in Audio");
                        RenderOutput();
                        continue;
                    }
                    try
                    {
                        output = await Task.Run(() => EndpointVolume.Apply(next.Level,next.Relative,next.Mute,CancellationToken.None));
                    }
                    catch (Exception error)
                    {
                        if (!(error is System.Runtime.InteropServices.COMException || error is InvalidOperationException ||
                              error is UnauthorizedAccessException || error is System.IO.IOException)) throw;
                        output = null;
                        changes.Clear();
                        refreshing = false;
                        if (!closing && !IsDisposed) ShowState("Check Windows output");
                    }
                    if (!closing && !IsDisposed && next.Question != null)
                    {
                        Append("You",next.Question,ink);
                        Append(HermesTheme.AssistantName,output == null ? "Check Windows output." : output.Describe(),ink);
                    }
                    if (!closing && !IsDisposed && changes.Count == 0) RenderOutput();
                }
            }
            finally { draining = false; }
        }

        private void RenderOutput()
        {
            bool ready = output != null;
            bool permitted = CanAdjust();
            audioButton.AccessibleDescription = ready ? output.Describe() : "Open Audio to check output";
            dockTips.SetToolTip(audioButton,audioButton.AccessibleDescription);
            if (ready && permitted) SyncMediaOutput(output.Level, output.Muted);
            else DisableMediaOutput();
            if (soundPanel == null) return;
            deviceText.Text = ready ? output.Device : "Check the output device and reopen Audio.";
            outputText.Text = ready ? "Windows   ·   " + output.Level + "%" + (output.Muted ? "   muted" : "") : "Output unavailable";
            if (ready && !outputRail.IsDragging) outputRail.Level = output.Level;
            outputRail.Enabled = lower.Enabled = raise.Enabled = muteOutput.Enabled = ready && permitted;
            muteOutput.Text = ready && output.Muted ? "Unmute Windows" : "Mute Windows";
            muteOutput.AccessibleName = muteOutput.Text;
            outputPermission.Checked = permitted;
        }

        private void ShowAudio(Button anchor)
        {
            if (soundPanel != null) { soundPanel.Close(); return; }
            CloseSurface();
            var panel = UtilityWindow("Audio",new Size(330,292));
            soundPanel = panel;
            if(!SystemInformation.HighContrast) panel.BackColor=PanelStyle.Canvas;
            panel.StartPosition = FormStartPosition.Manual;
            panel.FormBorderStyle = FormBorderStyle.FixedToolWindow;
            panel.KeyPreview = true;
            var grid = Grid(1,7);
            foreach (int height in new[]{32,26,32,43,41,35,39}) grid.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
            outputText = MakeLabel("Checking Windows…",12,FontStyle.Bold,ink,ContentAlignment.MiddleLeft);
            deviceText = MakeLabel("",9,FontStyle.Regular,subdued,ContentAlignment.MiddleLeft);
            deviceText.UseMnemonic = false;
            outputRail = new OrbVolumeSlider { Name="WindowsLevel",AccessibleName="Windows level", Dock=DockStyle.Fill,Enabled=false };
            outputRail.Committed += delegate { QueueOutput(outputRail.Level,false,null); };
            outputRail.Adjusted += n => outputText.Text = "Windows   ·   " + n + "%   pending";
            var actions = Grid(3,1);
            foreach(int percent in new[]{26,21,53}) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,percent));
            lower = MakeButton("Down", false);
            lower.AccessibleName = "Volume down";
            lower.Click += delegate { QueueOutput(-5,true,null); };
            raise = MakeButton("Up", false);
            raise.AccessibleName = "Volume up";
            raise.Click += delegate { QueueOutput(5,true,null); };
            muteOutput = MakeButton("Mute Windows", false);
            muteOutput.Click += delegate { if (output != null) { muteOutput.Enabled=false; QueueOutput(null,false,!output.Muted); } };
            actions.Controls.Add(lower,0,0); actions.Controls.Add(raise,1,0); actions.Controls.Add(muteOutput,2,0);
            outputPermission = new HermesCheckBox {Text="Allow Windows volume changes", AccessibleName="Allow Windows volume changes",
                Dock=DockStyle.Fill, Enabled=storageAvailable, BackColor=BackColor};
            outputPermission.Click += delegate {
                try
                {
                    if (!settings.SetGrant(Capability.VolumeWrite,"output",outputPermission.Checked ? "allowed" : null))
                        ShowState("Permission could not be saved");
                }
                catch (Exception e) { if (!Program.IsStorageError(e)) throw; ShowState("Settings unavailable"); }
                RenderOutput();
            };
            speechText = MakeLabel("",11,FontStyle.Bold,ink,ContentAlignment.MiddleLeft);
            speechRail = new OrbVolumeSlider { Name="SpeechLevel", AccessibleName="Speech level", Dock=DockStyle.Fill, Enabled=assistant != null };
            speechRail.Adjusted += n => { orbVolume.Level=n; if (voice != null) voice.SetVolume(n); RefreshGain(); };
            speechRail.Committed += delegate { SaveOrbVolume(); RefreshGain(); };
            var rows = new Control[]{outputText,deviceText,outputRail,actions,outputPermission,speechText,speechRail};
            for(int i=0;i<rows.Length;i++) { rows[i].TabIndex=i; grid.Controls.Add(rows[i],0,i); }
            PanelStyle.Action(lower);
            PanelStyle.Action(raise);
            PanelStyle.Action(muteOutput);
            if(!SystemInformation.HighContrast) speechText.ForeColor=PanelStyle.Primary;
            panel.Controls.Add(grid);
            panel.KeyDown += (s,e) => { if(e.KeyCode==Keys.Escape) { e.Handled=true; panel.Close(); } };
            // Closing a tool window may leave the owner inactive. Select the
            // invoking control in the owner rather than forcing it into the
            // foreground when the user has switched to another application.
            panel.FormClosed += delegate {
                soundPanel=null;
                if (!closing && !IsDisposed && !Disposing && anchor.CanSelect)
                    ActiveControl=anchor;
            };
            panel.Deactivate += delegate { if (!panel.IsDisposed && panel.Visible) panel.Close(); };
            panel.ResumeLayout(true);
            panel.Shown += delegate {
                Rectangle work = Screen.FromControl(anchor).WorkingArea;
                Point at = anchor.PointToScreen(Point.Empty);
                int y = at.Y - panel.Height - 6;
                if (y<work.Top) y = at.Y + anchor.Height + 6;
                panel.Location = new Point(Math.Max(work.Left, Math.Min(at.X, work.Right-panel.Width)),
                    Math.Max(work.Top,Math.Min(y,work.Bottom-panel.Height)));
                if (outputRail.Enabled) outputRail.Focus(); else outputPermission.Focus();
            };
            RenderOutput();
            RefreshGain();
            panel.Location=FitWindow(new Rectangle(anchor.PointToScreen(Point.Empty),panel.Size),Screen.FromControl(anchor).WorkingArea).Location;
            panel.Show(this);
            QueueOutput(null,false,null);
        }
    }
}
