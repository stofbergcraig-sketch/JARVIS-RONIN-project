using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private void PausePilot()
        {
            EndScreenGuide();
            if (pendingScreenRead!=null) pendingScreenRead.Cancel();
            ClearScreenGuide();
            foreach (var panel in OwnedForms.OfType<PilotPanel>()) panel.TakeOver();
            foreach (var panel in OwnedForms.OfType<VisualHelp>()) panel.CancelRead();
        }

        private bool TryPilotCommand(string text, CommandSource source, bool fromComposer)
        {
            string phrase = PilotPanel.Command(text);
            if (TryVisualHelp(phrase, source, fromComposer)) return true;
            var panel = OwnedForms.OfType<PilotPanel>().FirstOrDefault();
            if (panel == null && Regex.IsMatch(phrase,@"\A(?:point and ask|what am i pointing at|inspect (?:this )?window)\z", RegexOptions.IgnoreCase))
                phrase = "open pilot";
            var open = PilotPanel.CapturedTarget(phrase,source);
            if (open.Success)
            {
                if (panel == null)
                {
                    panel = new PilotPanel();
                    panel.Show(this);
                }
                panel.WindowState = FormWindowState.Normal;
                panel.Activate();
                panel.RefreshWindows(open.Groups["app"].Value, open.Groups["monitor"].Value, open.Groups["side"].Value);
            }
            else if (panel == null || !panel.Visible || !panel.Offer(phrase)) return false;
            if (fromComposer) command.Clear();
            return true;
        }
    }

    internal sealed class PilotPanel : Form
    {
        private readonly ComboBox windows;
        private readonly ListBox controls;
        private readonly Label status;
        private readonly Button apply, inspect, highlight, point;
        private readonly TextBox draft;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private CancellationTokenSource active;
        private PilotGuard guard;
        private PilotMarker pointer;
        internal bool Controlling { get { return busy || active!=null; } }
        private bool busy;
        private PilotWindow Selected { get { return windows.SelectedItem as PilotWindow; } }
        private PilotControl Chosen { get { return controls.SelectedItem as PilotControl; } }

        internal PilotPanel()
        {
            WindowEntrance.Prepare(this);
            Text = RoninIdentity.Display + " · Phantom";
            StartPosition = FormStartPosition.CenterParent;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = SystemFonts.MessageBoxFont;
            MinimumSize = new Size(435, 440);
            ClientSize = new Size(550, 560);
            bool high = SystemInformation.HighContrast;
            BackColor = high ? SystemColors.Window : Paper.Ground;
            ForeColor = high ? SystemColors.WindowText : Paper.Ink;
            var surface = high ? SystemColors.Window : Paper.Control;
            var layout = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(14), AutoScroll = true };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            windows = new SettingsChoice { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Pilot target window" };
            HermesTheme.StyleChoice(windows);
            controls = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, MinimumSize = new Size(80, 96),
                ForeColor = ForeColor, BackColor = surface, HorizontalScrollbar = true, AccessibleName = "Numbered controls in selected window" };
            draft = new TextBox { Dock = DockStyle.Top, MaxLength = 240, AccessibleName = "Review text for the selected empty field",
                ForeColor = ForeColor, BackColor = surface };
            status = new Label { AutoSize = true, Dock = DockStyle.Fill, MinimumSize = new Size(1, 55), UseMnemonic = false,
                AccessibleName = "Pilot objective and outcome", ForeColor = high ? ForeColor : Paper.Ink };
            PlannerStyle.Field(windows);
            PlannerStyle.Field(controls);
            PlannerStyle.Field(draft);
            if (!high) windows.FlatStyle = FlatStyle.Flat;
            inspect = ButtonFor("Inspect window", () => Run(true, false, false));
            highlight = ButtonFor("Highlight", () => Run(false, false, false));
            point = ButtonFor("Point in 3 s", () => Run(true, true, false));
            apply = ButtonFor("Review action…", () => Run(false, false, true));
            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            actions.Controls.AddRange(new Control[] { ButtonFor("Refresh", () => RefreshWindows("")), inspect, point });
            var review = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
            review.Controls.AddRange(new Control[] { highlight, apply, ButtonFor("Stop", TakeOver) });
            Add(layout, new Label { Text = "Choose a visible app. Inspect reads its accessible labels once.", AutoSize = true });
            Add(layout, windows);
            Add(layout, actions);
            Add(layout, controls);
            Add(layout, new Label { Text = "Draft for an empty field · no submit or send", AutoSize = true });
            Add(layout, draft);
            Add(layout, review);
            Add(layout, status);
            Add(layout, new Label { AutoSize = true, Text = "During an action, move over 15 px, click, press a key or say Stop to take over. Review again to resume." });
            Controls.Add(layout);
            ResumeLayout(true);
            windows.SelectedIndexChanged += delegate { controls.Items.Clear(); draft.Clear(); Selection(); };
            controls.SelectedIndexChanged += delegate { draft.Clear(); Selection(); };
            FormClosing += delegate { TakeOver(); };
            Disposed += ReleasePanel;
            Selection();
        }

        private void ReleasePanel(object sender, EventArgs args)
        {
            Disposed -= ReleasePanel;
            lifetime.Cancel();
            if (guard != null) guard.Dispose();
            if (pointer != null) pointer.Dispose();
            lifetime.Dispose();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MainWindow.ApplyDarkFrame(Handle);
        }

        private Button ButtonFor(string label, Action act)
        {
            var button = new DesktopButton { Text = label, AccessibleName = label, AutoSize = true, FlatStyle = FlatStyle.Flat };
            button.Click += delegate { act(); };
            return button;
        }

        private static void Add(TableLayoutPanel panel, Control child)
        {
            panel.RowStyles.Add(child is ListBox ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(child, 0, panel.RowStyles.Count - 1);
        }

        internal static string Command(string text)
        {
            string line = IntentRouter.CommandText(text).Trim();
            // The final punctuation and “please” may be part of a dictated sentence.
            if (Regex.IsMatch(line, @"\A(?:dictate|fill) ", RegexOptions.IgnoreCase)) return line;
            return IntentRouter.WithoutClosingPlease(line.TrimEnd('.', '!', '?'));
        }

        internal static Match CapturedTarget(string phrase, CommandSource source)
        {
            // One common speech substitution. This can only bring up the
            // review picker. It cannot click, select or move another window.
            if(source==CommandSource.Voice && phrase.Length<100)
                phrase=Regex.Replace(phrase,@"\Aopen pilot 4 (?=(?:notepad|calculator|file explorer|brave|edge) on (?:screen|display|monitor) )",
                    "open pilot for ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            return OpenTarget(phrase);
        }

        internal static Match OpenTarget(string phrase)
        {
            string input = Calculator.NormalizeNumberWords(phrase.ToLowerInvariant());
            input=Regex.Replace(input,@"\Atake over(?: (?:the |my )?(?:controls? )?(?:(?:for|of|in|on) )?(?:the )?(?<app>notepad|calculator|file explorer|brave|edge))?(?= on (?:the )?(?:screen|monitor|display) |$)",
                m=>m.Groups["app"].Success?"open pilot for "+m.Groups["app"].Value:"open pilot");
            return Regex.Match(input, @"\A(?:(?:open|start|show) )?(?:the )?(?:phantom|pilot(?: mode)?)" +
                @"(?: (?:for|in) (?<app>notepad|calculator|file explorer|brave|edge))?" +
                @"(?: on (?:the )?(?:screen|monitor|display) (?<monitor>[1-9][0-9]?))?" +
                @"(?: (?:on )?(?:the )?(?<side>left|right|wide)(?: side)?)?\z");
        }

        internal void RefreshWindows(string app, string monitor = "", string side = "")
        {
            if (busy) return;
            windows.Items.Clear();
            controls.Items.Clear();
            draft.Clear();
            foreach (var target in PilotWindow.Available())
            {
                if (target.Matches(app, monitor, side))
                    windows.Items.Add(target);
            }
            if (windows.Items.Count == 1) windows.SelectedIndex = 0;
            Selection();
            status.Text = windows.Items.Count == 0 ? "No matching window. Open Notepad, Calculator, File Explorer, Brave or Edge and refresh." :
                windows.Items.Count > 1 ? "Choose the intended window by display and position before inspecting." :
                "Inspect numbers the controls. Point identifies the control under your mouse. Neither runs a command.";
        }

        private void Selection()
        {
            windows.Enabled = controls.Enabled = !busy;
            inspect.Enabled = point.Enabled = Selected != null && !busy;
            highlight.Enabled = Chosen != null && !busy;
            apply.Enabled = highlight.Enabled && Chosen.Operation != PilotOperation.Inspect;
            draft.Enabled = apply.Enabled && CanDraft(Chosen);
            if (!busy && Chosen != null)
                status.Text = Description(Chosen);
        }

        internal static string Description(PilotControl item)
        {
            string clue = item.Operation == PilotOperation.Calculate ? "Review one Calculator key." :
                item.Operation == PilotOperation.Tab ? "Review a switch to this browser tab." :
                item.Operation == PilotOperation.EnterText ? "Preview text for the empty Notepad document." :
                item.Operation == PilotOperation.Search ? "Preview text for this empty search field." :
                item.Operation == PilotOperation.Fill ? "Preview a replacement in this empty field. You run Replace yourself." :
                "Inspection only. Use the highlighted control yourself, then inspect again.";
            if (Regex.IsMatch(item.Name, @"\b(error|fail(?:ed|ure)?|cannot|denied|unavailable)\b", RegexOptions.IgnoreCase))
                clue = "Check that the named resource is available and that you have access before retrying.";
            return item.Name + " · " + item.Kind + ". " + clue;
        }

        private static bool CanDraft(PilotControl item)
        {
            return item.Operation == PilotOperation.EnterText || item.Operation == PilotOperation.Search ||
                item.Operation == PilotOperation.Fill;
        }

        internal bool Offer(string phrase)
        {
            string lower = phrase.ToLowerInvariant();
            if (lower == "stop pilot" || lower == "pause pilot" || lower == "stop phantom")
            {
                TakeOver();
                status.Text = "Paused. Inspect the window to review another action.";
                return true;
            }
            var command = Regex.Match(phrase, @"\A(?:(dictate|search for) |fill (?:field |number )?(.{1,18}?) with )(.+)\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (busy)
            {
                if (command.Success) { status.Text = "Finish or stop the current action before dictating."; return true; }
                return false;
            }
            if (lower == "inspect window" || lower == "inspect this window") { if (inspect.Enabled) inspect.PerformClick(); return true; }
            if (lower == "what am i pointing at" || lower == "point and ask") { if (point.Enabled) point.PerformClick(); return true; }
            var match = Regex.Match(Calculator.NormalizeNumberWords(lower), @"\A(click|highlight|explain) (?:number |control )?([0-9]{1,2})\z");
            if (match.Success)
            {
                int n = Int32.Parse(match.Groups[2].Value);
                if (n < 1 || n > controls.Items.Count) status.Text = "Inspect the window and choose a listed number.";
                else
                {
                    controls.SelectedIndex = n - 1;
                    if (match.Groups[1].Value == "click" && apply.Enabled) apply.PerformClick();
                    else if (match.Groups[1].Value == "highlight") highlight.PerformClick();
                    else status.Text = Description(Chosen);
                }
                return true;
            }
            if (!command.Success) return false;
            string value = command.Groups[3].Value;
            int field = 0;
            bool numbered = command.Groups[2].Success;
            if (numbered && (!Int32.TryParse(Calculator.NormalizeNumberWords(command.Groups[2].Value.ToLowerInvariant()), out field) || field < 1))
            {
                status.Text = "Choose a listed field number.";
                return true;
            }
            var fields = controls.Items.Cast<PilotControl>().Where(CanDraft);
            if (numbered) fields = fields.Where(item => item.Number == field);
            else if (lower.StartsWith("search for ", StringComparison.Ordinal)) fields = fields.Where(item => item.Operation == PilotOperation.Search);
            else if (Chosen != null && CanDraft(Chosen)) fields = fields.Where(item => item == Chosen);
            var candidates = fields.Take(2).ToArray();
            draft.Clear();
            if (value.Length > draft.MaxLength || value.Any(char.IsControl))
                status.Text = "Use one line of up to 240 characters.";
            else if (candidates.Length != 1) status.Text = "Inspect a supported window and choose one empty field first.";
            else
            {
                controls.SelectedItem = candidates[0];
                draft.Text = value;
                status.Text = "Check this draft before choosing Review action.";
            }
            Activate();
            return true;
        }

        internal static PilotControl UnderPointer(System.Collections.Generic.IEnumerable<PilotControl> items, Point location)
        {
            var hits = items.Where(x => x.Bounds.Contains(location)).OrderBy(x => x.Bounds.Height * x.Bounds.Width).Take(2).ToArray();
            return hits.Length == 0 || (hits.Length == 2 && hits[0].Bounds == hits[1].Bounds) ? null : hits[0];
        }

        internal void TakeOver()
        {
            if (guard != null) guard.TakeOver(false);
            if (active != null) active.Cancel();
            if (pointer != null) pointer.Hide();
        }

        // Some accessibility providers block inside a COM call. Release the
        // overlay and input guard on timeout, without spawning more blocked work.
        private static readonly SemaphoreSlim Access = new SemaphoreSlim(1, 1);
        private static async Task<T> Bounded<T>(Func<T> operation, CancellationToken token)
        {
            if (!Access.Wait(0)) throw new InvalidOperationException();
            var result = Task.Run(() => {
                try { token.ThrowIfCancellationRequested(); return operation(); }
                finally { Access.Release(); }
            });
            if (await Task.WhenAny(result, Task.Delay(Timeout.Infinite, token)) != result)
            {
                Observe(result);
                throw new OperationCanceledException(token);
            }
            return await result;
        }

        private static void Observe(Task work)
        {
            work.ContinueWith(task => GC.KeepAlive(task.Exception), TaskContinuationOptions.OnlyOnFaulted);
        }

        private async void Run(bool read, bool hover, bool execute)
        {
            var target = Selected;
            var item = Chosen;
            string text = draft.Enabled ? draft.Text : "";
            if (busy || target == null || (!read && item == null)) return;
            if (execute && (item.Operation == PilotOperation.Inspect || (draft.Enabled && String.IsNullOrWhiteSpace(text)))) return;
            if (execute && MessageBox.Show(this, target.Display + "\r\n" + item + "\r\n" + text +
                "\r\n\r\nAllow this one action? It starts after the highlight. Move the mouse more than 15 px to take over.",
                "Confirm Pilot action", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = true;
            Selection();
            active = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            active.CancelAfter(12000);
            var token = active.Token;
            try
            {
                if (!target.Focus()) throw new InvalidOperationException();
                status.Text = hover ? "Move the pointer over a control in the selected window." : "Inspecting " + target.Display;
                if (execute) guard = PilotGuard.Arm();
                await Task.Delay(hover ? 3000 : 180, token);
                if (read)
                {
                    var pointNow = Cursor.Position;
                    var found = await Bounded(() => PilotRegistry.Read(target, token), token);
                    token.ThrowIfCancellationRequested();
                    if (!target.Valid(true)) throw new InvalidOperationException();
                    controls.Items.Clear();
                    draft.Clear();
                    foreach (var candidate in found) controls.Items.Add(candidate);
                    item = hover ? UnderPointer(found, pointNow) : null;
                    status.Text = hover && item == null ? "No supported control under the pointer. Try pointing at its label." :
                        found.Count + " accessible controls. Choose one to inspect or review.";
                    if (item == null) return;
                    controls.SelectedItem = item;
                    status.Text = Description(item);
                }
                else
                {
                    var current = await Bounded(() => PilotRegistry.Read(target, token), token);
                    if (!current.Any(item.Same) || !target.Valid(true)) throw new InvalidOperationException();
                }
                token.ThrowIfCancellationRequested();
                pointer = new PilotMarker(item);
                pointer.Show();
                for (int i = 0; i < 22; i++)
                {
                    await Task.Delay(85, token);
                    if ((guard != null && guard.Paused) || !target.Valid(true)) throw new InvalidOperationException();
                }
                if (execute)
                {
                    var armed = guard;
                    var outcome = await Bounded(() => PilotRegistry.Apply(target, item, text, armed, token), token);
                    token.ThrowIfCancellationRequested();
                    status.Text = outcome;
                    controls.Items.Clear();
                    draft.Clear();
                }
            }
            catch (Exception ex)
            {
                if (IsDisposed || lifetime.IsCancellationRequested) return;
                if (!(ex is OperationCanceledException || ex is InvalidOperationException || ex is System.Windows.Automation.ElementNotAvailableException ||
                    ex is System.Windows.Automation.ElementNotEnabledException || ex is UnauthorizedAccessException || ex is TimeoutException ||
                    ex is System.Runtime.InteropServices.COMException || ex is System.ComponentModel.Win32Exception || ex is ArgumentException ||
                    ex is NotSupportedException)) throw;
                status.Text = "Paused. Check the app and focus, inspect again and review the next step. No automatic retry.";
            }
            finally
            {
                bool returnFocus = !IsDisposed && !token.IsCancellationRequested &&
                    (guard == null || !guard.Paused) && target.Valid(true);
                if (pointer != null) { pointer.Dispose(); pointer = null; }
                if (guard != null) { guard.Dispose(); guard = null; }
                active.Dispose();
                active = null;
                busy = false;
                if (!IsDisposed)
                {
                    string result = status.Text;
                    Selection();
                    status.Text = result;
                    if (returnFocus) Activate();
                }
            }
        }
    }

    internal sealed class PilotMarker : Form
    {
        private readonly string label;
        internal PilotMarker(PilotControl item)
        {
            label = RoninIdentity.Display + "  ·  " + item.Number;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = TransparencyKey = Color.Magenta;
            TopMost = true;
            // Automation supplies physical screen pixels. Keep that rectangle
            // when the marker is first created on a differently scaled monitor.
            AutoScaleMode = AutoScaleMode.None;
            var target = Rectangle.Inflate(item.Bounds, 6, 6);
            Bounds = target;
            Shown += delegate { if (Bounds != target) Bounds = target; };
            DoubleBuffered = true;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x20 | 0x80; return cp; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var glow = new Pen(Color.FromArgb(12, 98, 119), 6))
            using (var line = new Pen(Color.Cyan, 2))
            {
                var bounds = Rectangle.Inflate(ClientRectangle, -4, -4);
                e.Graphics.DrawRectangle(glow, bounds);
                e.Graphics.DrawRectangle(line, bounds);
                e.Graphics.FillPolygon(Brushes.Cyan, new[] { new Point(4, 4), new Point(25, 9), new Point(10, 25) });
                if (Width > 120) TextRenderer.DrawText(e.Graphics, label, Font, new Point(27, 5), Color.Cyan, Color.Black);
            }
        }
    }
}
