using System;
using System.Linq;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private bool TrySettingsNavigation(string text, bool fromComposer)
        {
            string destination = SettingsSpeech.Target(text);
            if (destination == null) return false;
            if (fromComposer) command.Clear();
            // Let audio capture and the submit event unwind before entering a modal
            // dialog. Only navigate. Never click a permission checkbox by voice.
            BeginInvoke(new Action(delegate {
                if (closing || IsDisposed || !Visible || hasTurn || launchRequest != null ||
                    checkpoint.Pending || RoutineActive || InboxActive || !Enabled) return;
                if (orbActive && (destination == "Settings" || destination == "Timer"))
                    minimalBox.Checked = false;
                if (destination == "Settings") { settingsButton.PerformClick(); return; }
                if (destination == "Timer")
                {
                    // The timer is independent of the Quick commands fold in both modes.
                    timerButton.PerformClick();
                    return;
                }
                if (destination == "Find a setting") { FindSetting(); return; }
                if (destination == "Assistant settings") { assistantItem.PerformClick(); return; }
                if (destination == "Voice settings" && voiceItem.Enabled) { voiceItem.PerformClick(); return; }
                var link = SettingsIndex().FirstOrDefault(x => x.Title == destination);
                if (link != null && link.Owner.Enabled) link.Open();
                else ShowState(destination + " is currently unavailable.");
            }));
            return true;
        }
    }
}
