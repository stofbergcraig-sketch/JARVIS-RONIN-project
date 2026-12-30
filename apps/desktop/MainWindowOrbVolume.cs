using System;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private OrbVolumeSlider orbVolume;
        private TableLayoutPanel orbStack;

        private void InitializeOrbVolume()
        {
            orbStack = Grid(1, 2);
            orbStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            orbStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            orbStack.Controls.Add(core, 0, 0);
            orbVolume = new OrbVolumeSlider { Enabled = assistant != null, BackColor = BackColor };
            orbVolume.Level = assistant == null ? 100 : assistant.Preferences.VoiceVolume;
            orbVolume.Adjusted += level => { if (voice != null) voice.SetVolume(level); };
            orbVolume.Committed += SaveOrbVolume;
            PlaceOrbVolume(orbStack);
            orbStack.SizeChanged += (_, __) => LayoutVolumeRail();
        }

        private void PlaceOrbVolume(Control parent)
        {
            if (parent == orbStack)
            {
                orbVolume.Anchor = AnchorStyles.None;
                orbStack.Controls.Add(orbVolume, 0, 1);
                LayoutVolumeRail();
            }
            else
            {
                orbVolume.Anchor = AnchorStyles.None;
                parent.Controls.Add(orbVolume);
                orbVolume.BringToFront();
            }
        }

        private void LayoutVolumeRail()
        {
            if (orbVolume == null || orbVolume.Parent != orbStack) return;
            orbStack.RowStyles[1].Height = ScalePixels(22);
            orbVolume.Size = new System.Drawing.Size(Math.Min(ScalePixels(160), orbStack.Width), ScalePixels(20));
        }

        private void SaveOrbVolume()
        {
            if (assistant == null || orbVolume.Level == assistant.Preferences.VoiceVolume) return;
            try
            {
                var preferences = assistant.Store.GetAssistantPreferences();
                preferences.VoiceVolume = orbVolume.Level;
                assistant.Apply(preferences);
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                orbVolume.Level = assistant.Preferences.VoiceVolume;
                if (voice != null) voice.SetVolume(orbVolume.Level);
                ShowState("Volume setting could not be saved");
            }
        }
    }
}
