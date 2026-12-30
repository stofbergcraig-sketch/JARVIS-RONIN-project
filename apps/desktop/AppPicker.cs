using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed class AppPicker : Form
    {
        private readonly ListBox apps;
        private readonly TextBox search;
        private readonly Label details;
        private readonly DesktopButton select;
        private InstalledApp[] catalog = new InstalledApp[0];
        internal string Target { get; private set; }

        internal AppPicker(string alias, bool saveShortcut)
        {
            Text = "Change app · " + alias;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            WindowEntrance.Prepare(this);
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10);
            ClientSize = new Size(560, 400);
            MinimumSize = new Size(380, 290);
            bool contrast = SystemInformation.HighContrast;
            BackColor = contrast ? SystemColors.Window : Paper.Ground;
            ForeColor = contrast ? SystemColors.WindowText : Paper.Ink;
            var surface = contrast ? SystemColors.Window : Paper.Control;

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            grid.Controls.Add(new Label { Text = "Search installed apps", Dock = DockStyle.Fill }, 0, 0);
            search = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Search installed apps", BackColor = surface, ForeColor = ForeColor };
            apps = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = "Installed apps", BackColor = surface, ForeColor = ForeColor };
            details = new Label { Dock = DockStyle.Fill, Text = "Reading the Windows app list…", AutoEllipsis = true };
            grid.Controls.Add(new SettingsField(search,true), 0, 1);
            Paper.NativeDetail(apps);
            if(!contrast)apps.BorderStyle=BorderStyle.FixedSingle;
            grid.Controls.Add(apps, 0, 2);
            grid.Controls.Add(details, 0, 3);

            // Fit all three actions on a single line all the way down to
            // MinimumSize. Auto-sized FlowLayout used to wrap Browse off-screen.
            var buttons = new TableLayoutPanel { Dock=DockStyle.Fill, Margin=Padding.Empty, ColumnCount=3, RowCount=1 };
            foreach(int share in new[]{40,24,36})buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,share));
            select = MakeButton(saveShortcut ? "Save shortcut" : "Use this app", surface);
            select.Enabled = false;
            select.Click += (_, __) => Choose();
            var cancel = MakeButton("Cancel", surface);
            cancel.DialogResult = DialogResult.Cancel;
            var browse = MakeButton("Browse for .exe…", surface);
            browse.Click += (_, __) => Browse();
            select.CompactLabel=saveShortcut?"Save":"Use app";
            browse.CompactLabel="Browse…";
            buttons.Controls.Add(select,2,0);
            buttons.Controls.Add(cancel,1,0);
            buttons.Controls.Add(browse,0,0);
            grid.Controls.Add(buttons, 0, 4);
            Controls.Add(grid);
            ResumeLayout(true);
            search.TextChanged += (_, __) => RefreshList();
            apps.SelectedIndexChanged += (_, __) => SelectApp();
            apps.DoubleClick += (_, __) => Choose();
            AcceptButton = select;
            CancelButton = cancel;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                    catalog = (await Task.Run(() => InstalledApps.Read(deadline.Token))).ToArray();
            }
            catch (OperationCanceledException) { }
            if (!IsDisposed && Visible) RefreshList();
        }

        private DesktopButton MakeButton(string title, Color surface)
        {
            var button = new DesktopButton(surface, ForeColor, Paper.Edge) {
                Text = title, AccessibleName=title, Dock=DockStyle.Fill, BackColor = surface, ForeColor = ForeColor,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = Paper.Edge;
            return button;
        }

        private void RefreshList()
        {
            string filter = search.Text.Trim();
            apps.BeginUpdate();
            try
            {
                apps.Items.Clear();
                apps.Items.AddRange(catalog.Where(app => app.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    .Cast<object>().ToArray());
            }
            finally { apps.EndUpdate(); }
            SelectApp();
        }

        private void SelectApp()
        {
            var item = apps.SelectedItem as InstalledApp;
            select.Enabled = item != null;
            details.Text = item == null ? (apps.Items.Count == 0 ? "No apps found. You can browse for an executable." :
                "Select an app to review its target.") : item.Target;
        }

        private void Choose()
        {
            var item = apps.SelectedItem as InstalledApp;
            if (item == null) return;
            Target = item.Target;
            DialogResult = DialogResult.OK;
        }

        private void Browse()
        {
            using (var dialog = new OpenFileDialog {
                Filter = "Windows applications (*.exe)|*.exe", CheckFileExists = true, DereferenceLinks = false,
                RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                Target = dialog.FileName;
                DialogResult = DialogResult.OK;
            }
        }
    }
}
