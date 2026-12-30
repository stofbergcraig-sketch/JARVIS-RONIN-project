using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed class WorkPanel : Form
    {
        private readonly Timer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Button grip, talk, pin;
        internal readonly CoreGraphic Orb;
        private readonly Panel viewport;
        private readonly TableLayoutPanel contents;
        private readonly Label guide, feedback, shortcuts;
        private readonly Func<bool> reduceMotion, openWork;
        private readonly Action<Point> savePosition;
        private Point buttonPosition, pointerStart, positionAtMouseDown;
        private long hoverSince = -1, leftSince = -1, motionStart;
        private float progress, from, to;
        private bool pinned, ignoreNextHover, focusOnExpand, keyboardSession, closing;
        private bool pointerDown, dragged, suppressClick, fitting;

        internal WorkPanel(Rectangle workArea, Point? savedPosition, Func<bool> reduceMotion, Func<bool> openWork,
            Action link, Func<bool> copyQuestion, Action dashboard, Action talkLocally, Action exit, Action<Point> savePosition)
        {
            this.reduceMotion = reduceMotion;
            this.openWork = openWork;
            this.savePosition = savePosition;
            buttonPosition = savedPosition ?? new Point(workArea.Right - 72, workArea.Top + (workArea.Height - 58) / 2);
            Text = RoninIdentity.Display + " Work panel";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            KeyPreview = true;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10f);
            bool highContrast = SystemInformation.HighContrast;
            BackColor = highContrast ? SystemColors.Window : HermesTheme.Canvas;
            ForeColor = highContrast ? SystemColors.WindowText : HermesTheme.Ink;
            var surface = highContrast ? SystemColors.Window : HermesTheme.Surface;
            var accent = highContrast ? SystemColors.Highlight : HermesTheme.Amber;
            var buttonInk = highContrast ? SystemColors.HighlightText : HermesTheme.ActionInk;
            var border = highContrast ? SystemColors.WindowText : HermesTheme.Line;

            grip = MakeButton("◈\nWork", surface, accent, border);
            grip.Dock = DockStyle.None;
            grip.AccessibleName = RoninIdentity.Display + " floating button";
            grip.AccessibleDescription = "Drag or use Alt and an arrow key to move. Hover or click to open the Work panel.";
            grip.Cursor = Cursors.SizeAll;
            grip.Click += delegate { if (!suppressClick && !dragged) Expand(true); };
            AttachDrag(grip);
            grip.ContextMenuStrip = HermesTheme.Menu();
            grip.ContextMenuStrip.Items.Add("Exit " + RoninIdentity.Spoken, null, delegate { exit(); });
            Controls.Add(grip);

            contents = new TableLayoutPanel
            {
                Margin = Padding.Empty, Padding = new Padding(14),
                ColumnCount = 1, RowCount = 7, BackColor = surface
            };
            contents.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            contents.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            contents.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            contents.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            contents.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            for (int row = 4; row < contents.RowCount; row++)
                contents.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            viewport = new Panel { AutoScroll = true, BackColor = surface, Visible = false };
            viewport.Controls.Add(contents);
            Controls.Add(viewport);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 5, RowCount = 1 };
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 57));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 33));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 33));
            Orb = new CoreGraphic(HermesTheme.ForColour(Hermes.Storage.OrbDesign.Gold).Accent, border) { Cursor = Cursors.SizeAll };
            Orb.SetDesign(HermesTheme.Design, HermesTheme.PinnedColour);
            Orb.SetActivity(CoreActivity.Idle, reduceMotion());
            AttachDrag(Orb);
            header.Controls.Add(Orb, 0, 0);
            var brand = new Label
            {
                Text = RoninIdentity.Display, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 16f, FontStyle.Bold), Cursor = Cursors.SizeAll
            };
            AttachDrag(brand);
            header.Controls.Add(brand, 1, 0);
            pin = MakeButton("Pin", surface, ForeColor, border);
            pin.Margin = new Padding(2, 5, 2, 5);
            pin.AccessibleDescription = "Keep the Work panel expanded when you move away.";
            pin.Click += delegate
            {
                pinned = !pinned;
                UpdatePin();
                timer.Start();
            };
            header.Controls.Add(pin, 2, 0);
            var hide = MakeButton("‹", surface, ForeColor, border);
            hide.Margin = new Padding(2, 5, 0, 5);
            hide.AccessibleName = "Retract Work panel";
            hide.Click += delegate { Retract(); };
            header.Controls.Add(hide, 3, 0);
            var close = MakeButton("×", surface, ForeColor, border);
            close.Margin = new Padding(2, 5, 0, 5);
            close.AccessibleName = "Exit " + RoninIdentity.Spoken;
            close.Click += delegate { exit(); };
            header.Controls.Add(close, 4, 0);
            contents.Controls.Add(header, 0, 0);

            talk = MakeButton("Talk to " + RoninIdentity.Spoken, accent, buttonInk, accent);
            talk.AccessibleDescription = "Start a local microphone turn with " + RoninIdentity.Spoken + ".";
            talk.Margin = new Padding(0, 2, 0, 5);
            talk.Click += delegate { Retract(); talkLocally(); };
            contents.Controls.Add(talk, 0, 1);

            var open = MakeButton("Open Work", surface, ForeColor, border);
            open.Click += delegate { OpenBrowser(); };
            var pair = MakeButton("Link Work chat", surface, ForeColor, border);
            pair.Click += delegate { link(); };
            contents.Controls.Add(ActionRow(open, pair), 0, 2);

            var copy = MakeButton("Copy last question", surface, ForeColor, border);
            copy.Click += delegate { feedback.Text = copyQuestion() ? "Question copied. Paste it in Work." : "No question copied."; };
            var showDashboard = MakeButton("Open dashboard", surface, ForeColor, border);
            showDashboard.Click += delegate { dashboard(); Retract(); };
            contents.Controls.Add(ActionRow(copy, showDashboard), 0, 3);

            guide = new Label
            {
                Text = RoninIdentity.Spoken + " answers locally. Open Work for ChatGPT.",
                AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 7, 0, 3)
            };
            contents.Controls.Add(guide, 0, 4);
            shortcuts = new Label { AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };
            shortcuts.Font = new Font("Segoe UI", 8.5f);
            shortcuts.AccessibleName = "Work keyboard shortcuts";
            contents.Controls.Add(shortcuts, 0, 5);
            feedback = new Label { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0), AccessibleName = "Work panel status", TextAlign = ContentAlignment.MiddleLeft };
            contents.Controls.Add(feedback, 0, 6);

            timer = new Timer { Interval = 25 };
            timer.Tick += delegate { TickPanel(); };
            grip.MouseEnter += delegate { if (!pointerDown) timer.Start(); };
            grip.MouseLeave += delegate { ignoreNextHover = false; };
            Deactivate += delegate
            {
                keyboardSession = false;
                if (!closing && to > 0) timer.Start();
            };
            feedback.TextChanged += delegate { if (Expanded && progress == 1) FitPanelContent(); };
            shortcuts.TextChanged += delegate { if (Expanded && progress == 1) FitPanelContent(); };
            PlacePanel(0);
        }

        internal bool Expanded { get { return to > 0; } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            PlacePanel(progress);
        }

        internal void SetLinked(bool linked)
        {
            feedback.Text = linked ? "Work chat linked" : "Link a conversation for one-click access.";
        }

        internal void SetHotkeys(bool panelKey, bool voiceKey)
        {
            if (panelKey && voiceKey)
                shortcuts.Text = "Ctrl+Alt+K  Panel     Ctrl+Alt+Shift+K  Talk";
            else if (panelKey)
                shortcuts.Text = "Ctrl+Alt+K  Panel     Talk shortcut unavailable";
            else if (voiceKey)
                shortcuts.Text = "Panel shortcut unavailable     Ctrl+Alt+Shift+K  Talk";
            else
                shortcuts.Text = "Global shortcuts unavailable";
        }

        private void OpenBrowser()
        {
            if (!openWork())
            {
                feedback.Text = "Windows couldn't open your browser.";
                Expand(true);
                return;
            }

            feedback.Text = "Opened Work in your browser.";
            if (!pinned) Retract();
        }

        internal void Expand(bool keyboard = false)
        {
            if (keyboard)
            {
                keyboardSession = true;
                Activate();
                if (progress == 1)
                    talk.Focus();
                else
                    focusOnExpand = true;
            }
            SetMotion(1);
        }

        internal void Retract()
        {
            pinned = false;
            focusOnExpand = keyboardSession = false;
            ignoreNextHover = true;
            UpdatePin();
            SetMotion(0);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && Expanded)
            {
                Retract();
                return true;
            }
            var arrow = keyData & Keys.KeyCode;
            if ((keyData & Keys.Modifiers) == Keys.Alt && arrow >= Keys.Left && arrow <= Keys.Down)
            {
                int step = ScalePixels(20);
                int dx = arrow == Keys.Left ? -step : arrow == Keys.Right ? step : 0;
                int dy = arrow == Keys.Up ? -step : arrow == Keys.Down ? step : 0;
                MoveButton(new Point(buttonPosition.X + dx, buttonPosition.Y + dy));
                SavePosition();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void AttachDrag(Control target)
        {
            target.MouseDown += (sender, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                pointerDown = true;
                dragged = suppressClick = false;
                pointerStart = Cursor.Position;
                positionAtMouseDown = buttonPosition;
                target.Capture = true;
            };
            target.MouseMove += (sender, e) =>
            {
                if (!pointerDown) return;
                var pointer = Cursor.Position;
                int dx = pointer.X - pointerStart.X;
                int dy = pointer.Y - pointerStart.Y;
                if (!dragged && Math.Abs(dx) < SystemInformation.DragSize.Width / 2 &&
                    Math.Abs(dy) < SystemInformation.DragSize.Height / 2) return;
                dragged = suppressClick = true;
                timer.Stop();
                MoveButton(new Point(positionAtMouseDown.X + dx, positionAtMouseDown.Y + dy));
            };
            target.MouseUp += (sender, e) =>
            {
                if (e.Button == MouseButtons.Left) EndDrag();
            };
            target.MouseCaptureChanged += delegate { if (!target.Capture) EndDrag(); };
        }

        private void EndDrag()
        {
            if (!pointerDown) return;
            pointerDown = false;
            if (dragged)
            {
                dragged = false;
                ignoreNextHover = true;
                SavePosition();
                BeginInvoke(new Action(() => { suppressClick = false; }));
            }
            timer.Start();
        }

        private void MoveButton(Point position)
        {
            buttonPosition = position;
            PlacePanel(progress);
        }

        private void SavePosition()
        {
            try { savePosition(buttonPosition); }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                feedback.Text = "The button moved, but its position couldn’t be saved.";
            }
        }

        private void UpdatePin() { pin.Text = pin.AccessibleName = pinned ? "Unpin" : "Pin"; }

        private void SetMotion(float target)
        {
            if (target == to)
                return;
            to = target;
            from = progress;
            motionStart = clock.ElapsedMilliseconds;
            hoverSince = leftSince = -1;
            if (ReduceMotion())
                RenderPanel(target);
            timer.Start();
        }

        private bool ReduceMotion()
        {
            return reduceMotion() || SystemInformation.HighContrast || !SystemInformation.IsMenuAnimationEnabled;
        }

        private void TickPanel()
        {
            if (pointerDown) return;
            long now = clock.ElapsedMilliseconds;
            if (progress != to)
            {
                var fraction = ReduceMotion() ? 1f : Math.Min(1f, (now - motionStart) / 185f);
                RenderPanel(fraction >= 1 ? to : from + (to - from) * SurfaceMotion.Ease(fraction));
            }
            if (progress != to)
                return;

            var pointer = PointToClient(Cursor.Position);
            bool over = grip.Bounds.Contains(pointer) || (viewport.Visible && viewport.Bounds.Contains(pointer));
            if (to == 0)
            {
                if (!over || ignoreNextHover)
                {
                    if (!over) ignoreNextHover = false;
                    hoverSince = -1;
                    timer.Stop();
                }
                else
                {
                    if (hoverSince < 0) hoverSince = now;
                    if (now - hoverSince >= 150) Expand();
                }
            }
            else if (pinned || (keyboardSession && ContainsFocus) || OwnedForms.Length > 0)
            {
                leftSince = -1;
                timer.Stop();
            }
            else if (over)
                leftSince = -1;
            else
            {
                if (leftSince < 0) leftSince = now;
                if (now - leftSince >= 400) SetMotion(0);
            }
        }

        private void RenderPanel(float value)
        {
            progress = value;
            PlacePanel(value);
            if (value == 1 && focusOnExpand)
            {
                focusOnExpand = false;
                talk.Focus();
            }
        }

        private void PlacePanel(float value)
        {
            var area = Screen.FromPoint(buttonPosition).WorkingArea;
            int buttonWidth = Math.Min(area.Width, ScalePixels(60));
            int buttonHeight = Math.Min(area.Height, ScalePixels(58));
            buttonPosition.X = Math.Max(area.Left, Math.Min(buttonPosition.X, area.Right - buttonWidth));
            buttonPosition.Y = Math.Max(area.Top, Math.Min(buttonPosition.Y, area.Bottom - buttonHeight));
            int roomLeft = buttonPosition.X - area.Left;
            int roomRight = area.Right - buttonPosition.X - buttonWidth;
            bool openLeft = roomLeft >= roomRight;
            int fullWidth = Math.Min(ScalePixels(380), Math.Max(roomLeft, roomRight));
            int panelWidth = (int)Math.Round(value * fullWidth);
            int expandedHeight = panelWidth == 0 ? buttonHeight : Math.Min(area.Height, ContentHeight(fullWidth));
            int height = buttonHeight + (int)Math.Round(value * (expandedHeight - buttonHeight));
            int top = Math.Min(buttonPosition.Y, area.Bottom - height);
            int left = buttonPosition.X - (openLeft ? panelWidth : 0);

            SuspendLayout();
            try
            {
                Bounds = new Rectangle(left, top, buttonWidth + panelWidth, height);
                grip.Bounds = new Rectangle(buttonPosition.X - left, buttonPosition.Y - top, buttonWidth, buttonHeight);
                if (panelWidth > 0)
                {
                    viewport.Bounds = new Rectangle(openLeft ? 0 : buttonWidth, 0, panelWidth, height);
                    contents.Location = new Point(openLeft ? panelWidth - fullWidth : 0, 0);
                    contents.Size = new Size(fullWidth, ContentHeight(fullWidth));
                    viewport.AutoScroll = value == 1 && contents.Height > height;
                    if (viewport.AutoScroll)
                        contents.Size = new Size(Math.Max(1, fullWidth - SystemInformation.VerticalScrollBarWidth), contents.Height);
                }
                viewport.Visible = panelWidth > 0;
                var old = Region;
                var shape = new Region(grip.Bounds);
                if (panelWidth > 0) shape.Union(viewport.Bounds);
                Region = shape;
                if (old != null) old.Dispose();
            }
            finally { ResumeLayout(true); }
        }

        private int ContentHeight(int width)
        {
            int inner = Math.Max(1, width - contents.Padding.Horizontal);
            int height = contents.Padding.Vertical;
            for (int row = 0; row < 4; row++)
                height += (int)Math.Ceiling(contents.RowStyles[row].Height);
            foreach (var label in new[] { guide, shortcuts, feedback })
            {
                height += TextRenderer.MeasureText(label.Text, label.Font, new Size(inner, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + label.Margin.Vertical;
            }
            return height + ScalePixels(4);
        }

        private void FitPanelContent()
        {
            // Text changes can grow the panel after it has opened.
            if (!closing && !IsDisposed && !fitting && Math.Min(Screen.FromPoint(buttonPosition).WorkingArea.Height,
                ContentHeight(contents.Width)) != ClientSize.Height)
            {
                fitting = true;
                try { PlacePanel(1); }
                finally { fitting = false; }
            }
        }

        private int ScalePixels(int pixels) { return (int)Math.Round(pixels * DeviceDpi / 96d); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closing)
            {
                closing = true;
                if (timer != null) timer.Dispose();
                if (grip.ContextMenuStrip != null) grip.ContextMenuStrip.Dispose();
            }
            base.Dispose(disposing);
        }

        private static Control ActionRow(Button first, Button second)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            first.Margin = new Padding(0, 2, 3, 2);
            second.Margin = new Padding(3, 2, 0, 2);
            row.Controls.Add(first, 0, 0);
            row.Controls.Add(second, 1, 0);
            return row;
        }

        private static Button MakeButton(string label, Color fill, Color ink, Color border)
        {
            var button = new DesktopButton(fill, SystemColors.GrayText, border)
            {
                GradientFill = fill == HermesTheme.Amber,
                Text = label, AccessibleName = label, Dock = DockStyle.Fill, ForeColor = ink,
                BackColor = fill, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = border;
            button.FlatAppearance.MouseOverBackColor = fill;
            return button;
        }
    }
}
