using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private ControlOptions controlOptions = new ControlOptions();
        private Form functionControls;
        private const int GuideShortcut = 911, OpenShortcut = 912, MuteShortcut = 913, ResumeShortcut = 914;
        private readonly Keys[] activeKeys = new Keys[4];
        private string shortcutError;

        private static Keys DesiredKey(ControlOptions opts, int index)
        {
            if (index == 0) return opts.GuideEnabled ? (Keys)Enum.Parse(typeof(Keys),opts.GuideKey) : Keys.None;
            if (!opts.ShortcutsEnabled) return Keys.None;
            return index == 1 ? Keys.H : index == 2 ? Keys.M : Keys.R;
        }

        private void RegisterControlShortcuts()
        {
            shortcutError = null;
            if (workHotkeyWindow == IntPtr.Zero || closing) return;
            for (int i = 0; i < activeKeys.Length; i++)
            {
                Keys key = DesiredKey(controlOptions,i);
                if (key == activeKeys[i]) continue;
                if (activeKeys[i] != Keys.None) UnregisterHotKey(workHotkeyWindow,GuideShortcut+i);
                activeKeys[i] = Keys.None;
                if (key == Keys.None) continue;
                uint modifiers = i == 0 ? AltControlNoRepeat : AltControlNoRepeat | 0x0004;
                if (RegisterHotKey(workHotkeyWindow,GuideShortcut+i,modifiers,(uint)key))
                    activeKeys[i] = key;
                else shortcutError += (i == 0 ? "Ctrl+Alt+" : "Ctrl+Alt+Shift+") + key + " is unavailable. ";
            }
        }

        private void ReleaseControlShortcuts()
        {
            for (int i=0;i<activeKeys.Length;i++)
            {
                if (activeKeys[i] != Keys.None && workHotkeyWindow != IntPtr.Zero)
                    UnregisterHotKey(workHotkeyWindow,GuideShortcut+i);
                activeKeys[i] = Keys.None;
            }
        }

        private bool DispatchControlShortcut(long id, IntPtr data)
        {
            if (id < GuideShortcut || id > ResumeShortcut) return false;
            int i = (int)id - GuideShortcut;
            // Ignore queued messages from a prior binding.
            if (activeKeys[i] == Keys.None || activeKeys[i] != DesiredKey(controlOptions,i) ||
                ((data.ToInt64() >> 16) & 65535) != (int)activeKeys[i]) return true;
            if (id == GuideShortcut) StartScreenGuide();
            else if (id == OpenShortcut) RestoreWindow();
            else if (id == MuteShortcut) microphoneMute.Checked = true;
            else ResumeLastTask();
            return true;
        }

        private string SaveControlChanges(ControlOptions next)
        {
            var previous = controlOptions;
            controlOptions = next;
            RegisterControlShortcuts();
            string problem = shortcutError;
            if ((activeKeys[0] == Keys.None && next.GuideEnabled &&
                (!previous.GuideEnabled || previous.GuideKey != next.GuideKey)) ||
                (!previous.ShortcutsEnabled && next.ShortcutsEnabled && Array.IndexOf(activeKeys,Keys.None,1) >= 0))
            {
                controlOptions = previous;
                RegisterControlShortcuts();
                return problem + "Previous settings kept.";
            }
            try { settings.SaveControlOptions(next); }
            catch (Exception ex)
            {
                controlOptions = previous;
                RegisterControlShortcuts();
                if (!Program.IsStorageError(ex)) throw;
                return "Could not save. Previous settings kept.";
            }
            if (!next.GuideEnabled || next.GuideKey != previous.GuideKey) EndScreenGuide();
            if (next.AllowInterruption != previous.AllowInterruption) ApplyInterruptPreferences();
            ApplyVoiceHud();
            return problem;
        }

        private void ShowFunctionControls()
        {
            if (closing || settings == null) return;
            if (functionControls != null && !functionControls.IsDisposed) { functionControls.Activate(); return; }
            CloseSurface();
            var dialog = UtilityWindow("Controls / Functions",new Size(556,554));
            functionControls = dialog;
            dialog.FormBorderStyle = FormBorderStyle.Sizable;
            if(!SystemInformation.HighContrast) dialog.BackColor=PanelStyle.Canvas;
            dialog.StartPosition = FormStartPosition.CenterScreen;
            var layout = new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=3 };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
            TabControl tabs = SystemInformation.HighContrast ? new TabControl() : new AssistantSettingsDialog.SettingsTabs();
            tabs.Dock = DockStyle.Fill;
            tabs.AccessibleName="Controls categories";
            var feedback = new Label { Dock=DockStyle.Fill,ForeColor=subdued,TextAlign=ContentAlignment.MiddleLeft,AccessibleName="Controls status" };
            SettingsSheet.FitStatus(feedback);
            var footerRow = new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty };
            footerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));
            footerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,22));
            footerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
            var reset = MakeButton("Reset controls",false);
            var done = MakeButton("Done",false);
            footerRow.Controls.Add(reset,0,0);
            footerRow.Controls.Add(done,2,0);
            layout.Controls.Add(tabs,0,0);
            layout.Controls.Add(feedback,0,1);
            layout.Controls.Add(footerRow,0,2);
            dialog.Controls.Add(layout);
            done.Click += delegate { dialog.Close(); };
            dialog.CancelButton = done;
            bool binding = true;
            Func<string,TableLayoutPanel> page = title => {
                var tab = new TabPage(title){ BackColor=dialog.BackColor,ForeColor=ink,AutoScroll=true,Padding=new Padding(12) };
                Paper.NativeDetail(tab);
                var table = new TableLayoutPanel { Dock=DockStyle.Top, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, ColumnCount=1 };
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                tab.Controls.Add(table);
                tabs.TabPages.Add(tab);
                return table;
            };
            Action<TableLayoutPanel,Control,int> row = (table,item,height) => {
                item.Dock=DockStyle.Fill;
                item.TabIndex=table.RowCount;
                table.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
                table.Controls.Add(item,0,table.RowCount++);
            };
            Func<string,Label> note = text => new Label {Text=text,ForeColor=subdued,TextAlign=ContentAlignment.MiddleLeft};
            Func<string,CheckBox> toggle = text => new HermesCheckBox { SwitchFace=true,Text=text,AccessibleName=text,ForeColor=ink,BackColor=dialog.BackColor };
            Func<string,string[],ComboBox> choice = (name,values) => {
                var combo=new SettingsChoice { AccessibleName=name, DropDownStyle=ComboBoxStyle.DropDownList, FlatStyle=FlatStyle.Flat,BackColor=surface,ForeColor=ink };
                HermesTheme.StyleChoice(combo);
                combo.Items.AddRange(values);
                return combo;
            };
            var display = page("Voice HUD");
            var hud = toggle("Show Voice HUD");
            var motion = toggle("Reduce HUD motion");
            var placement = choice("HUD placement",new[]{"Top of display","Bottom of display","Follow " + RoninIdentity.Display + " window"});
            var preview = MakeButton("Preview HUD",false);
            row(display,hud,38);
            row(display,note("Placement on the " + RoninIdentity.Display + " display"),30);
            row(display,placement,40);
            row(display,motion,38);
            row(display,note("Preview the seven states without opening the microphone. Global reduced motion also applies."),65);
            row(display,preview,44);

            var speech = page("Speech");
            var mic = toggle("Mute microphone");
            var outputMute = toggle("Mute " + RoninIdentity.Display + " sound");
            var level = new NumericUpDown {AccessibleName=RoninIdentity.Display + " volume",Minimum=0,Maximum=100,BackColor=surface,ForeColor=ink,BorderStyle=BorderStyle.FixedSingle};
            SettingsSheet.Detail(level);
            var interrupt = toggle("Allow spoken interruptions");
            var stopButton = MakeButton("Stop speaking",false);
            var resume = MakeButton("Resume last task",false);
            var cancel = MakeButton("Cancel task",false);
            var devices = MakeButton("Choose devices in Windows",false);
            var checkVoice = MakeButton("Voice check",false);
            checkVoice.AccessibleDescription="Try dictation and spoken interruptions without running a command.";
            var audioState=note("");
            row(speech,mic,34);
            row(speech,outputMute,34);
            row(speech,note(RoninIdentity.Display + " playback volume   ·   0–100%"),27);
            row(speech,level,35);
            row(speech,interrupt,34);
            row(speech,note("Resume continues paused speech. Cancel requests an end to pending work. Completed actions are kept."),54);
            var actions = new TableLayoutPanel {ColumnCount=3,RowCount=1,Margin=Padding.Empty};
            for(int i=0;i<3;i++) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,33.333f));
            actions.Controls.Add(stopButton,0,0);
            actions.Controls.Add(resume,1,0);
            actions.Controls.Add(cancel,2,0);
            row(speech,actions,46);
            row(speech,audioState,60);
            var audioTools = new TableLayoutPanel {ColumnCount=2,RowCount=1,Margin=Padding.Empty};
            audioTools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,38));
            audioTools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,62));
            audioTools.Controls.Add(checkVoice,0,0);
            audioTools.Controls.Add(devices,1,0);
            row(speech,audioTools,46);
            var guide = page("Screen Guide");
            var enable = toggle("Enable Screen Guide");
            var key = choice("Screen Guide shortcut",Array.ConvertAll(ControlOptions.GuideKeys,k=>"Ctrl+Alt+"+k));
            var seconds=choice("Highlight duration",Array.ConvertAll(ControlOptions.Durations,n=>n+" seconds"));
            var test = MakeButton("Test highlight",false);
            row(guide,enable,38);
            row(guide,note("Point or drag once. Try “Guide me” or “Read this error”. Local only. Nothing is clicked. Esc clears the outline."),60);
            row(guide,note("Shortcut"),26);
            row(guide,key,36);
            row(guide,note("Highlight duration"),26);
            row(guide,seconds,36);
            row(guide,test,44);
            var keys = page("Shortcuts");
            var windows = toggle("Enable Windows shortcuts while " + RoninIdentity.Display + " is open");
            row(keys,windows,42);
            row(keys,note("Ctrl+Alt+Shift+H     Open " + RoninIdentity.Display + "\r\nCtrl+Alt+Shift+M    Mute mic only\r\nCtrl+Alt+Shift+R     Resume last task"),98);
            row(keys,note("Existing controls stay available in " + RoninIdentity.Display + ".\r\nF8   Talk     ·     Ctrl+M   Mute both     ·     Ctrl+,   Settings"),76);
            row(keys,note("Reset controls restores the HUD, Guide, interruption and shortcut defaults. Your audio choices stay as they are."),76);
            foreach(var b in new[]{preview,reset,test,stopButton,resume,cancel,devices,checkVoice,done}) PanelStyle.Action(b,b==done);
            Action bind = () => {
                binding=true;
                hud.Checked=controlOptions.HudEnabled;
                motion.Checked=controlOptions.ReducedMotion;
                placement.SelectedIndex=Array.IndexOf(ControlOptions.Positions,controlOptions.HudPlacement);
                enable.Checked=controlOptions.GuideEnabled;
                key.SelectedIndex=Array.IndexOf(ControlOptions.GuideKeys,controlOptions.GuideKey);
                seconds.SelectedIndex=Array.IndexOf(ControlOptions.Durations,controlOptions.GuideSeconds);
                windows.Checked=controlOptions.ShortcutsEnabled;
                interrupt.Checked=controlOptions.AllowInterruption;
                mic.Checked=microphoneMute.Checked;
                outputMute.Checked=mute.Checked;
                level.Value=orbVolume.Level;
                binding=false;
            };
            Action<ControlOptions> save = next => {
                string error=SaveControlChanges(next);
                bind();
                feedback.Text=error ?? "Saved on this PC.";
            };
            EventHandler changed = delegate {
                if (binding) return;
                var next=controlOptions.Copy();
                next.HudEnabled=hud.Checked;
                next.ReducedMotion=motion.Checked;
                next.HudPlacement=ControlOptions.Positions[placement.SelectedIndex];
                next.GuideEnabled=enable.Checked;
                next.GuideKey=ControlOptions.GuideKeys[key.SelectedIndex];
                next.GuideSeconds=ControlOptions.Durations[seconds.SelectedIndex];
                next.ShortcutsEnabled=windows.Checked;
                next.AllowInterruption=interrupt.Checked;
                save(next);
            };
            foreach (var item in new[]{hud,motion,enable,windows,interrupt}) item.CheckedChanged+=changed;
            foreach (var item in new[]{placement,key,seconds}) item.SelectedIndexChanged+=changed;
            reset.Click+=delegate { save(new ControlOptions()); };
            preview.Click+=delegate { PreviewVoiceHud(); feedback.Text="Preview only. No recording."; };
            test.Click+=delegate {
                TestScreenGuide(test);
                feedback.Text=guideHighlight==null ? "Escape is already in use. Try again after releasing it." : "Press Escape to clear the outline.";
            };
            mic.CheckedChanged+=delegate {if(!binding) microphoneMute.Checked=mic.Checked;};
            outputMute.CheckedChanged+=delegate {if(!binding) mute.Checked=outputMute.Checked;};
            level.ValueChanged+=delegate {
                if(binding) return;
                orbVolume.Level=(int)level.Value;
                if(voice!=null) voice.SetVolume(orbVolume.Level);
                SaveOrbVolume();
                RefreshGain();
                feedback.Text=level.Value==orbVolume.Level ? RoninIdentity.Display + " volume updated." : "Volume could not be saved.";
                bind();
            };
            stopButton.Click+=delegate { StopSpeakingOnly(); feedback.Text=voiceStatus.Text; };
            resume.Click+=delegate { ResumeLastTask(); feedback.Text=voiceStatus.Text; };
            cancel.Click+=delegate { CancelPendingTask(); feedback.Text=voiceStatus.Text; };
            checkVoice.Click+=delegate {
                if (MicrophoneBlocked) { feedback.Text="Unmute the microphone to run a voice check."; return; }
                if (!Hermes.Platform.LocalSpeech.HasDictation) { feedback.Text="Install the local Whisper speech pack first."; return; }
                if (hasTurn || voice == null || voice.IsTurnActive) { feedback.Text="Finish the current voice turn first."; return; }
                OpenHearingTest(false);
                if (!dialog.IsDisposed) dialog.Activate();
            };
            devices.Click+=delegate {
                try { using(var launched=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:sound"){UseShellExecute=true})) {} }
                catch(System.ComponentModel.Win32Exception) {feedback.Text="Open Windows Settings → System → Sound to change devices.";}
                catch(InvalidOperationException) {feedback.Text="Windows Sound settings unavailable.";}
            };
            Action refreshDevices=delegate {
                audioState.Text="Windows default devices   ·   "+AudioDeviceLabel(true)+"  /  "+AudioDeviceLabel(false);
            };
            mic.Enabled=outputMute.Enabled=level.Enabled=interrupt.Enabled=stopButton.Enabled=resume.Enabled=checkVoice.Enabled=voice!=null;
            dialog.Activated+=delegate { bind(); if(tabs.SelectedTab==speech.Parent) refreshDevices(); };
            tabs.SelectedIndexChanged+=delegate { if(tabs.SelectedTab==speech.Parent) refreshDevices(); };
            EventHandler sync=delegate {bind();};
            microphoneMute.CheckedChanged+=sync;
            mute.CheckedChanged+=sync;
            dialog.FormClosed+=delegate {
                microphoneMute.CheckedChanged-=sync;
                mute.CheckedChanged-=sync;
                functionControls=null;
                if(!closing && Visible && Enabled && !IsDisposed) command.Focus();
            };
            feedback.Text=shortcutError ?? "Changes apply immediately. Esc closes this window.";
            bind();
            dialog.ResumeLayout(true);
            dialog.Shown+=delegate {
                var bounds=Screen.FromControl(this).WorkingArea;
                dialog.Size=new Size(Math.Min(dialog.Width,bounds.Width),Math.Min(dialog.Height,bounds.Height));
                dialog.MinimumSize=new Size(Math.Min(dialog.Width,ScalePixels(450)),Math.Min(dialog.Height,ScalePixels(340)));
                dialog.Location=new Point(bounds.Left+(bounds.Width-dialog.Width)/2,bounds.Top+(bounds.Height-dialog.Height)/2);
                tabs.Focus();
            };
            dialog.Show(this);
        }

        private static string AudioDeviceLabel(bool input)
        {
            if (Hermes.Platform.VoicePolicy.PrivateReview) return "Disabled in silent review";
            try
            {
                using(var all=new NAudio.CoreAudioApi.MMDeviceEnumerator())
                using(var current=all.GetDefaultAudioEndpoint(input ? NAudio.CoreAudioApi.DataFlow.Capture : NAudio.CoreAudioApi.DataFlow.Render,
                    NAudio.CoreAudioApi.Role.Multimedia))
                    return current.FriendlyName;
            }
            catch(System.Runtime.InteropServices.COMException){return input?"No input device":"No output device";}
            catch(InvalidOperationException){return "Unavailable";}
        }
    }
}
