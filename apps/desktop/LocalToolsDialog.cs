using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed class LocalToolsDialog : Form
    {
        private readonly SettingsStore store;
        private readonly ComboBox kind;
        private readonly ListBox grants;
        private readonly TextBox alias, target;
        private readonly Button browse, remove;
        private readonly Label sample;
        private readonly CheckBox volume;
        private readonly Color surface, ink, border, subdued;
        private bool refreshing;

        internal LocalToolsDialog(SettingsStore store)
        {
            this.store = store;
            SuspendLayout();
            WindowEntrance.Prepare(this);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Local tools";
            bool highContrast = SystemInformation.HighContrast;
            BackColor = highContrast ? SystemColors.Window : Color.Black;
            ink = highContrast ? SystemColors.WindowText : Paper.Ink;
            surface = highContrast ? SystemColors.Window : Paper.Control;
            border = highContrast ? SystemColors.WindowText : Paper.Edge;
            subdued = highContrast ? SystemColors.GrayText : Paper.Note;
            ForeColor = ink;
            Font = new Font("Segoe UI", 10);
            ClientSize = new Size(560, 460);
            MinimumSize = new Size(500, 450);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 10 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
            for (int row = 0; row < 10; row++)
                layout.RowStyles.Add(row == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var heading = new TableLayoutPanel { AutoSize=true, ColumnCount=2, RowCount=1, Dock=DockStyle.Top, Margin=Padding.Empty };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            heading.Controls.Add(Paper.SettingsHeading(this,new Label { Text="Approved targets", AutoSize=true,
                Anchor=AnchorStyles.Left, UseMnemonic=false }),0,0);
            kind = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Approval type",
                Dock = DockStyle.Top, BackColor = surface, ForeColor = ink };
            HermesTheme.StyleChoice(kind);
            kind.Items.AddRange(new object[] { "Applications", "Websites", "Search folders" });
            heading.Controls.Add(kind,1,0);
            Add(layout,heading,0);
            sample = new Label { AutoSize = true, ForeColor=Paper.Note, Margin = new Padding(3, 5, 3, 5) };
            Add(layout, sample, 1);
            grants = new ApprovalList { Dock = DockStyle.Fill, AccessibleName = "Approved targets", IntegralHeight = false,
                BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.FixedSingle, HorizontalScrollbar = true };
            Paper.NativeDetail(grants);
            Add(layout, grants, 2);
            Add(layout, new Label { Text = "Command name", AutoSize = true, Margin=new Padding(3,7,3,2) }, 3);
            alias = new TextBox { Dock = DockStyle.Top, AccessibleName = "Command name", MaxLength = 40,
                BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.FixedSingle };
            Add(layout, new SettingsField(alias), 4);
            Add(layout, new Label { Text = "Exact target", AutoSize = true, Margin=new Padding(3,5,3,2) }, 5);
            target = new TextBox { Dock = DockStyle.Top, AccessibleName = "Exact target", MaxLength = 2048,
                BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.FixedSingle };
            layout.Controls.Add(new SettingsField(target), 0, 6);
            browse = Button("Browse…", Browse);
            layout.Controls.Add(browse, 1, 6);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, Margin=new Padding(0,4,0,0) };
            buttons.Controls.Add(Button("Approve target", Approve));
            remove = Button("Revoke", Revoke);
            buttons.Controls.Add(remove);
            Add(layout, buttons, 7);
            volume = new HermesCheckBox { Text = "Allow changes to Windows output volume", AutoSize=true, SwitchFace=true,
                RightSwitch=true, Dock=DockStyle.Top, Margin = new Padding(3, 10, 3, 8) };
            Add(layout, volume, 8);
            var close = Button("Close", delegate { Close(); });
            layout.Controls.Add(close, 1, 9);
            CancelButton = close;

            kind.SelectedIndexChanged += delegate { alias.Clear(); target.Clear(); RefreshGrants(); };
            grants.SelectedIndexChanged += delegate
            {
                var item = grants.SelectedItem as GrantDisplay;
                remove.Enabled = item != null;
                if (item != null)
                {
                    alias.Text = item.Alias;
                    target.Text = item.Target;
                }
            };
            volume.CheckedChanged += delegate
            {
                if (refreshing) return;
                Safely(() => store.SetGrant(Capability.VolumeWrite, "output", volume.Checked ? "allowed" : null));
                RefreshGrants();
            };
            kind.SelectedIndex = 0;
            ResumeLayout(true);
        }

        private Capability Selection
        {
            get { return kind.SelectedIndex == 0 ? Capability.App : kind.SelectedIndex == 1 ? Capability.Website : Capability.Folder; }
        }

        private void RefreshGrants()
        {
            refreshing = true;
            try
            {
                grants.Items.Clear();
                grants.AccessibleDescription = "Approvals unavailable.";
                remove.Enabled = false;
                browse.Enabled = Selection != Capability.Website;
                sample.Text = Selection == Capability.App ? "Example command   Open Steam" :
                    Selection == Capability.Website ? "Example command   Open website Docs" : "Example command   Find report in Projects";
                Safely(() =>
                {
                    foreach (KeyValuePair<string, string> row in store.ListGrants(Selection))
                        grants.Items.Add(new GrantDisplay(row.Key, WindowsLocalTools.DisplayGrant(row.Value)));
                    grants.AccessibleDescription = grants.Items.Count==0 ?
                        (Selection==Capability.App?"No applications approved":Selection==Capability.Website?
                            "No websites approved":"No search folders approved") :
                        "Select an approval to review its command name and exact target.";
                    volume.Checked = store.FindGrant(Capability.VolumeWrite, "output") != null;
                });
            }
            finally { refreshing = false; grants.Invalidate(); }
        }

        private void Browse(object sender, EventArgs args)
        {
            if (Selection == Capability.App)
            {
                using (var picker = new OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe", CheckFileExists = true })
                    if (picker.ShowDialog(this) == DialogResult.OK) target.Text = picker.FileName;
            }
            else if (Selection == Capability.Folder)
            {
                using (var picker = new FolderBrowserDialog { ShowNewFolderButton = false })
                    if (picker.ShowDialog(this) == DialogResult.OK) target.Text = picker.SelectedPath;
            }
        }

        private void Approve(object sender, EventArgs args)
        {
            Safely(() =>
            {
                string name = alias.Text.Trim().ToLowerInvariant();
                if (!LocalTools.ValidAlias(name))
                {
                    MessageBox.Show(this, "Use a short name with letters, digits, spaces or hyphens.", Text);
                    return;
                }
                string value = WindowsLocalTools.ValidateTarget(Selection, target.Text.Trim());
                if (Selection == Capability.App)
                    value = WindowsLocalTools.IdentifyFile(Selection, name, value, null, System.Threading.CancellationToken.None).Identity;
                if (Selection == Capability.Website && name.EndsWith(LaunchTargets.BraveSuffix, StringComparison.Ordinal))
                {
                    MessageBox.Show(this, "Use an alias without the words “in Brave”.", Text);
                    return;
                }
                string existing = store.FindGrant(Selection,name);
                if (existing != null && existing != value && !SanityCheck.Confirm(this, "Replace approval",
                    "Commands using “" + name + "” will now use a different target. Check the new path before you approve it.",
                    "Cancel and use a different alias to keep the existing target.")) return;
                if (!store.SetGrant(Selection, name, value))
                    MessageBox.Show(this, "This approval list is full.", Text);
                RefreshGrants();
            });
        }

        private void Revoke(object sender, EventArgs args)
        {
            var item = grants.SelectedItem as GrantDisplay;
            if (item == null) return;
            Safely(() =>
            {
                store.SetGrant(Selection, item.Alias, null);
                alias.Clear();
                target.Clear();
                RefreshGrants();
            });
        }

        private void Safely(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                if (!(Program.IsStorageError(error) || error is System.ComponentModel.Win32Exception))
                    throw;
                MessageBox.Show(this, "That target or local setting could not be saved or loaded. Check the path and permissions.", Text);
            }
        }

        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            MainWindow.ApplyDarkFrame(Handle);
        }

        protected override void OnShown(EventArgs args)
        {
            base.OnShown(args);
            if (Owner != null)
                Icon = Owner.Icon;
        }

        private Button Button(string text, EventHandler action)
        {
            var button = new DesktopButton(surface, subdued, border)
            {
                Text = text, AccessibleName = text, AutoSize = true, BackColor = surface, ForeColor = ink,
                Face=ButtonFace.Pill, AutoSizeMode=AutoSizeMode.GrowAndShrink, Cursor=Cursors.Hand,
                Padding=new Padding(12,3,12,3), MinimumSize=new Size(91,30),Anchor=AnchorStyles.Left|AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = border;
            button.FlatAppearance.MouseOverBackColor = SystemInformation.HighContrast ? surface : border;
            button.Click += action;
            return button;
        }

        private static void Add(TableLayoutPanel layout, Control control, int row)
        {
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 2);
        }

        // Paint empty-state copy without adding a selectable list item or
        // covering the native control with a label that intercepts input.
        private sealed class ApprovalList : ListBox
        {
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                // WM_PRINT delegates the client area to WM_PRINTCLIENT.
                // Drawing in both messages makes the captured text bolder.
                if((m.Msg!=15 && m.Msg!=0x318) || !IsHandleCreated ||
                    IsDisposed || Items.Count!=0 || String.IsNullOrEmpty(AccessibleDescription))return;
                using(var g=m.WParam==IntPtr.Zero?CreateGraphics():Graphics.FromHdc(m.WParam))
                    TextRenderer.DrawText(g,AccessibleDescription,Font,ClientRectangle,Paper.Note,
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }

        private sealed class GrantDisplay
        {
            internal readonly string Alias, Target;
            internal GrantDisplay(string alias, string target) { Alias = alias; Target = target; }
            public override string ToString() { return Alias + "   " + Target; }
        }
    }
}
