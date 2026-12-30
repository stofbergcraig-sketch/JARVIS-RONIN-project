using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO.Compression;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed class RecordingPicker : Form
    {
        private readonly IList<ZipArchiveEntry> entries;
        private readonly ListBox clips;
        private readonly Label feedback;

        internal RecordedVoice Clip { get; private set; }

        internal RecordingPicker(IList<ZipArchiveEntry> entries, Action<RecordedVoice> preview)
        {
            this.entries = entries;
            Text = "Choose a startup clip";
            ClientSize = new Size(480, 360);
            MinimumSize = new Size(420, 270);
            StartPosition = FormStartPosition.CenterParent;
            WindowEntrance.Prepare(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10);
            ShowInTaskbar = false;
            bool highContrast = SystemInformation.HighContrast;
            BackColor = highContrast ? SystemColors.Window : Paper.Ground;
            ForeColor = highContrast ? SystemColors.WindowText : Paper.Ink;
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(14) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            Controls.Add(grid);
            feedback = new Label { Dock = DockStyle.Fill, Text = entries.Count == 0 ? "No WAV or MP3 clips up to 4 MB were found." :
                "Preview a clip, then choose Use clip to save it as your greeting." };
            grid.Controls.Add(feedback, 0, 0);
            clips = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Voice recordings",
                BackColor = highContrast ? SystemColors.Window : Paper.Control, ForeColor = ForeColor };
            foreach (var entry in entries)
                clips.Items.Add(entry.Name);
            if (entries.Count != 0)
                clips.SelectedIndex = 0;
            grid.Controls.Add(clips, 0, 1);
            var actions = new TableLayoutPanel { ColumnCount=3, RowCount=1, Dock=DockStyle.Fill, Margin=Padding.Empty };
            for(int i=0;i<3;i++)actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            var listen = new DesktopButton { Text = "Preview", Dock = DockStyle.Fill, Enabled = entries.Count != 0 };
            var choose = new DesktopButton { Text = "Use clip", Dock = DockStyle.Fill, Enabled = entries.Count != 0 };
            var cancel = new DesktopButton { Text = "Cancel", Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel };
            listen.Click += delegate { WithSelection(preview); };
            choose.Click += delegate { WithSelection(clip => { Clip = clip; DialogResult = DialogResult.OK; }); };
            actions.Controls.AddRange(new Control[] { listen, choose, cancel });
            grid.Controls.Add(actions, 0, 2);
            CancelButton = cancel;
        }

        private void WithSelection(Action<RecordedVoice> use)
        {
            if (clips.SelectedIndex < 0)
                return;
            try { use(RecordedVoice.Read(entries[clips.SelectedIndex])); }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                feedback.Text = "This clip couldn't be read. Try another recording.";
            }
        }
    }
}
