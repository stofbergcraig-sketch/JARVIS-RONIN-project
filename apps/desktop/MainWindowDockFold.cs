using System;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private bool dockFolded = true;
        private DockSwitch dockSwitch;


        private string DockCommand(string phrase)
        {
            bool fold;
            phrase = phrase.Replace("p.c. controls","pc controls").Replace("p c controls","pc controls")
                .Replace(" the pc controls"," pc controls").Replace(" my pc controls"," pc controls");
            switch (phrase)
            {
                case "minimize pc controls": case "minimise pc controls":
                case "hide pc controls": case "collapse pc controls": fold = true; break;
                case "show pc controls": case "expand pc controls":
                case "restore pc controls": case "open pc controls": fold = false; break;
                default: return null;
            }
            if (!fold && (compact || orbActive)) SetCompact(false);
            SetDockFold(fold);
            return fold ? "PC controls tucked away." : "PC controls expanded.";
        }

        private void SetDockFold(bool fold)
        {
            if (closing || dockFolded == fold) return;
            dockFolded = fold;
            dockSwitch.AccessibleName = fold ? "Show PC controls" : "Minimise PC controls";
            dockTips.SetToolTip(dockSwitch, dockSwitch.AccessibleName + " · Space or Enter");
            pcCard.SetOpen(!fold, DesktopButton.MotionAllowed &&
                (assistant == null || !assistant.Preferences.ReduceMotion));
        }

        private void FinishDockFold()
        {
            if (pcCard != null && pcCard.Moving) pcCard.Finish();
        }

        private sealed class DockSwitch : SectionButton
        {
            internal DockSwitch()
            {
                Name = "DockToggle";
                Text = "PC controls";
                AccessibleName = "Show PC controls";
            }
        }
    }
}
