using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed class WeekCalendar : Form
    {
        private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB");
        private readonly SettingsStore store;
        private readonly Func<string, Task<TurnResult>> submit;
        private readonly DataGridView clock;
        private readonly ListBox agenda;
        private readonly Label summary, details, feedback, sideTitle, dayEmpty, planNote;
        private readonly TableLayoutPanel rows, body, footer, toolbar, selection;
        private readonly Panel side;
        private readonly TableLayoutPanel dayActions;
        private readonly ListBox dayList;
        private readonly TextBox briefing;
        private readonly DesktopButton weekButton, dayButton, briefButton;
        private ScheduledItem[] reminders = new ScheduledItem[0];
        private enum Page { Week, Agenda, Briefing }
        private Page page = Page.Week;
        private bool fitting;
        internal DialogueOptions BriefingStyle { private get; set; }
        private readonly Button add, cancelReminder, nextReminder, exportReminder;
        private ScheduledItem upcoming;
        private readonly Timer refresh = new Timer { Interval = 15000 };
        private readonly Color surface, subdued;
        private DateTime week, displayedDay, displayedWeek;
        private int weekOffset;
        private ScheduledItem[] shownEntries;
        private bool loading;
        private bool scheduleAvailable;
        private BriefingSettings agendaPlan;
        private bool submitting;

        internal WeekCalendar(SettingsStore store, Func<string, Task<TurnResult>> submit = null)
        {
            this.store = store;
            this.submit = submit;
            Text = RoninIdentity.Spoken + " · This week";
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            SuspendLayout();
            WindowEntrance.Prepare(this);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1030, 660);
            MinimumSize = new Size(510, 398);
            bool contrast = SystemInformation.HighContrast;
            BackColor = contrast ? SystemColors.Window : PanelStyle.Canvas;
            Font = new Font("Segoe UI", 9.5f);
            ForeColor = contrast ? SystemColors.WindowText : Paper.Ink;
            surface = contrast ? SystemColors.Window : PanelStyle.Field;
            subdued = contrast ? SystemColors.WindowText : Paper.Note;

            rows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(14, 8, 14, 10) };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 4, RowCount = 1 };
            header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
            summary = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
                UseMnemonic = false, BackColor = BackColor, ForeColor = Paper.Title };
            Paper.DialogLabel(this, summary, 1.09f, FontStyle.Bold);
            header.Controls.Add(summary, 0, 0);
            var today = Button("Today");
            today.Click += (_, __) => NavigateToWeek(0);
            var previous = Button("‹");
            previous.AccessibleName = "Previous week";
            previous.Click += (_, __) => NavigateToWeek(weekOffset - 1);
            var next = Button("›");
            next.AccessibleName = "Next week";
            next.Click += (_, __) => NavigateToWeek(weekOffset + 1);
            nextReminder = Button("Next reminder");
            nextReminder.AccessibleName = "Next reminder";
            ((DesktopButton)nextReminder).CompactLabel="Next";
            nextReminder.Click += (_, __) => SelectNextReminder();
            header.Controls.Add(previous, 1, 0);
            header.Controls.Add(today, 2, 0);
            header.Controls.Add(next, 3, 0);
            var planner = Button("Day planner");
            planner.AccessibleName="Day planner";
            planner.CompactLabel="Planner";
            planner.Click += delegate {
                var hour = SelectedHour();
                using (var view = new DayPlanner(store, hour == DateTime.MinValue ? DateTime.Today : hour.Date))
                    view.ShowDialog(this);
                RefreshCalendar();
            };
            toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = Padding.Empty };
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (int width in new[] { 140, 116, 0, 78, 94, 94 })
                toolbar.ColumnStyles.Add(width == 0 ? new ColumnStyle(SizeType.Percent,100) : new ColumnStyle(SizeType.Absolute,width));
            weekButton = Button("Week");
            dayButton = Button("Agenda");
            briefButton = Button("Briefing");
            weekButton.Name = "CalendarWeek";
            dayButton.Name = "CalendarAgenda";
            briefButton.Name = "CalendarBriefing";
            weekButton.AccessibleName = "Week view";
            dayButton.AccessibleName = "Selected day's agenda";
            briefButton.AccessibleName = "Today's briefing";
            weekButton.Click += delegate { ShowPage(Page.Week); };
            dayButton.Click += delegate { ShowPage(Page.Agenda); };
            briefButton.Click += delegate { ShowPage(Page.Briefing); };
            toolbar.Controls.Add(nextReminder, 0, 0);
            toolbar.Controls.Add(planner, 1, 0);
            toolbar.Controls.Add(weekButton, 3, 0);
            toolbar.Controls.Add(dayButton, 4, 0);
            toolbar.Controls.Add(briefButton, 5, 0);

            body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 8, 0, 4) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            side = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(12), BackColor = surface };
            sideTitle = new Label { Dock = DockStyle.Top, Height = 32, ForeColor = Paper.Title, AutoEllipsis = true, UseMnemonic = false };
            Paper.SettingsHeading(this, sideTitle);
            briefing = new TextBox { Name = "LocalBriefing", AccessibleName = "Today's local briefing", Multiline = true,
                Dock = DockStyle.Fill, WordWrap = true, ReadOnly = true, BorderStyle = BorderStyle.None,
                ScrollBars = ScrollBars.Vertical, BackColor = surface, ForeColor = ForeColor, Visible = false };
            dayList = new ListBox { Name = "DayAgenda", AccessibleName = "Reminders on the selected date",
                Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None, BackColor = surface, ForeColor = ForeColor };
            dayEmpty = new Label { Dock = DockStyle.Fill, ForeColor = subdued, AutoEllipsis = true, UseMnemonic = false };
            if (!contrast)
            {
                dayList.DrawMode = DrawMode.OwnerDrawFixed;
                dayList.DrawItem += DrawDayItem;
            }
            dayList.SelectedIndexChanged += delegate { SelectDayReminder(false); };
            dayList.DoubleClick += delegate { SelectDayReminder(true); };
            dayList.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { SelectDayReminder(true); e.SuppressKeyPress = true; } };
            Paper.NativeDetail(briefing);
            Paper.NativeDetail(dayList);
            dayActions = new TableLayoutPanel { Dock = DockStyle.Top, Height = 35, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            dayActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dayActions.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            sideTitle.Dock = DockStyle.Fill;
            sideTitle.TextAlign = ContentAlignment.MiddleLeft;
            dayActions.Controls.Add(sideTitle, 0, 0);
            foreach (int step in new[]{ -1, 1 })
            {
                dayActions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 35));
                var jump = Button(step < 0 ? "‹" : "›");
                jump.Name = step < 0 ? "AgendaPrevious" : "AgendaNext";
                jump.CompactLabel = step < 0 ? "‹" : "›";
                jump.AccessibleName = step < 0 ? "Previous day" : "Next day";
                jump.Click += (_, __) => MoveDay(step);
                dayActions.Controls.Add(jump, step < 0 ? 1 : 2, 0);
            }
            planNote = new Label { Dock = DockStyle.Top, Name = "AgendaPriority", Height = 44, ForeColor = ForeColor,
                AutoEllipsis = true, UseMnemonic = false, Visible = false };
            side.Controls.Add(dayList);
            side.Controls.Add(dayEmpty);
            side.Controls.Add(briefing);
            side.Controls.Add(planNote);
            side.Controls.Add(dayActions);

            clock = new DataGridView {
                Name = "WeekGrid", AccessibleName = "Monday to Sunday hourly reminder calendar", Dock = DockStyle.Fill,
                BackgroundColor = BackColor, GridColor = contrast ? SystemColors.ControlDark : Paper.Edge,
                BorderStyle = BorderStyle.None, ReadOnly = true, RowHeadersVisible = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToOrderColumns = false,
                AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false,
                ColumnHeadersHeight = 38, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            };
            Paper.NativeDetail(clock);
            clock.Margin = Padding.Empty;
            clock.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            clock.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            clock.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            clock.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            clock.DefaultCellStyle.BackColor = surface;
            clock.DefaultCellStyle.ForeColor = ForeColor;
            clock.DefaultCellStyle.SelectionBackColor = contrast ? SystemColors.Highlight : Paper.Title;
            clock.DefaultCellStyle.SelectionForeColor = contrast ? SystemColors.HighlightText : Color.Black;
            clock.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            clock.ColumnHeadersDefaultCellStyle.BackColor = surface;
            clock.ColumnHeadersDefaultCellStyle.ForeColor = ForeColor;
            clock.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
            clock.RowTemplate.Height = 28;
            clock.Columns.Add("hour", "Time");
            clock.Columns[0].FillWeight = 57;
            clock.Columns[0].MinimumWidth = 45;
            clock.Columns[0].DefaultCellStyle.ForeColor = subdued;
            clock.Columns[0].DefaultCellStyle.BackColor = BackColor;
            for (int day = 0; day < 7; day++) clock.Columns.Add("day" + day, "");
            foreach (DataGridViewColumn column in clock.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            for (int hour = 0; hour < 24; hour++) clock.Rows.Add(hour.ToString("00", British) + ":00");
            clock.CellFormatting += (_, e) =>
            {
                if (e.ColumnIndex < 1 || e.RowIndex < 0 || clock.Columns[e.ColumnIndex].Width >= ScalePx(88)) return;
                var entries = clock.Rows[e.RowIndex].Cells[e.ColumnIndex].Tag as ScheduledItem[];
                if (entries == null || entries.Length == 0) return;
                // Keep the full title in the cell value, tooltip and selection pane.
                e.Value = entries.Length == 1 ? entries[0].DueUtc.ToLocalTime().ToString("HH:mm", British) : "× " + entries.Length;
                e.FormattingApplied = true;
            };
            clock.CurrentCellChanged += (_, __) => UpdateSelection();
            clock.SizeChanged += delegate {
                if (!clock.IsHandleCreated || !clock.Visible || clock.ClientSize.Height <= clock.ColumnHeadersHeight ||
                    displayedDay == DateTime.MinValue) return;
                FitColumns();
                RevealSelectedRow();
            };
            clock.CellDoubleClick += (_, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex > 0 && add.Enabled) AddReminder();
            };

            selection = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 4, 0, 0) };
            selection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            selection.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
            selection.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            selection.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            details = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, ForeColor = subdued, TextAlign = ContentAlignment.MiddleLeft };
            agenda = new ListBox { Dock = DockStyle.Fill, Name = "HourReminders", AccessibleName = "Reminders in the selected hour",
                BackColor = surface, ForeColor = ForeColor, BorderStyle = BorderStyle.None,
                IntegralHeight = false, HorizontalScrollbar = true };
            if (!contrast)
            {
                agenda.DrawMode = DrawMode.OwnerDrawFixed;
                agenda.DrawItem += DrawAgendaItem;
            }
            Paper.NativeDetail(agenda);
            exportReminder = Button("Save .ics…");
            ((DesktopButton)exportReminder).CompactLabel="Save";
            exportReminder.Name = "SaveReminderFile";
            exportReminder.AccessibleName = "Save the selected reminder as a calendar file (Ctrl+S)";
            exportReminder.Click += (_, __) => ExportSelectedReminder();
            agenda.SelectedIndexChanged += delegate {
                UpdateReminderActions();
                if (!loading) RefreshDay(SelectedHour());
            };
            selection.Controls.Add(details, 0, 0);
            selection.SetColumnSpan(details, 2);
            selection.Controls.Add(agenda, 0, 1);
            selection.Controls.Add(exportReminder, 1, 1);

            footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            feedback = new Label { Dock = DockStyle.Fill, ForeColor = subdued, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
            add = Button("Add reminder", true);
            cancelReminder = Button("Cancel reminder");
            ((DesktopButton)add).CompactLabel = "Add";
            ((DesktopButton)cancelReminder).CompactLabel = "Remove";
            var close = Button("Close");
            close.DialogResult = DialogResult.Cancel;
            add.Click += (_, __) => AddReminder();
            cancelReminder.Click += (_, __) => CancelSelectedReminder();
            footer.Controls.Add(feedback, 0, 0);
            footer.Controls.Add(add, 1, 0);
            footer.Controls.Add(cancelReminder, 2, 0);
            footer.Controls.Add(close, 3, 0);

            rows.Controls.Add(header, 0, 0);
            rows.Controls.Add(toolbar, 0, 1);
            body.Controls.Add(clock, 0, 0);
            body.Controls.Add(side, 1, 0);
            rows.Controls.Add(body, 0, 2);
            rows.Controls.Add(selection, 0, 3);
            rows.Controls.Add(footer, 0, 4);
            body.SizeChanged += delegate { FitCalendar(); };
            Controls.Add(rows);
            CancelButton = close;
            ResumeLayout(true);
            DpiChanged += delegate {
                if(IsHandleCreated)BeginInvoke(new Action(FitClock));
            };
            refresh.Tick += (_, __) => RefreshCalendar();
            RefreshCalendar();
        }

        // A rail links to a stored reminder. Choose it when the grid has its
        // final dimensions so normal startup cannot jump back to this hour.
        internal ScheduledItem InitialReminder {private get; set;}

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                Bounds = MainWindow.FitWindow(Bounds, Screen.FromControl(Owner ?? this).WorkingArea);
                FitClock();
                // A late-evening launch shouldn't scroll tomorrow's morning reminder out of view.
                var focus = InitialReminder ?? (upcoming != null && upcoming.DueUtc.ToLocalTime().Date < week.AddDays(7) ? upcoming : null);
                if (focus == null) SelectCurrentHour();
                else RevealReminder(focus);
                bool hasDayEvents = reminders.Any(r => r.DueUtc.ToLocalTime().Date == SelectedHour().Date);
                ShowPage(body.ClientSize.Width >= ScalePx(860) && hasDayEvents ? Page.Agenda : Page.Week);
                refresh.Start();
            }));
        }

        private void FitClock()
        {
            if(IsDisposed || Disposing || !IsHandleCreated)return;
            // FillWeight alone lets the grid elide the minutes when reduced
            // to its minimum after crossing to a higher-density monitor.
            int timeWidth=TextRenderer.MeasureText("00:00",clock.Font).Width+6;
            clock.Columns[0].MinimumWidth=Math.Max(45,timeWidth);
            clock.ColumnHeadersHeight = Math.Max(38, clock.Font.Height * 2 + 10);
            foreach (DataGridViewRow row in clock.Rows) row.Height = Math.Max(28, clock.Font.Height + 8);
            agenda.ItemHeight = agenda.Font.Height + 6;
            if (!SystemInformation.HighContrast) dayList.ItemHeight = 2 * dayList.Font.Height + ScalePx(14);
            FitCalendar();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MainWindow.ApplyDarkFrame(Handle);
        }

        private int ScalePx(int size) { return (size * DeviceDpi + 48) / 96; }

        private void FitCalendar()
        {
            if (fitting || IsDisposed || body.ClientSize.Width < 1) return;
            fitting = true;
            rows.SuspendLayout();
            body.SuspendLayout();
            toolbar.SuspendLayout();
            footer.SuspendLayout();
            try
            {
                bool small = body.ClientSize.Width < ScalePx(660);
                var widths = small ? new[] { 72, 84, 0, 68, 84, 88 } : new[] { 140, 116, 0, 78, 94, 94 };
                for (int i = 0; i < widths.Length; ++i)
                    if (widths[i] > 0) toolbar.ColumnStyles[i].Width = ScalePx(widths[i]);
                footer.ColumnStyles[1].Width = ScalePx(small ? 74 : 150);
                footer.ColumnStyles[2].Width = ScalePx(small ? 88 : 165);
                footer.ColumnStyles[3].Width = ScalePx(72);
                bool split = body.ClientSize.Width >= ScalePx(860);
                bool showSide = page != Page.Week;
                bool reading = !split && page == Page.Briefing;
                selection.Visible = !reading;
                rows.RowStyles[3].Height = reading ? 0 : ScalePx(76);
                add.Visible = cancelReminder.Visible = !reading;
                feedback.Visible = !reading;
                int width = !showSide ? 0 : split ? Math.Min(ScalePx(364),body.ClientSize.Width / 3) : body.ClientSize.Width;
                body.ColumnStyles[1].Width = width;
                side.Margin = new Padding(split ? ScalePx(12) : 0,0,0,0);
                bool shortView = body.ClientSize.Height < ScalePx(156);
                side.Padding = new Padding(ScalePx(shortView ? 3 : 12));
                planNote.Height = ScalePx(shortView ? 21 : 44);
                for (int col=1;col<=2;++col)
                {
                    dayActions.ColumnStyles[col].Width = page == Page.Agenda ? ScalePx(35) : 0;
                    dayActions.Controls[col].Visible = page == Page.Agenda;
                }
                side.Visible = showSide;
                clock.Visible = !showSide || split;
            }
            finally
            {
                footer.ResumeLayout(true);
                toolbar.ResumeLayout(true);
                body.ResumeLayout(true);
                rows.ResumeLayout(true);
                fitting = false;
            }
        }

        private void FitColumns()
        {
            if (displayedDay == DateTime.MinValue) return;
            bool compact = clock.ClientSize.Width < ScalePx(640);
            for (int i=0; i<7; i++)
            {
                var date = displayedWeek.AddDays(i);
                var column = clock.Columns[i+1];
                string title = compact ?
                    (date == displayedDay ? "Today" : date.ToString("ddd", British)) + "\n" + date.Day :
                    date.ToString("ddd d", British) + (date == displayedDay ? "\nToday" : "");
                if (column.HeaderText != title) column.HeaderText = title;
            }
        }

        private void RevealSelectedRow(bool centre = false)
        {
            var cell = clock.CurrentCell;
            if (!clock.Visible || cell == null || !clock.IsHandleCreated || loading) return;
            int space = clock.ClientSize.Height - clock.ColumnHeadersHeight;
            if (space < cell.OwningRow.Height) return;
            // A single exposed pixel makes DataGridViewCell.Displayed true. Keep
            // the entire selection visible even in a two-row laptop viewport.
            int visible = space / cell.OwningRow.Height;
            var area = clock.GetCellDisplayRectangle(cell.ColumnIndex, cell.RowIndex, true);
            if (!centre && cell.Displayed && area.Height >= cell.OwningRow.Height) return;
            int before = Math.Min(2, visible / 2);
            clock.FirstDisplayedScrollingRowIndex = Math.Max(0, cell.RowIndex - before);
        }

        private void ShowPage(Page view)
        {
            page = view;
            foreach (var button in new[] { weekButton,dayButton,briefButton })
            {
                bool selected = button == (page == Page.Week ? weekButton : page == Page.Agenda ? dayButton : briefButton);
                PanelStyle.Action(button,selected);
                string shortcut = button == weekButton ? "Ctrl+1" : button == dayButton ? "Ctrl+2" : "Ctrl+3";
                button.AccessibleDescription = (selected ? "Selected · " : "") + shortcut;
                button.Invalidate();
            }
            FitCalendar();
            RefreshCalendar();
            if (page == Page.Week) { RevealSelectedRow(); clock.Focus(); }
        }

        private void RefreshBriefing()
        {
            sideTitle.Text = "Today’s briefing";
            dayList.Visible = dayEmpty.Visible = planNote.Visible = false;
            briefing.Visible = true;
            string text = "Calendar unavailable. Try again shortly.";
            if (scheduleAvailable)
            {
                try { text = DailyBriefing.CalendarPreview(store, reminders, DateTime.Now, BriefingStyle); }
                catch (Exception error) { if (!Program.IsStorageError(error)) throw; }
            }
            // Keep scroll and text selection through an unchanged refresh.
            if (briefing.Text != text) briefing.Text = text;
        }

        private void MoveDay(int step)
        {
            DateTime hour = SelectedHour();
            if (hour == DateTime.MinValue) return;
            DateTime target = hour.Date.AddDays(step);
            int offset = (ReminderTime.Monday(target) - ReminderTime.Monday(DateTime.Today)).Days / 7;
            if (offset < -52 || offset > 52) return;
            weekOffset = offset;
            RefreshCalendar();
            var first = reminders.FirstOrDefault(r => r.DueUtc.ToLocalTime().Date == target);
            int nextHour = first == null ? (target == DateTime.Today ? DateTime.Now.Hour : 9) : first.DueUtc.ToLocalTime().Hour;
            clock.CurrentCell = clock.Rows[nextHour].Cells[(target-week).Days+1];
            if (clock.Visible) RevealSelectedRow();
        }

        private void RefreshDay(DateTime hour)
        {
            if (page != Page.Agenda) return;
            briefing.Visible = false;
            bool valid = scheduleAvailable && hour != DateTime.MinValue;
            sideTitle.Text = valid ? hour.ToString("ddd d MMM", British) : "Agenda";
            string priority = valid && agendaPlan != null ? agendaPlan.PriorityOn(hour.Date) : "";
            planNote.Visible = priority.Length > 0;
            planNote.Text = "Priority  ·  " + priority;
            var entries = valid ? reminders.Where(r => r.DueUtc.ToLocalTime().Date == hour.Date).ToArray() :
                new ScheduledItem[0];
            dayEmpty.Visible = entries.Length == 0;
            dayEmpty.Text = !scheduleAvailable ? "Calendar unavailable." : !valid ? "Choose an hour in Week." :
                "Nothing scheduled. Choose Add to set a reminder or Planner to find a free slot.";
            dayList.Visible = entries.Length > 0;
            var selected = agenda.SelectedItem as AgendaItem;
            int index = selected == null ? -1 : Array.FindIndex(entries, e => e.Id == selected.Reminder.Id);
            loading = true;
            dayList.BeginUpdate();
            try
            {
                if (dayList.Items.Count != entries.Length ||
                    !dayList.Items.Cast<AgendaItem>().Select(a => a.Reminder).Zip(entries, SameReminder).All(same => same))
                {
                    dayList.Items.Clear();
                    foreach (var item in entries) dayList.Items.Add(new AgendaItem(item));
                }
                if (dayList.SelectedIndex != index) dayList.SelectedIndex = index;
            }
            finally { dayList.EndUpdate(); loading = false; }
        }

        private void SelectDayReminder(bool reveal)
        {
            var choice = dayList.SelectedItem as AgendaItem;
            if (loading || choice == null || page != Page.Agenda) return;
            var target = choice.Reminder.DueUtc.ToLocalTime();
            int day = (target.Date-week).Days;
            if (day < 0 || day > 6) return;
            clock.CurrentCell = clock.Rows[target.Hour].Cells[day+1];
            for (int i=0; i<agenda.Items.Count; i++)
                if (((AgendaItem)agenda.Items[i]).Reminder.Id == choice.Reminder.Id) { agenda.SelectedIndex=i; break; }
            RefreshDay(target);
            if (reveal) ShowPage(Page.Week);
        }

        private void DrawDayItem(object sender, DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected ? Glass.Mix(surface,Paper.Title,33) : surface))
                e.Graphics.FillRectangle(fill,e.Bounds);
            if (e.Index < 0 || e.Index >= dayList.Items.Count) return;
            var item = ((AgendaItem)dayList.Items[e.Index]).Reminder;
            var rect = Rectangle.Inflate(e.Bounds,-ScalePx(8),-ScalePx(4));
            rect.Height /= 2;
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics,item.DueUtc.ToLocalTime().ToString("HH:mm",British),
                dayList.Font,rect,Paper.Title,flags);
            rect.Y += rect.Height;
            TextRenderer.DrawText(e.Graphics,item.Message,dayList.Font,rect,ForeColor,flags);
            e.DrawFocusRectangle();
        }

        private void DrawAgendaItem(object sender, DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var background = new SolidBrush(selected ? Paper.Edge : surface))
                e.Graphics.FillRectangle(background, e.Bounds);
            if (e.Index >= 0 && e.Index < agenda.Items.Count)
            {
                var bounds = Rectangle.Inflate(e.Bounds, -5, 0);
                TextRenderer.DrawText(e.Graphics, agenda.Items[e.Index].ToString(), agenda.Font, bounds,
                    selected ? Paper.Ink : ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
            e.DrawFocusRectangle();
        }

        private DesktopButton Button(string label, bool primary = false)
        {
            bool accent = primary && !SystemInformation.HighContrast;
            var result = new DesktopButton(surface, subdued, Paper.Edge) {
                Text = label, Dock = DockStyle.Fill, BackColor = accent ? Paper.Ink : surface,
                ForeColor = accent ? Paper.Ground : ForeColor, GradientFill = accent,
                FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, Margin = new Padding(3, 4, 0, 4)
            };
            result.FlatAppearance.BorderColor = Paper.Edge;
            result.FlatAppearance.MouseOverBackColor = Paper.Edge;
            PanelStyle.Action(result,primary);
            return result;
        }

        private void SelectCurrentHour()
        {
            DateTime now = DateTime.Now;
            if (now.Date != displayedDay) RefreshCalendar();
            int day = (now.Date - week).Days;
            clock.CurrentCell = clock.Rows[now.Hour].Cells[day + 1];
            RevealSelectedRow(true);
            clock.Focus();
        }

        private void NavigateToWeek(int offset)
        {
            if (!clock.Visible) ShowPage(Page.Week);
            weekOffset = Math.Max(-52, Math.Min(52, offset));
            RefreshCalendar();
            if (weekOffset == 0)
                SelectCurrentHour();
            else
            {
                var first = reminders.Select(item=>item.DueUtc.ToLocalTime())
                    .FirstOrDefault(time=>time.Date>=week && time.Date<week.AddDays(7));
                clock.CurrentCell = first == DateTime.MinValue ? clock.Rows[9].Cells[1] :
                    clock.Rows[first.Hour].Cells[(first.Date-week).Days+1];
                RevealSelectedRow(true);
                clock.Focus();
            }
        }

        internal void SelectNextReminder()
        {
            ShowPage(Page.Week);
            if (upcoming != null) RevealReminder(upcoming);
        }

        private void RevealReminder(ScheduledItem reminder)
        {
            var target = reminder.DueUtc.ToLocalTime();
            weekOffset = (ReminderTime.Monday(target.Date) - ReminderTime.Monday(DateTime.Today)).Days / 7;
            RefreshCalendar();
            clock.CurrentCell = clock.Rows[target.Hour].Cells[(target.Date - week).Days + 1];
            RevealSelectedRow(true);
            for(int i=0;i<agenda.Items.Count;i++)
                if(((AgendaItem)agenda.Items[i]).Reminder.Id==reminder.Id){agenda.SelectedIndex=i;break;}
            clock.Focus();
        }

        private void RefreshCalendar()
        {
            var today = DateTime.Today;
            week = ReminderTime.Monday(today).AddDays(7 * weekOffset);
            scheduleAvailable = false;
            var items = new List<ScheduledItem>();
            try
            {
                items.AddRange(store.ListScheduled().Where(item => !item.Timer));
                scheduleAvailable = true;
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
            }

            if (page == Page.Agenda)
            {
                try { agendaPlan = store.ReadBriefing(); }
                catch (Exception error) { if (!Program.IsStorageError(error)) throw; agendaPlan = null; }
            }
            reminders = items.OrderBy(item => item.DueUtc).ToArray();
            var slots = reminders.ToLookup(item =>
            {
                DateTime local = item.DueUtc.ToLocalTime();
                return (local.Date - week).Days * 24 + local.Hour;
            });
            int count = items.Count(item =>
            {
                DateTime local = item.DueUtc.ToLocalTime();
                return local.Date >= week && local.Date < week.AddDays(7);
            });
            string range = week.ToString("d MMM", British) + " – " + week.AddDays(6).ToString("d MMM yyyy", British);
            var now = DateTime.UtcNow;
            upcoming = reminders.FirstOrDefault(item => item.DueUtc >= now);
            nextReminder.Enabled = upcoming != null;
            summary.Text = range + "   ·   " + (!scheduleAvailable ? "Reminders unavailable" :
                count == 0 ? "No reminders" : count == 1 ? "1 reminder" : count + " reminders");

            loading = true;
            try
            {
                bool contrast = SystemInformation.HighContrast;
                for (int day = 0; day < 7; day++)
                {
                    if (today != displayedDay || week != displayedWeek)
                    {
                        var date = week.AddDays(day);
                        var column = clock.Columns[day + 1];
                        column.HeaderCell.Style.BackColor = contrast ? SystemColors.Window : date == today ?
                            Paper.Title : date < today ? PanelStyle.Canvas : PanelStyle.Field;
                        column.HeaderCell.Style.ForeColor = contrast ? SystemColors.WindowText : date == today ? Color.Black : date < today ? subdued : Paper.Ink;
                        column.DefaultCellStyle.BackColor = contrast ? SystemColors.Window : date == today ?
                            Glass.Mix(surface,Paper.Title,25) : date < today ? PanelStyle.Canvas : PanelStyle.Field;
                    }
                    for (int hour = 0; hour < 24; hour++)
                    {
                        var cell = clock.Rows[hour].Cells[day + 1];
                        var entries = slots[day * 24 + hour].ToArray();
                        if (entries.Length == 0 && cell.Tag == null) continue;
                        var previous = cell.Tag as ScheduledItem[];
                        if (previous != null && previous.Length == entries.Length &&
                            previous.Zip(entries, SameReminder).All(equal => equal)) continue;
                        cell.Tag = entries.Length == 0 ? null : entries;
                        var text = entries.Length == 0 ? null :
                            entries.Length == 1 ? EntryLabel(entries[0]) : entries.Length + " reminders";
                        if (!Equals(cell.Value, text))
                        {
                            cell.Value = text;
                            cell.ToolTipText = text ?? "";
                            if (!contrast) cell.Style.ForeColor = text == null ? ForeColor : Paper.Title;
                        }
                    }
                }
                displayedDay = today;
                displayedWeek = week;
                FitColumns();
            }
            finally { loading = false; }
            UpdateSelection();
            if (page == Page.Briefing) RefreshBriefing();
        }

        private DateTime SelectedHour()
        {
            var cell = clock.CurrentCell;
            return cell == null || cell.ColumnIndex < 1 ? DateTime.MinValue : week.AddDays(cell.ColumnIndex - 1).AddHours(cell.RowIndex);
        }

        private void UpdateSelection()
        {
            if (loading) return;
            var hour = SelectedHour();
            var entries = clock.CurrentCell == null ? null : clock.CurrentCell.Tag as ScheduledItem[];
            if (!ReferenceEquals(shownEntries, entries))
            {
                var selected = agenda.SelectedItem as AgendaItem;
                long? selectedId = selected == null ? (long?)null : selected.Reminder.Id;
                loading = true;
                agenda.BeginUpdate();
                try
                {
                    agenda.Items.Clear();
                    if (entries != null)
                    {
                        foreach (var item in entries) agenda.Items.Add(new AgendaItem(item));
                        agenda.HorizontalExtent = agenda.Items.Cast<AgendaItem>()
                            .Max(item => TextRenderer.MeasureText(item.ToString(), agenda.Font).Width + 10);
                        int index = Array.FindIndex(entries, item => item.Id == selectedId);
                        agenda.SelectedIndex = index >= 0 ? index : 0;
                    }
                    else agenda.HorizontalExtent = 0;
                    shownEntries = entries;
                }
                finally { agenda.EndUpdate(); loading = false; }
            }
            DateTime earliest = EarliestReminderTime(DateTime.Now);
            add.Enabled = !submitting && scheduleAvailable && hour != DateTime.MinValue && hour.Date >= earliest.Date;
            details.Text = !scheduleAvailable ? "Reminders could not be loaded." :
                hour == DateTime.MinValue ? "Select an hour to see its reminders." :
                hour.ToString("dddd d MMM · HH:mm", British) + (entries == null ? "   ·   No reminders" : "");
            UpdateReminderActions();
            RefreshDay(hour);
        }

        private void UpdateReminderActions()
        {
            var item = agenda.SelectedItem as AgendaItem;
            cancelReminder.Enabled = !submitting && scheduleAvailable && item != null;
            exportReminder.Enabled = cancelReminder.Enabled && item.Reminder.DueUtc > DateTime.UtcNow;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.D1)) { ShowPage(Page.Week); return true; }
            if (keyData == (Keys.Control | Keys.D2)) { ShowPage(Page.Agenda); return true; }
            if (keyData == (Keys.Control | Keys.D3)) { ShowPage(Page.Briefing); return true; }
            if (keyData != (Keys.Control | Keys.S)) return base.ProcessCmdKey(ref msg, keyData);
            if (exportReminder.Visible && exportReminder.Enabled) ExportSelectedReminder();
            else if (page != Page.Briefing) feedback.Text = "Select a future reminder to export.";
            return true;
        }

        private void ExportSelectedReminder()
        {
            var selected = agenda.SelectedItem as AgendaItem;
            if (selected == null || !exportReminder.Enabled) return;
            using (var picker = new SaveFileDialog { Title = "Save one reminder to a new local calendar file",
                Filter = "Calendar file (*.ics)|*.ics", DefaultExt = "ics", AddExtension = true,
                FileName = RoninIdentity.Display + "-reminder.ics", RestoreDirectory = true, OverwritePrompt = false })
            {
                try
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    feedback.Text = ReminderCalendarFile.Save(store, selected.Reminder, picker.FileName)
                        ? "Saved one reminder." : "Reminder changed or expired. Select it again.";
                }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error)) throw;
                    feedback.Text = "Choose a new .ics file in a local folder.";
                }
            }
        }

        internal static DateTime EarliestReminderTime(DateTime now)
        {
            return now.AddTicks(TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute);
        }

        private void AddReminder()
        {
            DateTime hour = SelectedHour();
            DateTime earliest = EarliestReminderTime(DateTime.Now);
            if (hour == DateTime.MinValue || hour.Date < earliest.Date)
            {
                UpdateSelection();
                return;
            }
            using (var dialog = new Form { Text = "Add reminder", Font = new Font("Segoe UI",9.5f), ClientSize = new Size(440, 238),
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, BackColor = BackColor, ForeColor = ForeColor,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
            {
                var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(12) };
                dialog.SuspendLayout();
                dialog.AutoScaleDimensions = new SizeF(96f,96f);
                dialog.AutoScaleMode = AutoScaleMode.Dpi;
                WindowEntrance.Prepare(dialog);
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                foreach (int height in new[] { 25, 36, 25, 36, 40, 50 }) fields.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
                fields.Controls.Add(new Label { Text = "Date and time  ·  local", Dock = DockStyle.Fill }, 0, 0);
                var dateTime = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
                dateTime.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                dateTime.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
                var date = new DateTimePicker { Dock = DockStyle.Top, Format = DateTimePickerFormat.Custom, CustomFormat = "ddd, d MMM yyyy",
                    MinDate = DateTime.Today, Value = hour.Date, Name = "ReminderDate", AccessibleName = "Reminder date" };
                var time = new DateTimePicker { Dock = DockStyle.Top, Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm",
                    ShowUpDown = true, Value = hour > earliest ? hour : earliest, AccessibleName = "Reminder time" };
                dateTime.Controls.Add(date, 0, 0);
                dateTime.Controls.Add(time, 1, 0);
                fields.Controls.Add(dateTime, 0, 1);
                fields.Controls.Add(new Label { Text = "What should " + RoninIdentity.Spoken + " remind you to do?", Dock = DockStyle.Fill }, 0, 2);
                var subject = new TextBox { Dock = DockStyle.Top, MaxLength = 150, Name = "ReminderSubject", AccessibleName = "Reminder text",
                    BackColor = surface, ForeColor = ForeColor };
                fields.Controls.Add(subject, 0, 3);
                var notice = new Label { Name = "ReminderValidation", Dock = DockStyle.Fill, AutoEllipsis = true, ForeColor = subdued };
                EventHandler revised = (_, __) => notice.Text = "";
                subject.TextChanged += revised;
                date.ValueChanged += revised;
                time.ValueChanged += revised;
                fields.Controls.Add(notice, 0, 4);
                var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
                actions.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
                var save = Button("Save reminder", true);
                save.CompactLabel = "Save";
                var dismiss = Button("Back");
                dismiss.DialogResult = DialogResult.Cancel;
                save.Click += async (_, __) =>
                {
                    var chosen = DateTime.SpecifyKind(date.Value.Date, DateTimeKind.Unspecified).AddHours(time.Value.Hour).AddMinutes(time.Value.Minute);
                    if (string.IsNullOrWhiteSpace(subject.Text))
                    {
                        notice.Text = "Enter a reminder first.";
                        subject.Focus();
                        return;
                    }
                    if (chosen <= DateTime.Now || TimeZoneInfo.Local.IsInvalidTime(chosen) || TimeZoneInfo.Local.IsAmbiguousTime(chosen))
                    {
                        notice.Text = "Choose a future time that exists once on this day.";
                        time.Focus();
                        return;
                    }
                    string command = "Set a reminder for " + chosen.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " at " +
                        chosen.ToString("HH:mm", British) + " to " + subject.Text.Trim();
                    var existing = new HashSet<long>(reminders.Select(item => item.Id));
                    save.Enabled = dismiss.Enabled = date.Enabled = time.Enabled = subject.Enabled = false;
                    var result = await RunReminderCommand(command);
                    if (dialog.IsDisposed) return;
                    save.Enabled = dismiss.Enabled = date.Enabled = time.Enabled = subject.Enabled = true;
                    if (result != null && result.State == TurnState.Complete)
                    {
                        // Never leave the old selection active on a shared start time.
                        // A subsequent export or removal must apply to the newly created reminder.
                        var added = reminders.LastOrDefault(item => !existing.Contains(item.Id) &&
                            item.DueUtc.ToLocalTime() == chosen && String.Equals(item.Message.Trim().TrimEnd('.'),
                            subject.Text.Trim().TrimEnd('.'), StringComparison.OrdinalIgnoreCase));
                        if (added != null)
                        {
                            if (!clock.Visible && page != Page.Agenda) ShowPage(Page.Week);
                            RevealReminder(added);
                        }
                        else feedback.Text = "Saved. Refresh the calendar to check this entry.";
                        dialog.DialogResult = DialogResult.OK;
                    }
                    else
                        notice.Text = result == null ? RoninIdentity.Spoken + " is busy. Try again." : result.Message;
                };
                actions.Controls.Add(save, 1, 0);
                actions.Controls.Add(dismiss, 2, 0);
                fields.Controls.Add(actions, 0, 5);
                dialog.Controls.Add(fields);
                dialog.ResumeLayout(true);
                dialog.AcceptButton = save;
                dialog.CancelButton = dismiss;
                dialog.HandleCreated += (_, __) => MainWindow.ApplyDarkFrame(dialog.Handle);
                dialog.ActiveControl = subject;
                dialog.ShowDialog(this);
            }
        }

        private async void CancelSelectedReminder()
        {
            var selected = agenda.SelectedItem as AgendaItem;
            if (selected == null) return;
            if (!SanityCheck.Confirm(this,"Remove reminder", selected + "\r\nThis alert will no longer go off.",
                "Cancel and move it to a different time if you still need it.")) return;
            await RunReminderCommand("Cancel reminder " + selected.Reminder.Id.ToString(CultureInfo.InvariantCulture));
        }

        private async Task<TurnResult> RunReminderCommand(string command)
        {
            if (submitting || submit == null) return null;
            submitting = true;
            UpdateSelection();
            try
            {
                var result = await submit(command);
                if (!IsDisposed)
                    feedback.Text = result == null ? RoninIdentity.Spoken + " is busy. Try again." :
                        result.State == TurnState.Complete ? (command.StartsWith("Cancel", StringComparison.Ordinal) ?
                            "Reminder cancelled" : "Reminder saved") : result.Message;
                return result;
            }
            finally
            {
                submitting = false;
                if (!IsDisposed) RefreshCalendar();
            }
        }

        private static string EntryLabel(ScheduledItem item)
        {
            return item.DueUtc.ToLocalTime().ToString("HH:mm", British) + "  " + item.Message;
        }

        private static bool SameReminder(ScheduledItem first, ScheduledItem second)
        {
            return first.Id == second.Id && first.DueUtc == second.DueUtc && first.Message == second.Message;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) refresh.Dispose();
            base.Dispose(disposing);
        }

        private sealed class AgendaItem
        {
            internal readonly ScheduledItem Reminder;
            internal AgendaItem(ScheduledItem item) { Reminder = item; }
            public override string ToString() { return EntryLabel(Reminder); }
        }
    }
}
