using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed class VoiceSettingsDialog : Form
    {
        private readonly AssistantRuntime runtime;
        private readonly ComboBox voices;
        private readonly OrbVolumeSlider volume;
        private readonly CheckBox wake, typed, handsFree, shortWake, strictWake, patient, adaptiveSpeech;
        private readonly Label status, startupStatus, lastPlayed;
        private readonly Action<RecordedVoice> previewClip;
        private readonly ComboBox recognition, opening;

        internal static readonly Size LogicalMinimum = new Size(510, 420);

        internal VoiceSettingsDialog(AssistantRuntime runtime, bool wakeEnabled, Action<string, int, int, int> preview, Action<bool> test,
            Action<RecordedVoice, int> previewClip, WindowsVoice controller = null)
        {
            this.runtime = runtime;
            this.previewClip = clip => previewClip(clip, volume.Level);
            SuspendLayout();
            WindowEntrance.Prepare(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Shown += delegate { if (Owner != null) Icon = Owner.Icon; };
            Text = HermesTheme.AssistantName + " · Voice settings";
            ClientSize = new Size(640, 578);
            MinimumSize = LogicalMinimum;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 10);
            ShowInTaskbar = false;
            var highContrast = SystemInformation.HighContrast;
            var surface = highContrast ? SystemColors.Window : Paper.Control;
            var ink = highContrast ? SystemColors.WindowText : Paper.Ink;
            ForeColor = ink;
            BackColor = highContrast ? SystemColors.Window : Paper.Ground;

            var shell = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, Padding = new Padding(14,12,14,0) };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute,highContrast ? 58 : 48));
            Controls.Add(shell);
            TabControl tabs = highContrast ? new TabControl() : new AssistantSettingsDialog.SettingsTabs();
            tabs.Dock = DockStyle.Fill;
            tabs.AccessibleName = "Voice settings categories";
            tabs.Multiline = true;
            shell.Controls.Add(tabs,0,0);
            var grid = AssistantSettingsDialog.Section(tabs,"Speech",BackColor,ink,true);
            var input = AssistantSettingsDialog.Section(tabs,"Listening",BackColor,ink,true);
            var greeting = AssistantSettingsDialog.Section(tabs,"Greeting",BackColor,ink,true);
            voices = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, AccessibleName = "Reply voice",
                BackColor = surface, ForeColor = ink };
            voices.Items.Add("HERMES · Local · 40 kHz · Pitch locked at 0");
            voices.AccessibleDescription = "Locked to your local HERMES voice. No alternative voice is permitted.";
            voices.SelectedIndex = 0;
            voices.Enabled = false;
            volume = new OrbVolumeSlider { Level = runtime.Preferences.VoiceVolume, Dock = DockStyle.Fill,
                AccessibleName = RoninIdentity.Spoken + " speech volume", AccessibleDescription = "Sets " + RoninIdentity.Spoken + " playback only.", BackColor = surface };
            wake = new HermesCheckBox { Text = "Listen for “Hey " + RoninIdentity.Spoken + "” while the app is open", AutoSize = true, Checked = wakeEnabled };
            typed = new HermesCheckBox { Text = "Read typed replies aloud", AutoSize = true, Checked = runtime.Preferences.ReadTypedReplies };
            handsFree = new HermesCheckBox { Text = "Listen for follow-ups after speaking", AutoSize = true,
                Checked = runtime.Preferences.HandsFree };
            recognition = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top,
                AccessibleName = "Recognition mode", BackColor = surface, ForeColor = ink };
            recognition.Items.AddRange(new[] { LocalSpeech.HasDictation ? "Automatic · local Whisper (English)" : "Automatic · Windows dictation", "Local commands only" });
            recognition.SelectedIndex = runtime.Preferences.CommandsOnly ? 1 : 0;

            HermesTheme.StyleChoice(voices);
            HermesTheme.StyleChoice(recognition);
            var active = Label(WindowsVoice.ActiveProfile(runtime.Preferences.Voice));
            active.AccessibleName = "Active voice profile";
            Row(grid, Heading("HERMES · local voice"));
            Row(grid, voices);
            Row(grid, active);
            lastPlayed = Label("");
            lastPlayed.AccessibleName = "Last synthesised voice played";
            UpdatePlaybackLabel();
            Row(grid, lastPlayed);
            if (highContrast) voices.Margin = new Padding(3,5,3,3);
            var trained = Label("Speech stays on this PC. Only the verified HERMES voice can play. If the model or index fails validation, replies stay on screen.");
            Row(grid,trained);
            adaptiveSpeech = new HermesCheckBox { Text = "Slow down for dates, times and technical details",
                AutoSize = true, Checked = runtime.Preferences.AdaptiveSpeech };
            Row(grid, adaptiveSpeech);
            Row(grid, Heading(RoninIdentity.Spoken + " volume"));
            var output = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, RowCount = 1, Height = 35 };
            output.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            output.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
            var percent = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            Action refreshVolume = () => { percent.Text = volume.Level + "%"; };
            volume.Adjusted += level => refreshVolume();
            refreshVolume();
            output.Controls.Add(volume, 0, 0);
            output.Controls.Add(percent, 1, 0);
            Row(grid, output);
            Row(grid, Label("Applies to " + RoninIdentity.Spoken + " replies and clips. Windows volume stays the same."));
            Row(grid, typed);
            Row(input, Heading("Recognition mode"));
            Row(input, recognition);
            Row(input, Label("Local commands only limits voice recognition and pauses model chat for speech and typing. Local answers, tools and file questions still work."));
            Row(input, Heading("Hands-free"));
            Row(input, wake);
            shortWake = new HermesCheckBox { Text = "Also respond to “" + RoninIdentity.Spoken + "” on its own", AutoSize = true, Checked = runtime.Preferences.ShortWake };
            strictWake = new HermesCheckBox { Text = "Require higher wake confidence in noisy rooms", AutoSize = true, Checked = runtime.Preferences.StrictWake };
            patient = new HermesCheckBox { Text = "Allow two seconds for pauses while I speak", AutoSize = true, Checked = runtime.Preferences.Patient };
            shortWake.Enabled = strictWake.Enabled = wake.Checked;
            wake.CheckedChanged += delegate { shortWake.Enabled = strictWake.Enabled = wake.Checked; };
            Row(input, shortWake);
            Row(input, strictWake);
            Row(input, patient);
            Row(input, handsFree);
            Row(input, Heading("Interrupt a reply"));
            Row(input, Label(ReplyInterruption.HasEchoCancellation ?
                "With the mic on, say “Stop” to silence speech. To speak next, say “Oi”, “Hang on”, “Hold on” or “Wait”. “Cancel that” targets pending work. F8 also interrupts." :
                "Talk or F8 interrupts speech. Say “that’s all” to end a hands-free conversation."));
            if (controller != null && controller.Speaker != null)
                AddBusyRoom(input, controller, surface, ink);
            Row(greeting, Heading("Opening voice"));
            opening = new SettingsChoice { DropDownStyle=ComboBoxStyle.DropDownList, AccessibleName="Opening after first unmute", Dock=DockStyle.Top };
            opening.Items.AddRange(new object[] { RoninIdentity.Spoken + " online · use my form of address", "Concise · no title", "No opening" });
            opening.SelectedIndex=runtime.Preferences.StartupMode;
            HermesTheme.StyleChoice(opening);
            Row(greeting, opening);
            startupStatus = Label("Sound starts muted at 25%. Your opening plays once, the first time you unmute. Save to change the selection.");
            Row(greeting, startupStatus);
            var recordings = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
            var audition = new DesktopButton(surface,Paper.Note,Paper.Edge) { Text = "Preview greeting", AutoSize = true };
            audition.Click += delegate
            {
                try
                {
                    var clip = runtime.OpeningVoice(opening.SelectedIndex);
                    if (clip == null) startupStatus.Text = "The verified greeting is unavailable.";
                    else this.previewClip(clip);
                }
                catch (Exception error) { ShowRecordingError(error); }
            };
            Action syncClip = () => {
                try
                {
                    audition.Enabled = opening.SelectedIndex != 2 && runtime.OpeningVoice(opening.SelectedIndex) != null;
                    startupStatus.Text = opening.SelectedIndex == 2 ? "No greeting will play after unmuting." :
                        !audition.Enabled ? "This build has no verified greeting." :
                        "Sound starts muted at 25%. The verified greeting plays once, on first unmute.";
                }
                catch (Exception error) { audition.Enabled = false; ShowRecordingError(error); }
            };
            opening.SelectedIndexChanged += delegate { syncClip(); };
            syncClip();
            recordings.Controls.Add(audition);
            Row(greeting, recordings);
            Row(greeting, Heading("Wake reply"));
            Row(greeting, Label("Your startup greeting and the short reply to “Hey " + RoninIdentity.Spoken + "” are separate. Only verified local recordings can play. Saved personal clips are kept on disk."));
            if (!WindowsVoice.HasOfflineDictation)
                Row(input, Label("Full dictation is unavailable. Try a local command such as “What time is it?”"));
            status = new Label { Text = "Preview HERMES before saving.",
                Dock = DockStyle.Fill, TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true,
                Padding = new Padding(9,0,9,0), BackColor=surface, AccessibleName = "Voice settings status" };
            shell.Controls.Add(status,0,1);
            tabs.SelectedIndexChanged += delegate {
                status.Text = tabs.SelectedTab == greeting.Parent.Parent ? "Clip files change immediately. Save your choice of opening." :
                    tabs.SelectedTab == input.Parent.Parent ? "Test your microphone locally to see what " + RoninIdentity.Spoken + " hears." :
                    "Preview HERMES before saving.";
            };
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
            var listen = new DesktopButton(surface,Paper.Note,Paper.Edge) { Text = "Preview voice", AutoSize = true, Enabled = true };
            listen.Click += delegate { preview(VoiceName(), 0, 0, volume.Level); };
            var microphone = new DesktopButton(surface,Paper.Note,Paper.Edge) { Text = "Test microphone", AutoSize = true };
            microphone.Click += delegate { test(recognition.SelectedIndex == 1); };
            var save = new DesktopButton(surface,Paper.Note,Paper.Edge) { Text = "Save voice settings", AutoSize = true };
            save.Click += delegate { Save(); };
            var cancel = new DesktopButton(surface,Paper.Note,Paper.Edge) { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            actions.Controls.AddRange(new Control[] { microphone, listen, save, cancel });
            microphone.AccessibleName = microphone.Text;
            listen.AccessibleName = listen.Text;
            save.AccessibleName = save.Text;
            microphone.Text = "Test mic";
            listen.Text = "Preview";
            save.Text = "Save";
            if (!highContrast)
            {
                foreach (var button in new[] { audition, listen, microphone, save, cancel })
                {
                    button.GradientFill = button == save;
                    button.FlatStyle = FlatStyle.Flat;
                    button.UseVisualStyleBackColor = false;
                    button.BackColor = button == save ? Paper.Ink : surface;
                    button.ForeColor = button == save ? Paper.Ground : ink;
                    button.Padding = new Padding(5, 2, 5, 2);
                    button.FlatAppearance.BorderColor = button == save ? Paper.Ink : Paper.Edge;
                    button.FlatAppearance.MouseOverBackColor = button == save ? Color.White : Paper.Edge;
                    AssistantSettingsDialog.FitAction(button);
                }
                lastPlayed.ForeColor = trained.ForeColor = startupStatus.ForeColor = Paper.Note;
                SettingsSheet.FitStatus(status);
                percent.ForeColor = Paper.Ink;
                volume.BackColor = Paper.Card;
                // Keep Preview and Test together. Separate Save and Cancel
                // visually on wide layouts without changing their tab order.
                int initial = save.Margin.Left;
                actions.Layout += delegate {
                    int free = actions.ClientSize.Width - actions.Padding.Horizontal;
                    foreach (Control control in actions.Controls)
                        free -= control.Width + control.Margin.Horizontal;
                    var margin = save.Margin;
                    int gap = Math.Max(initial,3*save.DeviceDpi/96);
                    int available = margin.Left + free;
                    // Do not reserve a phantom second row after a wide-to-narrow resize.
                    // Retain wrapping when the real text needs more than one row.
                    actions.WrapContents = available < gap;
                    int left = Math.Max(gap, available - 1);
                    if (left != margin.Left) save.Margin = new Padding(left,margin.Top,margin.Right,margin.Bottom);
                };
            }
            // Keep Save and Cancel within reach on shorter screens.
            actions.Dock = DockStyle.Bottom;
            actions.Padding = new Padding(14, 5, 8, 8);
            actions.TabIndex = 1;
            Controls.Add(actions);
            shell.BringToFront();
            CancelButton = cancel;
            cancel.Click+=delegate {if(!TopLevel)Close();};
            ResumeLayout(true);
        }

        internal bool WakeEnabled { get { return wake.Checked; } }

        private void AddBusyRoom(TableLayoutPanel input, WindowsVoice voice, Color surface, Color ink)
        {
            var profile = voice.Speaker;
            Row(input, Heading("Busy Room"));
            Row(input, Label("Optional voice filter for wake and commands. Short phrases may be missed. " +
                "Anyone can still stop speech. This is not a security lock."));
            var state = Label("");
            state.AccessibleName = "Busy Room status";
            Row(input, state);
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
            var toggle = new DesktopButton(surface, ink, Paper.Edge) { AutoSize = true };
            var enrol = new DesktopButton(surface, ink, Paper.Edge) { AutoSize = true };
            var remove = new DesktopButton(surface, ink, Paper.Edge) { Text = "Delete profile", AutoSize = true };
            actions.Controls.AddRange(new Control[] { toggle, enrol, remove });
            Row(input, actions);
            var lines = BusyRoom.EnrolmentLines;
            float[][] samples = null;
            int step = 0;
            bool recording = false;
            Action reset = () => {
                BusyRoom.Clear(samples);
                samples = null;
                step = 0;
            };
            Action refresh = () => {
                state.Text = profile.Invalid ? "Profile unreadable. Voice requests blocked until deletion." :
                    !profile.Installed ? "Local filter files unavailable." :
                    profile.Enabled ? "On · speak in full phrases." :
                    profile.Enrolled ? "Off · shared listening. Your profile is saved." :
                    "Off · shared listening. Unmute the mic, then record three lines in a quiet room.";
                if (samples != null) state.Text = step == 3 ? "Three samples ready. Save to enable the filter." :
                    (recording ? "Recording requested · read when listening starts" : "Line " + (step+1) + " of 3") +
                    Environment.NewLine + "“" + lines[step] + "”";
                toggle.Text = profile.Enabled ? "Turn off" : "Turn on";
                toggle.Enabled = samples == null && profile.Enrolled && (profile.Enabled || profile.Installed);
                enrol.Text = samples == null ? "Set up…" : recording ? "Stop recording" :
                    step == 3 ? "Save and enable" : "Record line " + (step + 1);
                enrol.Enabled = profile.Installed && !profile.Invalid;
                remove.Text = samples != null ? "Discard samples" : "Delete profile";
                remove.Enabled = !recording && (samples != null || profile.Enrolled || profile.Invalid);
            };
            Action<Action> change = update => {
                try { update(); refresh(); }
                catch (Exception error)
                {
                    if (!BusyRoom.Recoverable(error)) throw;
                    state.Text = "Could not save the change. Check local files and try again.";
                }
            };
            toggle.Click += delegate { change(() => profile.SetEnabled(!profile.Enabled)); };
            remove.Click += delegate {
                if (samples != null) { reset(); refresh(); return; }
                if (SanityCheck.Confirm(this,"Delete profile","Deleting this voice profile returns " + RoninIdentity.Display + " to shared listening. You will need to enrol again to restore it.",
                    "Cancel and switch off Busy Room temporarily to keep the profile."))
                    change(profile.Delete);
            };
            enrol.Click += delegate {
                if (samples == null) { samples = new float[3][]; refresh(); return; }
                if (recording) { voice.Stop(); return; }
                if (step == 3) { change(() => { profile.Save(samples, true); reset(); }); return; }
                recording = voice.EnrolSpeaker((vector, result) => {
                    recording = false;
                    if (IsDisposed || Disposing || samples == null)
                    {
                        if (vector != null) Array.Clear(vector, 0, vector.Length);
                        return;
                    }
                    if (BusyRoom.AcceptSample(samples, step, vector)) samples[step++] = vector;
                    else if (vector != null)
                    {
                        Array.Clear(vector, 0, vector.Length);
                        result = "Inconsistent voice. Read this line again in a quiet room.";
                    }
                    refresh();
                    ShowVoiceResult(result);
                });
                refresh();
                if (!recording) ShowVoiceResult("Unmute the microphone and finish any audio test first.");
            };
            Row(input, Label("No recordings saved. Save and enable stores an encrypted voice signature on this PC. " +
                "Changes here apply immediately, even if you cancel other voice settings."));
            FormClosed += delegate {
                if (recording) voice.Stop();
                reset();
                if (!profile.Enabled && !recording) profile.Unload();
            };
            refresh();
        }

        internal void ShowVoiceResult(string value)
        {
            UpdatePlaybackLabel();
            status.Text = value;
        }

        private void UpdatePlaybackLabel()
        {
            var voice = WindowsSpeech.LastPlayedVoice;
            lastPlayed.Text = voice == null ? "No speech played this session." :
                voice == RvcSpeech.Name || voice == "Recorded wake" ? "Last reply · HERMES · local" : "No HERMES reply yet.";
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MainWindow.ApplyDarkFrame(Handle);
        }

        private void ShowRecordingError(Exception error)
        {
            if (!Program.IsStorageError(error))
                throw error;
            startupStatus.Text = "Couldn't verify the local greeting. Check the voice pack.";
        }

        private void Save()
        {
            try
            {
                var next = runtime.Store.GetAssistantPreferences();
                next.Voice = VoiceName();
                next.StartupMode = opening.SelectedIndex;
                next.AdaptiveSpeech = adaptiveSpeech.Checked;
                next.VoiceVolume = volume.Level;
                next.ReadTypedReplies = typed.Checked;
                next.CommandsOnly = recognition.SelectedIndex == 1;
                next.HandsFree = handsFree.Checked;
                next.ShortWake = shortWake.Checked;
                next.StrictWake = strictWake.Checked;
                next.Patient = patient.Checked;
                runtime.Apply(next);
                DialogResult = DialogResult.OK;
                if(!TopLevel)Close();
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error))
                    throw;
                status.Text = "Voice settings could not be saved.";
            }
        }

        private string VoiceName()
        {
            return RvcSpeech.Name;
        }

        private Label Heading(string text)
        {
            var label = Label(text);
            label.Margin = new Padding(3, 12, 3, 2);
            Paper.SettingsHeading(this,label);
            if (!SystemInformation.HighContrast) label.ForeColor = Paper.Ink;
            return label;
        }

        private static Label Label(string text)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(3, 6, 3, 3) };
        }

        private static void Row(TableLayoutPanel grid, Control control)
        {
            var sheet = grid as SettingsSheet;
            if (sheet != null) sheet.PrepareRow(control);
            int row = grid.RowCount++;
            control.TabIndex = row;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(control, 0, row);
        }
    }
}
