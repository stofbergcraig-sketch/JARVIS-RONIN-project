using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private static readonly string[] DefaultSlots = { "Brave", "Teams", "Steam", "Audio", "RAM usage", "Monitor RAM" };
        private const int MaximumPins = 15;
        private readonly TableLayoutPanel[] dockRows = new TableLayoutPanel[MaximumPins/3];
        private readonly Dictionary<string, Button> dockButtons = new Dictionary<string, Button>();
        private string[] dockSlots;

        private void InitializeDockSlots(Button apps, ContextMenuStrip menu)
        {
            for (int row=2; row<dockRows.Length; row++)
            {
                var group=dockRows[row]=Grid(3,1);
                for(int i=0;i<3;i++)group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            }
            // Keep tools reachable even if their buttons are replaced.
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Audio", null, delegate { ShowAudio(apps); });
            menu.Items.Add("RAM usage", null, delegate { Submit("How much RAM am I using?"); });
            var monitor = menu.Items.Add("Monitor RAM", null, delegate {
                if (watchButton.Enabled) HandleMemoryCheck(watch.Running ? "cancel ram check" : "monitor ram", false);
            });
            menu.Opening += delegate {
                monitor.Enabled = watchButton.Enabled;
                monitor.Text = watch.Running ? "Cancel RAM check" : "Monitor RAM";
            };

            foreach (var entry in dockButtons)
            {
                string name = entry.Key;
                var choices = HermesTheme.Menu();
                choices.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                    int slot = Array.IndexOf(dockSlots, name);
                    e.Cancel = slot < 0 || hasTurn || launchRequest != null;
                    if (!e.Cancel) PopulateSlotChoices(choices.Items, slot);
                };
                entry.Value.ContextMenuStrip = choices;
                if (entry.Value != audioButton && entry.Value != watchButton)
                    dockTips.SetToolTip(entry.Value, name + " · Right-click to replace");
            }

            string[] saved = null;
            try
            {
                string value = settings == null ? null : settings.DockLayout;
                if (value != null) saved = value.Split('|');
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
            }
            // Never use text from storage to construct an action. Only move
            // buttons already wired to a known handler and permission flow.
            bool valid = saved != null && saved.Length > 0 && saved.Length <= MaximumPins &&
                saved.Distinct().Count() == saved.Length && saved.All(dockButtons.ContainsKey);
            ArrangeSlots(valid ? saved : DefaultSlots);
        }

        private Button BuildDockEditor()
        {
            var edit = MakeButton("Edit", false);
            edit.Name = "EditPcControls";
            edit.AccessibleName = "Edit PC controls";
            dockTips.SetToolTip(edit, "Replace or swap a button. You can also right-click it.");
            var menu = HermesTheme.Menu();
            edit.ContextMenuStrip = menu;
            for (int i = 0; i < MaximumPins; i++)
            {
                int slot = i;
                var row = new ToolStripMenuItem { DropDown = HermesTheme.Menu() };
                row.DropDownOpening += delegate { PopulateSlotChoices(row.DropDownItems, slot); };
                // WinForms only opens a submenu via pointer or arrow if it has children.
                row.DropDownItems.Add(new ToolStripSeparator());
                menu.Items.Add(row);
            }
            menu.Items.Add(new ToolStripSeparator());
            var reset = menu.Items.Add("Reset PC controls", null, delegate { SaveSlots(DefaultSlots); });
            menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                e.Cancel = hasTurn || launchRequest != null;
                if (e.Cancel) return;
                for (int i = 0; i < MaximumPins; i++)
                {
                    menu.Items[i].Available = i < dockSlots.Length;
                    if (i < dockSlots.Length) menu.Items[i].Text = (i + 1) + "   " + dockSlots[i];
                }
                reset.Enabled = !dockSlots.SequenceEqual(DefaultSlots);
            };
            edit.Click += delegate { PresentMenu(edit, menu); };
            edit.Disposed += delegate { menu.Dispose(); };
            pins.Add(edit);
            return edit;
        }

        private void AddDockPin(string name)
        {
            if (dockSlots.Length >= MaximumPins || !dockButtons.ContainsKey(name) || dockSlots.Contains(name)) return;
            SaveSlots(dockSlots.Concat(new[] {name}).ToArray());
        }

        private void ShowAddPin()
        {
            if (hasTurn || launchRequest != null || closing) return;
            if (dockSlots.Length >= MaximumPins) { ShowState("All 15 pins are in use. Unpin one from Edit."); return; }
            var menu=addPin.ContextMenuStrip;
            while (menu.Items.Count>0) menu.Items[menu.Items.Count-1].Dispose();
            menu.Items.Add("Pin a control   ·   "+dockSlots.Length+" / "+MaximumPins).Enabled=false;
            menu.Items.Add(new ToolStripSeparator());
            foreach (string name in dockButtons.Keys.Where(n=>!dockSlots.Contains(n)).OrderBy(n=>n))
            {
                string selected=name;
                menu.Items.Add(name,null,delegate { AddDockPin(selected); });
            }
            PresentMenu(addPin,menu);
        }

        private void PopulateSlotChoices(ToolStripItemCollection items, int slot)
        {
            while (items.Count > 0) items[items.Count - 1].Dispose();
            items.Add("Replace " + dockSlots[slot]).Enabled = false;
            items.Add(new ToolStripSeparator());
            foreach (string name in AppNames.Concat(new[] { "Audio", "RAM usage", "Monitor RAM" }))
            {
                if (name == "Audio") items.Add(new ToolStripSeparator());
                int other = Array.IndexOf(dockSlots, name);
                var choice = new ToolStripMenuItem(name) { Checked = other == slot };
                if (other >= 0 && other != slot) choice.ShortcutKeyDisplayString = "Swap " + (other + 1);
                choice.Click += delegate {
                    if (other == slot) return;
                    var updated = (string[])dockSlots.Clone();
                    if (other >= 0) updated[other] = updated[slot];
                    updated[slot] = name;
                    SaveSlots(updated);
                };
                items.Add(choice);
            }
            if (dockSlots.Length>1)
            {
                items.Add(new ToolStripSeparator());
                items.Add("Unpin "+dockSlots[slot],null,delegate {
                    SaveSlots(dockSlots.Where((name,i)=>i!=slot).ToArray());
                });
            }
        }

        private void SaveSlots(string[] layout)
        {
            if (hasTurn || launchRequest != null || closing) return;
            ArrangeSlots(layout);
            try
            {
                if (settings != null)
                {
                    settings.DockLayout = string.Join("|", layout);
                    ShowState("PC controls saved");
                    return;
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
            }
            ShowState("PC controls changed for this session only");
        }

        private void ArrangeSlots(string[] layout)
        {
            dockSlots = layout;
            foreach (var row in dockRows) row.SuspendLayout();
            try
            {
                foreach (var row in dockRows) row.Controls.Clear();
                for (int i = 0; i < layout.Length; i++)
                {
                    Button button = dockButtons[layout[i]];
                    button.TabIndex = i % 3;
                    if (unit > 0) button.Margin = PinSpacing(i % 3);
                    dockRows[i / 3].Controls.Add(button, i % 3, 0);
                }
                if (pcCard!=null && unit>0)
                {
                    FitDashboard();
                    leftRail.PerformLayout();
                }
                else MeasurePinColumns();
            }
            finally
            {
                foreach (var row in dockRows) row.ResumeLayout(true);
            }
        }
    }
}
