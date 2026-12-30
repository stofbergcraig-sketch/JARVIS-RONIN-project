using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Storage;

namespace Hermes.Desktop
{
    // Schedule rows carry a start time only. The planner makes its time reservation
    // explicit, never changes the underlying calendar and excludes countdown timers.
    internal sealed class DaySlot
    {
        internal DateTime Start, End;
        internal string Reminder;
        internal bool Gap { get { return Reminder == null; } }
        internal string Range { get { return Start.ToString("HH:mm") + " – " + End.ToString("HH:mm"); } }
        public override string ToString()
        {
            return Gap ? Range + "    Possible gap" : Start.ToString("HH:mm") + "    " + Reminder;
        }

        internal static DaySlot[] Plan(IEnumerable<ScheduledItem> items, DateTime day, TimeZoneInfo zone, int reserve)
        {
            if (reserve < 1 || reserve > 480) throw new ArgumentOutOfRangeException("reserve");
            var start = DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified);
            var finish = start.AddDays(1);
            var cursor = start.AddHours(8);
            var until = start.AddHours(22);
            var slots = new List<DaySlot>();
            foreach (var item in items.Where(row => !row.Timer).OrderBy(row => row.DueUtc))
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(item.DueUtc, zone);
                if (local < start || local >= finish) continue;
                local = start.AddMinutes(Math.Floor(local.TimeOfDay.TotalMinutes));
                if (local > cursor && cursor < until)
                    slots.Add(new DaySlot { Start = cursor, End = local < until ? local : until });
                var end = local.AddMinutes(reserve);
                slots.Add(new DaySlot { Start = local, End = end < finish ? end : finish, Reminder = item.Message });
                if (cursor < end) cursor = end;
            }
            if (cursor < until) slots.Add(new DaySlot { Start = cursor, End = until });
            return slots.ToArray();
        }

        internal static DaySlot Workout(IEnumerable<DaySlot> slots, DateTime desired, DateTime now, int minutes, TimeZoneInfo zone)
        {
            if (minutes < 1 || minutes > 240) return null;
            var options = new List<DaySlot>();
            foreach (var slot in slots.Where(row => row.Gap))
            {
                var earliest = slot.Start < now ? now.Date.AddMinutes(Math.Ceiling(now.TimeOfDay.TotalMinutes)) : slot.Start;
                var latest = slot.End.AddMinutes(-minutes);
                if (earliest > latest) continue;
                var candidate = desired < earliest ? earliest : desired > latest ? latest : desired;
                var end = candidate.AddMinutes(minutes);
                if (zone.IsInvalidTime(candidate) || zone.IsInvalidTime(end) || zone.IsAmbiguousTime(candidate) ||
                    zone.IsAmbiguousTime(end) || zone.GetUtcOffset(candidate) != zone.GetUtcOffset(end)) continue;
                options.Add(new DaySlot { Start = candidate, End = end });
            }
            return options.OrderBy(row => (row.Start - desired).Duration()).ThenByDescending(row => row.Start).FirstOrDefault();
        }
    }

    internal sealed class DayDial : Control
    {
        internal DaySlot[] Slots = new DaySlot[0];
        internal DaySlot Selected;
        internal Action<int> SelectIndex;

        internal DayDial()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            AccessibleName = "24 hour clock. Select a time in the agenda for details.";
            AccessibleRole = AccessibleRole.Graphic;
            TabStop = false;
            Dock = DockStyle.Fill;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var x = e.X - Width / 2;
            var y = e.Y - Height / 2;
            var radius = Math.Min(Width, Height) * .38;
            if (e.Button != MouseButtons.Left || x*x + y*y < radius*radius*.32 || SelectIndex == null) return;
            double minute = ((Math.Atan2(x, -y) / (Math.PI * 2) + 1) % 1) * 1440;
            int index = Array.FindIndex(Slots, row => !row.Gap && Math.Abs(row.Start.TimeOfDay.TotalMinutes - minute) < 9);
            if (index < 0) index = Array.FindIndex(Slots, row => minute >= row.Start.TimeOfDay.TotalMinutes &&
                minute < row.Start.TimeOfDay.TotalMinutes + (row.End - row.Start).TotalMinutes);
            if (index >= 0) SelectIndex(index);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float r = Math.Min(Width, Height) * .38f;
            if (r < 40) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = Width / 2f, y = Height / 2f;
            bool hc = SystemInformation.HighContrast;
            var accent = hc ? SystemColors.Highlight : Paper.Ink;
            var line = hc ? ForeColor : Paper.Shade(100);
            using (var edge = new Pen(line, Math.Max(1, r / 55)))
            using (var marker = new SolidBrush(accent))
            {
                g.DrawEllipse(edge, x-r, y-r, r*2, r*2);
                for (int hour = 0; hour < 24; hour++)
                {
                    double angle = hour * Math.PI / 12;
                    float dx = (float)Math.Sin(angle), dy = -(float)Math.Cos(angle);
                    g.DrawLine(edge, x + r*dx, y + r*dy, x + r*1.04f*dx, y + r*1.04f*dy);
                    if (hour % (r > Font.Height * 4 ? 3 : 6) == 0)
                    {
                        float offset = r * 1.06f + Font.Height * .65f;
                        LabelAt(g, hour.ToString("00"), x+offset*dx, y+offset*dy);
                    }
                }
                foreach (var slot in Slots)
                {
                    float begin = (float)slot.Start.TimeOfDay.TotalMinutes / 4;
                    float length = (float)(slot.End - slot.Start).TotalMinutes / 4;
                    float ring = r * (slot.Gap ? .82f : .94f);
                    using (var arc = new Pen(slot.Gap ? line : accent, r * (slot == Selected ? .105f : .048f)))
                        CoreGraphic.DrawRingArc(g,arc,ring,begin-90,length,x,y);
                    if (!slot.Gap)
                    {
                        double angle = begin*Math.PI/180;
                        g.FillEllipse(marker, x+ring*(float)Math.Sin(angle)-4, y-ring*(float)Math.Cos(angle)-4, 8, 8);
                    }
                }
            }
            if (Selected != null)
            {
                string label = Selected.Gap ? "Possible gap" : "Reminder";
                string time = Selected.Gap ? Selected.Range : Selected.Start.ToString("HH:mm");
                float inside = r * 1.32f;
                if (TextRenderer.MeasureText(g, time, Font).Width > inside) time = Selected.Start.ToString("HH:mm");
                if (TextRenderer.MeasureText(g, label, Font).Width > inside) label = Selected.Gap ? "Gap" : "Start";
                if (r < Font.Height * 2.5f) LabelAt(g, time, x, y);
                else
                {
                    LabelAt(g, label, x, y - Font.Height * .65f);
                    LabelAt(g, time, x, y + Font.Height * .65f);
                }
            }
        }

        private void LabelAt(Graphics graphics, string text, float x, float y)
        {
            var size = TextRenderer.MeasureText(graphics, text, Font);
            // Keep the midnight and midday numbers inside the dial's own viewport.
            int left = Math.Max(0,Math.Min(Width-size.Width,(int)x-size.Width/2));
            int top = Math.Max(0,Math.Min(Height-size.Height,(int)y-size.Height/2));
            TextRenderer.DrawText(graphics, text, Font, new Point(left,top), ForeColor);
        }
    }

    internal sealed class DayPlanner : Form
    {
        private readonly SettingsStore store;
        private readonly DayDial dial = new DayDial();
        private readonly DateTimePicker day = new DateTimePicker { Format = DateTimePickerFormat.Long, AccessibleName = "Planning date" };
        private readonly DateTimePicker desired = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "HH:mm",
            ShowUpDown = true, Value = DateTime.Today.AddHours(17), AccessibleName = "Preferred activity time" };
        private readonly NumericUpDown reserve = new NumericUpDown { Minimum = 1, Maximum = 480, Increment = 15, Value = 60, AccessibleName = "Minutes reserved per reminder" };
        private readonly NumericUpDown duration = new NumericUpDown { Minimum = 5, Maximum = 240, Increment = 5, Value = 45, AccessibleName = "Activity length in minutes" };
        private readonly ListBox agenda = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false, AccessibleName = "Reminders and possible gaps" };
        private readonly ComboBox activity = new SettingsChoice { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Choose an activity" };
        private readonly Label note = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        private readonly Label result = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Timer refresh = new Timer { Interval = 30000 };
        private readonly TextBox priority = new TextBox { Dock = DockStyle.Top, MaxLength = 140,
            Name = "PlannerPriority", AccessibleName = "Priority for the selected day" };
        private readonly Dictionary<DateTime,string> drafts = new Dictionary<DateTime,string>();

        internal DayPlanner(SettingsStore store, DateTime selected)
        {
            this.store = store;
            SuspendLayout();
            PlannerStyle.Window(this, "Daily planner", new Size(820, 580), new Size(620, 480));
            var panel = new TableLayoutPanel { ColumnCount = 1, RowCount = 7, Dock = DockStyle.Fill, Padding = new Padding(14) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach (int h in new[] { 42, 40, 0, 36, 43, 44, 46 }) panel.RowStyles.Add(h == 0 ?
                new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, h));
            // The last assumption label can wrap to two lines on a laptop.
            panel.RowStyles[4].SizeType=SizeType.AutoSize;
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            day.Value = selected;
            day.Dock = DockStyle.Top;
            header.Controls.Add(day);
            header.Controls.Add(PlannerStyle.Button("Today", () => { day.Value = DateTime.Today; Reload(); }));
            header.Controls.Add(PlannerStyle.Button("Tomorrow", () => { day.Value = DateTime.Today.AddDays(1); Reload(); }));
            var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            center.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            PlannerStyle.Field(agenda);
            HermesTheme.StyleChoice(activity);
            center.Controls.Add(dial, 0, 0);
            center.Controls.Add(agenda, 1, 0);
            var assumption = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            assumption.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            assumption.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            assumption.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            PlannerStyle.Field(reserve);
            PlannerStyle.Field(duration);
            SettingsSheet.Detail(reserve);
            SettingsSheet.Detail(duration);
            reserve.Width = 66;
            assumption.Controls.Add(PlannerStyle.Text("Gaps from 08:00 to 22:00 assume"));
            assumption.Controls.Add(reserve);
            var checkEnd=PlannerStyle.Text("minutes per reminder. Check actual end times.");
            checkEnd.Name="AssumedDuration";
            assumption.Controls.Add(checkEnd);
            var workout = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            activity.Items.AddRange(new object[] { "Workout", "Walk", "Run", "Swim", "Cycle", "Stretch" });
            activity.SelectedIndex = 0;
            activity.Width = 105;
            desired.Width = 76;
            duration.Width = 65;
            workout.Controls.Add(activity);
            workout.Controls.Add(PlannerStyle.Text("at"));
            workout.Controls.Add(desired);
            workout.Controls.Add(PlannerStyle.Text("for"));
            workout.Controls.Add(duration);
            workout.Controls.Add(PlannerStyle.Text("minutes"));
            workout.Controls.Add(PlannerStyle.Button("Find time", Suggest));
            var close = PlannerStyle.Button("Close", Close);
            workout.Controls.Add(close);
            CancelButton = close;
            panel.Controls.Add(header,0,0);
            var plan = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            plan.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            plan.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            plan.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            PlannerStyle.Field(priority);
            var savePriority = PlannerStyle.Button("Save priority", SavePriority);
            savePriority.Name = "SavePlannerPriority";
            plan.Controls.Add(PlannerStyle.Text("Priority"), 0, 0);
            plan.Controls.Add(priority, 1, 0);
            plan.Controls.Add(savePriority, 2, 0);
            panel.Controls.Add(plan,0,1);
            panel.Controls.Add(center,0,2);
            panel.Controls.Add(note,0,3);
            panel.Controls.Add(assumption,0,4);
            panel.Controls.Add(workout,0,5);
            panel.Controls.Add(result,0,6);
            Controls.Add(panel);
            ResumeLayout(true);
            dial.SelectIndex = i => agenda.SelectedIndex = i;
            agenda.SelectedIndexChanged += delegate {
                dial.Selected = agenda.SelectedItem as DaySlot;
                note.Text = dial.Selected == null ? "" : dial.Selected.ToString();
                dial.Invalidate();
            };
            DateTime loaded = day.Value.Date;
            day.ValueChanged += delegate {
                if (priority.Modified) drafts[loaded] = priority.Text;
                loaded = day.Value.Date;
                Reload();
                LoadPriority();
            };
            reserve.ValueChanged += delegate { Reload(); };
            desired.ValueChanged += delegate { result.Text = ""; };
            duration.ValueChanged += delegate { result.Text = ""; };
            activity.SelectedIndexChanged += delegate { result.Text = ""; };
            refresh.Tick += delegate { Reload(); };
            Shown += delegate { refresh.Start(); };
            Reload();
            LoadPriority();
        }

        private void LoadPriority()
        {
            try
            {
                string draft;
                bool pending = drafts.TryGetValue(day.Value.Date, out draft);
                priority.Text = pending ? draft : store.ReadBriefing().PriorityOn(day.Value);
                priority.Modified = pending;
                priority.Enabled = true;
                if (pending) result.Text = "This priority is a draft. Choose Save priority to include it in the briefing.";
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                priority.Text = "";
                priority.Enabled = false;
                result.Text = "Priorities unavailable. Your saved plan has not changed.";
            }
        }

        private void SavePriority()
        {
            if (!priority.Enabled) return;
            try
            {
                var prefs = store.ReadBriefing();
                prefs.SetPriority(day.Value, priority.Text);
                store.SaveBriefing(prefs);
                priority.Modified = false;
                drafts.Remove(day.Value.Date);
                result.Text = (String.IsNullOrWhiteSpace(priority.Text) ? "Priority cleared for " : "Priority saved for ") +
                    day.Value.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("en-GB")) + ".";
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                result.Text = "Priority not saved. Check your local storage and try again.";
            }
        }

        private void Reload()
        {
            var selected = agenda.SelectedItem as DaySlot;
            try
            {
                var slots = DaySlot.Plan(store.ListScheduled(), day.Value, TimeZoneInfo.Local, (int)reserve.Value);
                if (agenda.Items.Count > 0 && dial.Slots.Length == slots.Length &&
                    slots.Zip(dial.Slots, (a,b) => a.Start == b.Start && a.End == b.End && a.Reminder == b.Reminder).All(v => v)) return;
                dial.Slots = slots;
                agenda.BeginUpdate();
                try
                {
                    agenda.Items.Clear();
                    agenda.Items.AddRange(slots);
                    var match = selected == null ? -1 : Array.FindIndex(slots, row => row.Start == selected.Start && row.Reminder == selected.Reminder);
                    agenda.SelectedIndex = match >= 0 ? match : 0;
                }
                finally { agenda.EndUpdate(); }
                result.Text = "Choose your preferred activity, time and duration. Suggestions leave your calendar unchanged.";
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                dial.Slots = new DaySlot[0];
                agenda.Items.Clear();
                dial.Selected = null;
                dial.Invalidate();
                note.Text = "Calendar unavailable.";
                result.Text = "";
            }
        }

        private void Suggest()
        {
            Reload();
            if (dial.Slots.Length == 0) return;
            var requested = DateTime.SpecifyKind(day.Value.Date.AddHours(desired.Value.Hour).AddMinutes(desired.Value.Minute), DateTimeKind.Unspecified);
            var found = DaySlot.Workout(dial.Slots, requested, DateTime.Now, (int)duration.Value, TimeZoneInfo.Local);
            result.Text = found == null ? "No suitable gap. Try another day or shorten the activity." :
                activity.Text + "   ·   " + found.Range + (found.Start == requested ? " fits the selected gap." :
                " is the closest available alternative under these assumptions.");
            if (found != null) agenda.SelectedIndex = Array.FindIndex(dial.Slots,
                row => row.Gap && row.Start <= found.Start && row.End >= found.End);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) refresh.Dispose();
            base.Dispose(disposing);
        }
    }
}
