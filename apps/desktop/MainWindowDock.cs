using System;
using System.Drawing;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Button audioButton, watchButton;
        private readonly System.Collections.Generic.List<Button> pins = new System.Collections.Generic.List<Button>();
        private ContextMenuStrip activeMenu;
        private Form soundPanel;
        private static readonly string[] AppNames = { "Brave", "Teams", "Steam", "Great Launcher", "File Explorer", "Calculator", "Prime", "Netflix", "Disney+", "Spotify", "Notepad", "Paint", "Word", "Excel", "PowerPoint" };
        private readonly ToolTip dockTips = new ToolTip();

        private string GreetingForHour(int hour)
        {
            var line = "Good " + (hour < 12 ? "morning" : hour < 18 ? "afternoon" : "evening") + ", sir. How may I be of assistance?";
            return AddressLine(line);
        }

        private static string LaunchQuestion(string name)
        {
            return "Open " + (name == "Brave" ? "Brave browser" : name == "Teams" ? "Microsoft Teams" : name);
        }

        private void PopulateApps(ToolStripItemCollection items)
        {
            foreach (string name in AppNames)
            {
                string question = LaunchQuestion(name);
                items.Add(name, null, delegate { Submit(question); });
            }
        }

        private void BuildDock()
        {
            var heading = Grid(3,1);
            heading.Font = SystemFonts.MessageBoxFont;
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,56));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90));
            dockSwitch = new DockSwitch { ForeColor=ink, BackColor=BackColor, Width=ScalePixels(147),
                Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Bottom };
            dockSwitch.Click += delegate { SetDockFold(!dockFolded); };
            dockTips.SetToolTip(dockSwitch,"Show PC controls · Space or Enter");
            heading.Controls.Add(dockSwitch,0,0);
            var edit = (DesktopButton)BuildDockEditor();
            edit.Quiet = true;
            heading.Controls.Add(edit,1,0);
            var apps = MakeButton("All apps  ›",false);
            ((DesktopButton)apps).Quiet = true;
            apps.Name = "AllApps";
            apps.AccessibleName = "All apps";
            apps.ForeColor = accent;
            var menu = HermesTheme.Menu();
            PopulateApps(menu.Items);
            apps.ContextMenuStrip = menu;
            menu.Items.Add(new ToolStripSeparator());
            var shortcuts = new ToolStripMenuItem("Change shortcut") { DropDown = HermesTheme.Menu() };
            foreach (var name in new[] {"Prime","Netflix","Disney+"})
            {
                string alias = name == "Disney+" ? "disney plus" : name.ToLowerInvariant();
                shortcuts.DropDownItems.Add(name + "…", null, delegate { ChangeAppShortcut(alias); });
            }
            menu.Items.Add(shortcuts);
            apps.Click += delegate { PresentMenu(apps,menu); };
            apps.Disposed += delegate { menu.Dispose(); };
            heading.Controls.Add(apps,2,0);
            console.Controls.Add(heading, 0, 1);
            orbVolume.Adjusted += delegate { RefreshGain(); };
            dockTips.SetToolTip(orbVolume, RoninIdentity.Spoken + " speech only. Open Audio for Windows volume.");
            for (int row=0; row<2; row++)
            {
                var group = dockRows[row] = Grid(3,1);
                group.Font = SystemFonts.MessageBoxFont;
                for (int i=0; i<3; i++) group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f/3));
                console.Controls.Add(group,0,2 + row);
            }
            foreach (string name in AppNames)
            {
                string question = LaunchQuestion(name);
                var pin = MakeButton(name,false);
                pin.AccessibleDescription = question;
                pin.Click += delegate { Submit(question); };
                dockButtons.Add(name, pin);
                pins.Add(pin);
            }
            pins.Add(apps);
            quick = MakeButton("RAM usage", false);
            quick.Click += delegate { Submit("How much RAM am I using?"); };
            watchButton = MakeButton("Monitor RAM", false);
            watchButton.Click += delegate { HandleMemoryCheck(watch.Running ? "cancel ram check" : "monitor ram",false); };
            watch.Progress += RefreshWatch;
            RefreshWatch();
            audioButton = MakeButton("Audio", false);
            audioButton.Click += delegate { ShowAudio(audioButton); };
            dockTips.SetToolTip(watchButton,"Six readings over 15 seconds. Press again to cancel.");
            dockTips.SetToolTip(audioButton,"Windows output and " + RoninIdentity.Spoken + " speech");
            dockButtons.Add("Audio", audioButton);
            dockButtons.Add("RAM usage", quick);
            dockButtons.Add("Monitor RAM", watchButton);
            foreach (DesktopButton pin in dockButtons.Values) pin.GlassIcon = pin.DockShortcut = true;
            InitializeDockSlots(apps, menu);
            Move += delegate { CloseSurface(); };
            Resize += delegate { CloseSurface(); };
        }

        private void RefreshGain()
        {
            if (speechRail != null && !speechRail.IsDisposed && !speechRail.IsDragging)
                speechRail.Level = orbVolume.Level;
            if (speechText != null && !speechText.IsDisposed) speechText.Text = "Voice volume";
        }

        private void RefreshWatch()
        {
            watchButton.Enabled = (allowed || watch.Running) && !watch.Cancelling;
            watchButton.Text = watch.Cancelling ? "Stopping check…" : watch.Running
                ? "Cancel  " + watch.Samples + "/6" : "Monitor RAM";
            watchButton.AccessibleName = watch.Running ? watchButton.Text : "Monitor RAM";
            if (compact && !orbActive && miniStatus != null && !closing) UpdateCoreActivity();
        }

        private void PresentMenu(Button anchor, ContextMenuStrip menu)
        {
            if (menu.Visible) { menu.Close(); return; }
            CloseSurface();
            activeMenu = menu;
            menu.Closed -= MenuDismissed;
            menu.Closed += MenuDismissed;
            menu.Show(anchor, Point.Empty, ToolStripDropDownDirection.AboveRight);
        }

        private void MenuDismissed(object sender, ToolStripDropDownClosedEventArgs args)
        {
            var menu = (ContextMenuStrip)sender;
            menu.Closed -= MenuDismissed;
            if (activeMenu == menu) activeMenu = null;
            if (args.CloseReason == ToolStripDropDownCloseReason.Keyboard && menu.SourceControl != null && !closing)
                menu.SourceControl.Focus();
        }

        private void CloseSurface()
        {
            if (activeMenu != null) activeMenu.Close();
            if (soundPanel != null) soundPanel.Close();
        }

        private void DisposeDock()
        {
            FinishDockFold();
            watch.Progress -= RefreshWatch;
            CloseSurface();
            foreach (var button in dockButtons.Values)
            {
                if (button.ContextMenuStrip != null) button.ContextMenuStrip.Dispose();
                if (button.Parent == null) button.Dispose();
            }
            dockTips.Dispose();
            if (outputWatch != null) { outputWatch.Dispose(); outputWatch = null; }
        }
    }
}
