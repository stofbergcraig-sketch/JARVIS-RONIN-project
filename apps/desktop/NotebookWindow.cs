using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal static class PlannerStyle
    {
        internal static void Window(Form form, string title, Size size, Size minimum)
        {
            form.Text = RoninIdentity.Display + " · " + title;
            form.StartPosition = FormStartPosition.CenterParent;
            form.ShowInTaskbar = false;
            WindowEntrance.Prepare(form);
            form.AutoScaleDimensions = new SizeF(96,96);
            form.AutoScaleMode = AutoScaleMode.Dpi;
            form.Font = new Font("Segoe UI", 10);
            form.ClientSize = size;
            form.MinimumSize = minimum;
            form.BackColor = SystemInformation.HighContrast ? SystemColors.Window : Paper.Ground;
            form.ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Paper.Ink;
            form.HandleCreated += delegate { MainWindow.ApplyDarkFrame(form.Handle); };
            form.Shown += delegate { form.Bounds = MainWindow.FitWindow(form.Bounds, Screen.FromControl(form.Owner ?? form).WorkingArea); };
        }

        internal static void Field(Control field)
        {
            field.BackColor = SystemInformation.HighContrast ? SystemColors.Window : Paper.Control;
            field.ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : Paper.Ink;
            if (SystemInformation.HighContrast) return;
            var text = field as TextBoxBase;
            if (text != null && text.BorderStyle == BorderStyle.Fixed3D) text.BorderStyle = BorderStyle.FixedSingle;
            var list = field as ListBox;
            if (list != null && list.BorderStyle == BorderStyle.Fixed3D) list.BorderStyle = BorderStyle.FixedSingle;
            if (list != null || text != null) Paper.NativeDetail(field);
        }

        internal static Label Text(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(4,7,4,0), UseMnemonic = false };
        }

        internal static DesktopButton Button(string text, Action action)
        {
            // Width is in design pixels before the dialog scales for its display.
            int width;
            using (var font = new Font("Segoe UI", 14, GraphicsUnit.Pixel))
                width = TextRenderer.MeasureText(text, font).Width + 24;
            var control = new DesktopButton(Paper.Control, Paper.Note, Paper.Edge) {
                Text = text, Width = Math.Max(72, width),
                Height = 28, Margin = new Padding(2,0,2,0), FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            Field(control);
            control.FlatAppearance.BorderColor = SystemInformation.HighContrast ? SystemColors.WindowText : Paper.Edge;
            control.FlatAppearance.MouseOverBackColor = SystemInformation.HighContrast ? SystemColors.Highlight : Paper.Edge;
            control.Click += delegate { action(); };
            return control;
        }
    }

    internal sealed class NotebookWindow : Form
    {
        private readonly SettingsStore store;
        private string folderFilter;
        private readonly ComboBox sections = new SettingsChoice { AccessibleName = "Notebook section", DropDownStyle = ComboBoxStyle.DropDownList, Width = 155 };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = "Saved notes" };
        private readonly TextBox preview = new TextBox { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, AccessibleName = "Note and source" };
        private readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Button edit, remove, add;
        internal bool PersonalChanged { get; private set; }
        private NotebookSection Section { get { return (NotebookSection)sections.SelectedIndex; } }
        private NotebookEntry Selected { get { return list.SelectedItem as NotebookEntry; } }

        internal NotebookWindow(SettingsStore store, NotebookSection section, string folder = "")
        {
            this.store = store;
            folderFilter = section == NotebookSection.Personal ? "" : folder;
            SuspendLayout();
            PlannerStyle.Window(this, "Personal wiki and notes", new Size(764,445), new Size(550,352));
            var panel = new TableLayoutPanel { ColumnCount = 1, RowCount = 4, Dock = DockStyle.Fill, Padding = new Padding(15) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            HermesTheme.StyleChoice(sections);
            sections.Items.AddRange(new object[] { "Personal wiki", "Project notes", "Working notes" });
            sections.SelectedIndex = (int)section;
            sections.SelectedIndexChanged += delegate { folderFilter = ""; Text = RoninIdentity.Display + " · Personal wiki and notes"; RefreshNotes(null); };
            if (folderFilter.Length > 0) Text += " · " + folderFilter;
            var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            fields.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            PlannerStyle.Field(list);
            PlannerStyle.Field(preview);
            fields.Controls.Add(list,0,0);
            fields.Controls.Add(preview,1,0);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            add = PlannerStyle.Button("New note", () => Edit(null));
            edit = PlannerStyle.Button("Edit", () => Edit(Selected));
            remove = PlannerStyle.Button("Remove", Remove);
            var close = PlannerStyle.Button("Close", Close);
            CancelButton = close;
            actions.Controls.AddRange(new Control[] { add,edit,remove,close });
            panel.Controls.Add(sections,0,0);
            panel.Controls.Add(fields,0,1);
            panel.Controls.Add(status,0,2);
            panel.Controls.Add(actions,0,3);
            Controls.Add(panel);
            ResumeLayout(true);
            list.SelectedIndexChanged += delegate {
                edit.Enabled = remove.Enabled = Selected != null;
                preview.Text = Selected == null ? "" : Selected.Topic + Environment.NewLine + Environment.NewLine +
                    Selected.Body + Environment.NewLine + Environment.NewLine + Selected.Origin;
            };
            list.DoubleClick += delegate { if (Selected != null) Edit(Selected); };
            RefreshNotes(null);
        }

        private void RefreshNotes(NotebookEntry focus)
        {
            add.Enabled = edit.Enabled = remove.Enabled = false;
            list.Items.Clear();
            preview.Clear();
            try
            {
                var rows = store.ReadNotebook(Section).Where(row => folderFilter.Length == 0 ||
                    row.Folder.Equals(folderFilter, StringComparison.OrdinalIgnoreCase)).OrderBy(row => row.Folder).ThenBy(row => row.Topic).ToArray();
                list.Items.AddRange(rows);
                if (rows.Length > 0)
                    list.SelectedIndex = focus == null ? 0 : Math.Max(0, Array.FindIndex(rows, entry => entry.Id == focus.Id));
                else preview.Text = "No notes yet. Choose New note to add one.";
                add.Enabled = true;
                status.Text = Section == NotebookSection.Personal ?
                    "Local chat can recall these facts. Choose a unique title for each. Your original Memory ledger stays separate." :
                    "Only available by explicit lookup. Use the same title for a decision or deadline you want to revise.";
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                status.Text = "This section couldn't be opened. No entries were changed.";
            }
        }

        private void Remove()
        {
            var row = Selected;
            if (row == null || !SanityCheck.Confirm(this, "Remove note",
                "Removing “" + row + "” from " + sections.Text + " permanently deletes this entry.",
                "Cancel and copy the text first, or edit the existing note.")) return;
            try
            {
                bool deleted = store.RemoveNotebook(row);
                if (deleted && Section == NotebookSection.Personal) PersonalChanged = true;
                RefreshNotes(null);
                if (!deleted) status.Text = "This entry changed. Review it again before removing.";
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                status.Text = "Couldn't remove the entry. Reload to check.";
            }
        }

        private static TextBox Input(string title, string initial, int limit)
        {
            var box = new TextBox { Text = initial, MaxLength = limit, Dock = DockStyle.Fill, AccessibleName = title };
            PlannerStyle.Field(box);
            return box;
        }

        private void Edit(NotebookEntry row)
        {
            var section = Section;
            using (var dialog = new Form())
            {
                dialog.SuspendLayout();
                PlannerStyle.Window(dialog, (row == null ? "Add to " : "Edit in ") + sections.Text, new Size(605,390), new Size(505,394));
                var panel = new TableLayoutPanel { ColumnCount = 2, RowCount = 7, Dock = DockStyle.Fill, Padding = new Padding(15) };
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,142));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                foreach (int h in new[] { 37,37,0,37,46,49,38 }) panel.RowStyles.Add(h == 0 ?
                    new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.Absolute,h));
                var folder = Input("Project or task", row == null ? folderFilter : row.Folder, 48);
                folder.Enabled = section != NotebookSection.Personal && folderFilter.Length == 0;
                var topic = Input("Title", row == null ? "" : row.Topic,48);
                var body = Input("Note", row == null ? "" : row.Body, section == NotebookSection.Personal ? 100 : 750);
                body.Multiline = true;
                body.ScrollBars = ScrollBars.Vertical;
                var source = Input("Optional source", row == null ? "" : row.Reference,120);
                panel.Controls.Add(PlannerStyle.Text(section == NotebookSection.Working ? "Task" : section == NotebookSection.Project ? "Project" : "Personal"),0,0);
                panel.Controls.Add(folder,1,0);
                panel.Controls.Add(PlannerStyle.Text("Title"),0,1);
                panel.Controls.Add(topic,1,1);
                panel.Controls.Add(PlannerStyle.Text("Note"),0,2);
                panel.Controls.Add(body,1,2);
                panel.Controls.Add(PlannerStyle.Text("Source (optional)"),0,3);
                panel.Controls.Add(source,1,3);
                var privacy = new Label { Dock = DockStyle.Fill, Text = "Encrypted for your Windows account until removed. Avoid secrets. " +
                    (section == NotebookSection.Personal ? "Local chat can use these facts. HERMES speech stays on this PC." :
                    "Project and working notes stay out of ordinary chat.") };
                if (!SystemInformation.HighContrast) privacy.ForeColor = Paper.Note;
                panel.Controls.Add(privacy,0,4);
                panel.SetColumnSpan(privacy,2);
                var notice = new Label { Dock = DockStyle.Fill, UseMnemonic = false, Text = "Give each topic a unique title. Existing values are protected." };
                panel.Controls.Add(notice,0,5);
                panel.SetColumnSpan(notice,2);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill };
                var save = PlannerStyle.Button("Save", () => {
                    try
                    {
                        string content = body.Text.Replace("\r\n"," ").Replace('\n',' ').Replace('\r',' ').Trim();
                        if (row != null && !String.Equals(content,row.Body,StringComparison.Ordinal) &&
                            !SanityCheck.Confirm(dialog, "Replace value", "This replaces the saved value for “" + row + "”.\r\n\r\n" +
                                row.Body + "\r\n\r\nWith\r\n" + content,
                                "Cancel and save a new topic to keep both versions.")) return;
                        var saved = store.SaveNotebook(section,folder.Text,topic.Text,content,source.Text,row);
                        if (section == NotebookSection.Personal) PersonalChanged = true;
                        RefreshNotes(saved);
                        dialog.DialogResult = DialogResult.OK;
                    }
                    catch (ArgumentException error) { notice.Text = error.Message; }
                    catch (Exception error)
                    {
                        if (!Program.IsStorageError(error)) throw;
                        notice.Text = "Unable to save this note. Your draft is still here.";
                    }
                });
                var cancel = PlannerStyle.Button("Cancel", dialog.Close);
                buttons.Controls.Add(save);
                buttons.Controls.Add(cancel);
                panel.Controls.Add(buttons,1,6);
                dialog.Controls.Add(panel);
                dialog.ResumeLayout(true);
                dialog.CancelButton = cancel;
                dialog.ActiveControl = folder.Enabled ? folder : topic;
                dialog.ShowDialog(this);
            }
        }
    }
}
