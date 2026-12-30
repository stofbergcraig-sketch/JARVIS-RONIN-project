using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed class WorkUpdatesWindow : Form
    {
        private readonly SettingsStore store;
        private readonly TextBox report = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill, AccessibleName = "Work and unread mail report" };
        private readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, AccessibleName = "Source status" };
        private readonly Button mail, work, refresh, forget;
        private readonly Button[] subscriptions = new Button[2];

        internal WorkUpdatesWindow(SettingsStore store)
        {
            this.store = store;
            SuspendLayout();
            PlannerStyle.Window(this, "Work updates and read-only mail", new Size(760, 500), new Size(580, 420));
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(14) };
            // A native tab can report its previous display rectangle as its
            // preferred width. The window owns this width, not the tab.
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            TabControl tabs = SystemInformation.HighContrast ? new TabControl() : new AssistantSettingsDialog.SettingsTabs();
            tabs.Dock = DockStyle.Fill;
            var sources = new TabPage("Local exports") { Padding = new Padding(8) };
            var catalogue = new TabPage("Connector catalogue") { Padding = new Padding(8) };
            tabs.TabPages.AddRange(new[] { sources, catalogue });
            var blurb = new Label { Dock = DockStyle.Fill, AutoSize = false,
                Text = "Choose a local CSV or TSV. Select two work files together to combine tickets and customer updates. Daily checks are read-only. Reports are encrypted on this PC.",
                AccessibleName = "Local export privacy information" };
            if (!SystemInformation.HighContrast)
            {
                sources.BackColor = catalogue.BackColor = Paper.Control;
                sources.ForeColor = catalogue.ForeColor = Paper.Ink;
                blurb.ForeColor = Paper.Note;
            }
            var sourceLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(6) };
            sourceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sourceLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 67));
            sourceLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            PlannerStyle.Field(report);
            sourceLayout.Controls.Add(blurb, 0, 0);
            sourceLayout.Controls.Add(report, 0, 1);
            sources.Controls.Add(sourceLayout);

            var inventory = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill, AccessibleName = "Available connectors and access scopes",
                Text = "AVAILABLE ON THIS PC\r\n" +
                    RoninIdentity.Display + " calendar · Local reminders and appointments only.\r\n" +
                    "Selected files · Read only when attached; selected excerpts stay with the current conversation.\r\n" +
                    "Public websites · Open and watch a page you choose in the private " + RoninIdentity.Display + " browser.\r\n" +
                    "Mail CSV · From, Subject and Read or Unread (true/false), or Status (read/unread). Optional Category and Importance group newsletters and important messages.\r\n" +
                    "Jira CSV · Issue key, Summary, Status.\r\n" +
                    "Support CSV · Ticket ID, Subject, Status and optionally Customer or Requester.\r\n" +
                    "Mail TSV · Status, Category, Sender, Subject.\r\n" +
                    "Work TSV · Type (ticket/customer), Project, Status, Update.\r\n" +
                    "Up to 512 KB per file. Refresh the original export to provide new information. Only these files are checked each day.\r\n\r\n" +
                    "NOT CONNECTED\r\n" +
                    "Google or Microsoft inbox · Choose an account and authorise a read-only integration before use.\r\n" +
                    "Cloud files, phone, fitness and another computer · No account or device is paired.\r\n\r\n" +
                    RoninIdentity.Display + " has no send, forward, draft, delete or mark-as-read permission in this panel. No connector is enabled by opening this catalogue." };
            PlannerStyle.Field(inventory);
            var catalogueLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            catalogueLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            catalogueLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            catalogueLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var choices = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            subscriptions[0] = PlannerStyle.Button("Mail export", () => Toggle(1));
            subscriptions[1] = PlannerStyle.Button("Work export", () => Toggle(2));
            foreach (var option in subscriptions) option.Width = Math.Max(168, option.Width);
            choices.Controls.AddRange(subscriptions);
            catalogueLayout.Controls.Add(inventory,0,0);
            catalogueLayout.Controls.Add(choices,0,1);
            catalogue.Controls.Add(catalogueLayout);
            shell.Controls.Add(tabs, 0, 0);
            shell.SetRowSpan(tabs, 2);
            shell.Controls.Add(status, 0, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, AutoSize = true };
            mail = PlannerStyle.Button("Mail file…", () => Import(true));
            work = PlannerStyle.Button("Work files…", () => Import(false));
            refresh = PlannerStyle.Button("Recheck", Recheck);
            forget = PlannerStyle.Button("Forget both…", Forget);
            var close = PlannerStyle.Button("Close", Close);
            CancelButton = close;
            actions.Controls.AddRange(new Control[] { mail, work, refresh, forget, close });
            shell.Controls.Add(actions, 0, 3);
            Controls.Add(shell);
            ResumeLayout(true);
            if (store != null) LoadSaved();
            mail.Enabled = work.Enabled = refresh.Enabled = forget.Enabled = store != null;
            subscriptions[0].Enabled = subscriptions[1].Enabled = store != null;
        }

        private void Toggle(int id)
        {
            try
            {
                var item = store.BriefSource(id);
                if (item == null) { Import(id == 1); return; }
                item.Paused = !item.Paused;
                item.Notice = false;
                store.SaveBriefSource(id, item);
                LoadSaved();
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                status.Text = "Unable to save this connector preference.";
            }
        }

        private void LoadSaved()
        {
            var email = store.BriefSource(1);
            var updates = store.BriefSource(2);
            subscriptions[0].Text = (email == null ? "Choose" : email.Paused ? "Resume" : "Pause") + " mail export";
            subscriptions[1].Text = (updates == null ? "Choose" : updates.Paused ? "Resume" : "Pause") + " work export";
            report.Text = Join(email, updates);
            status.Text = "Mail export: " + SourceState(email) + "   ·   Work export: " + SourceState(updates);
        }

        private static string SourceState(LocalBriefSource item)
        {
            if (item == null) return "not imported";
            if (item.Paused) return "paused";
            return item.Missing ? "file unavailable" : "checked " + item.CheckedDay;
        }

        private static string Join(LocalBriefSource mail, LocalBriefSource work)
        {
            string left = mail == null ? "Unread mail\r\nNo local export imported." : "Unread mail · " + SourceState(mail) + "\r\n" +
                (mail.Missing ? "The selected export is unavailable. The previous report is retained." : mail.Summary);
            string right = work == null ? "Work updates\r\nNo local export imported." : "Work updates · " + SourceState(work) + "\r\n" +
                (work.Missing ? "The selected export is unavailable. The previous report is retained." : work.Summary);
            return left + "\r\n\r\n" + right;
        }

        private void Import(bool isMail)
        {
            using (var dialog = new OpenFileDialog { Title = isMail ? "Choose one mail export for daily read-only checks" : "Choose one or two work exports for daily read-only checks",
                Filter = "Local exports (*.csv, *.tsv)|*.csv;*.tsv", CheckFileExists = true, Multiselect = !isMail })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string paths = String.Join("|", Array.ConvertAll(dialog.FileNames, Path.GetFullPath));
                    var next = store.BriefSource(isMail ? 1 : 2) ?? new LocalBriefSource();
                    if (!string.IsNullOrEmpty(next.Source) && !string.Equals(next.Source,paths,StringComparison.OrdinalIgnoreCase) &&
                        !SanityCheck.Confirm(this,"Replace import","This replaces your saved source paths and the previous local summary.",
                            "Cancel to keep the current import, or copy its summary first. Original export files stay untouched.")) return;
                    string old = next.Digest;
                    next.Source = paths;
                    next.Paused = false;
                    next.Refresh(isMail, DateTime.Now);
                    bool changed = old != null && old != next.Digest;
                    next.Notice = false;
                    next.Missing = false;
                    store.SaveBriefSource(isMail ? 1 : 2, next);
                    LoadSaved();
                    status.Text = (changed ? "Updated report imported." : "Report imported and checked.") + " Original file unchanged.";
                }
                catch (Exception error)
                {
                    if (error is InvalidDataException || error is ArgumentException || error is IOException ||
                        error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception)
                        status.Text = error.Message;
                    else if (Program.IsStorageError(error)) status.Text = "The encrypted source record could not be saved; the previous record is retained.";
                    else throw;
                }
            }
        }

        internal void RefreshSavedSources()
        {
            Recheck();
        }

        private void Recheck()
        {
            if (store == null) return;
            try
            {
                int checkedFiles = 0, unavailable = 0;
                DateTime now = DateTime.Now;
                foreach (int id in new[] { 1, 2 })
                {
                    var item = store.BriefSource(id);
                    if (item == null || item.Paused || string.IsNullOrWhiteSpace(item.Source)) continue;
                    try
                    {
                        item.Refresh(id == 1,now);
                        checkedFiles++;
                    }
                    catch (Exception error)
                    {
                        if (!(error is InvalidDataException || error is ArgumentException || error is IOException ||
                            error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception)) throw;
                        item.CheckedDay = LocalBriefSource.Day(now);
                        item.Missing = true;
                        unavailable++;
                    }
                    item.Notice = false;
                    store.SaveBriefSource(id, item);
                }
                LoadSaved();
                status.Text = unavailable > 0 ? "Some exports could not be checked. Verify the files and column headings." :
                    checkedFiles == 0 ? "No active exports. Choose a file or resume a paused source." :
                    "Active local exports checked read-only.";
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                status.Text = "Encrypted source storage is unavailable.";
            }
        }

        private void Forget()
        {
            if (!SanityCheck.Confirm(this, "Forget sources", "This deletes both saved paths and encrypted summaries. Original export files stay untouched.",
                "Cancel to check that you still have the originals before removing these imports.")) return;
            try
            {
                store.SaveBriefSource(1, null);
                store.SaveBriefSource(2, null);
                LoadSaved();
                status.Text = "Imported records forgotten. Original files were not changed.";
            }
            catch (Exception error)
            {
                if (Program.IsStorageError(error)) status.Text = "The saved records could not be removed.";
                else throw;
            }
        }
    }
}
