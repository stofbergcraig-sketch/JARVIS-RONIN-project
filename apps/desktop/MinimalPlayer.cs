using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private CheckBox minimalBox, normalViewBox;
        private Button smallerOrb, largerOrb, orbMicrophone;
        private Label orbStatus;
        private OrbDragGrip orbGrip;
        private Font orbStatusFont;
        private ContextMenuStrip orbMenu;
        private ToolTip orbTip;
        private Timer orbHoldTimer;
        private Cursor orbCursor;
        private IntPtr orbCursorHandle;
        private bool orbActive, optionsReady, restoreOrb, orbPressed, draggingOrb, orbVoiceHeld;
        private Control orbPressOrigin;
        private Rectangle beforeOrb;
        private Rectangle lastOrbLens, lastOrbFooter;
        private int orbSize = 116;
        private Point dragStart, dragWindow, orbMoveOffset;
        private PointF dragAnchor;
        private bool pendingOrbFit;

        private void InitializeOrb()
        {
            int flags = 0;
            try
            {
                if (workShortcut != null) { flags = workShortcut.Options(); orbSize = workShortcut.OrbSize(); }
            }
            catch (Exception e) { if (!Program.IsStorageError(e)) throw; }
            mute.Checked = true;
            microphoneMute.Checked = true;
            restoreOrb = (flags & 2) != 0;
            wakeEnabled = WorkShortcut.WakeEnabled(flags);
            orbMenu = HermesTheme.Menu();
            orbTip = new ToolTip();
            orbHoldTimer = new Timer { Interval = 150 };
            orbHoldTimer.Tick += delegate {
                orbHoldTimer.Stop();
                if (orbPressed && !draggingOrb && core.Capture)
                    orbVoiceHeld = BeginOrbVoiceCapture();
            };
            if (!SystemInformation.HighContrast)
            {
                orbCursorHandle = LoadOrbCursor();
                if (orbCursorHandle != IntPtr.Zero) orbCursor = new Cursor(orbCursorHandle);
                if (orbCursor != null) Cursor = orbVolume.Cursor = orbCursor;
            }
            Disposed += delegate {
                orbHoldTimer.Dispose();
                if (orbCursor != null) orbCursor.Dispose();
                if (orbCursorHandle != IntPtr.Zero) DestroyCursor(orbCursorHandle);
            };
            orbTip.SetToolTip(orbVolume, RoninIdentity.Spoken + " reply volume");
            normalViewBox = new HermesCheckBox { ReturnFace = true, Margin = Padding.Empty,
                Text = "Normal", AccessibleName = "Normal", AccessibleDescription = "Return to the normal mini-player.",
                Font = SystemFonts.MessageBoxFont, AccessibleRole = AccessibleRole.CheckButton,
                BackColor = BackColor, ForeColor = ink, AutoSize = false, Visible = false,
                Padding = new Padding(ScalePixels(4), 0, ScalePixels(4), 0),
                Cursor = orbCursor ?? Cursors.Hand
            };
            smallerOrb = CreateOrbSizeButton("−", "Make orb smaller", -1);
            largerOrb = CreateOrbSizeButton("+", "Make orb larger", 1);
            Controls.AddRange(new Control[] { normalViewBox, smallerOrb, largerOrb });
            orbStatus = new OrbCaption { AutoEllipsis = true, BackColor = BackColor, ForeColor = ink,
                TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty,
                Name = "OrbStatus", AccessibleName = "Orb status", AccessibleRole = AccessibleRole.StatusBar, Visible = false };
            Controls.Add(orbStatus);
            orbMicrophone = MakeButton("Mic", false);
            orbMicrophone.Name = "OrbMicrophone";
            ((DesktopButton)orbMicrophone).Quiet = true;
            orbMicrophone.Dock = DockStyle.None;
            orbMicrophone.Visible = false;
            orbMicrophone.Click += delegate { microphoneMute.Checked = !microphoneMute.Checked; };
            Controls.Add(orbMicrophone);
            orbGrip = new OrbDragGrip { Name = "OrbDragGrip", Visible = false };
            orbTip.SetToolTip(orbGrip, "Drag to move the minimalist orb");
            Controls.Add(orbGrip);
            SetOrbCaptionFont();
            orbStatus.FontChanged += delegate { ResizeOrbFooter(); };
            normalViewBox.FontChanged += delegate { ResizeOrbFooter(); };
            Disposed += delegate { orbStatusFont.Dispose(); };
            core.Cursor = orbCursor ?? Cursors.Hand;
            core.AccessibleName = "Talk to " + RoninIdentity.Spoken;
            core.AccessibleDescription = "Hold to talk, then release to finish. Press Enter or Space to talk hands-free. " +
                "Drop files here or right-click for Attachments. Press 1 to 4 to select and Delete to detach.";
            core.AccessibleRole = AccessibleRole.PushButton;
            core.TabStop = true;
            core.ActivationRequested += delegate { BeginTalk(); };
            core.KeyDown += (_, e) => {
                if (e.Modifiers == Keys.None && e.KeyCode == Keys.Delete && core.HasAttachment) {
                    e.Handled = e.SuppressKeyPress = true;
                    core.RemoveAttachment();
                    return;
                }
                if (e.Modifiers == Keys.None)
                {
                    int slot = e.KeyCode == Keys.D1 || e.KeyCode == Keys.NumPad1 ? 1 :
                        e.KeyCode == Keys.D2 || e.KeyCode == Keys.NumPad2 ? 2 :
                        e.KeyCode == Keys.D3 || e.KeyCode == Keys.NumPad3 ? 3 :
                        e.KeyCode == Keys.D4 || e.KeyCode == Keys.NumPad4 ? 4 : 0;
                    if (slot != 0 && core.SelectAttachment(slot))
                    {
                        e.Handled = e.SuppressKeyPress = true;
                        return;
                    }
                }
                if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) return;
                e.Handled = true;
            };
            core.KeyPress += (_, e) => { if (e.KeyChar == ' ' || e.KeyChar == '\r') e.Handled = true; };
            core.KeyUp += (_, e) => {
                if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) return;
                e.Handled = true;
                core.ActivateOrb();
            };
            orbTip.SetToolTip(normalViewBox, "Return to the normal mini-player");
            normalViewBox.CheckedChanged += delegate {
                if (normalViewBox.Checked && orbActive) minimalBox.Checked = false;
            };
            orbMenu.Items.Add("Talk", null, delegate { core.ActivateOrb(); });
            orbMenu.Items.Add("This week", null, OpenWeekCalendar);
            AddFocusMenu(orbMenu);
            var grow = orbMenu.Items.Add("Larger orb", null, delegate { ResizeOrb(1); });
            var shrink = orbMenu.Items.Add("Smaller orb", null, delegate { ResizeOrb(-1); });
            orbMenu.Items.Add("Spin orb", null, delegate { core.Spin(1); });
            orbMenu.Items.Add("Orb gallery\u2026", null, delegate { OpenOrbGallery(); });
            if (assistant != null) orbMenu.Items.Add("Dream now", null, delegate { BeginInvoke(new Action(EnterDream)); });
            var music = new ToolStripMenuItem("React to music");
            music.Click += (_, __) => SetMusicReaction(musicReaction == null);
            orbMenu.Items.Add(music);
            orbMenu.Items.Add("Dictate for review", null, delegate { BeginDictation(); });
            AddOrbAttachmentMenu(orbMenu);
            var compare = orbMenu.Items.Add("Compare these", null, delegate { Submit("Compare these"); });
            var remove = orbMenu.Items.Add("Remove file 1", null, delegate { core.RemovePrimaryAttachment(); });
            var removeComparison = orbMenu.Items.Add("Remove file 2", null, delegate { core.RemoveComparisonAttachment(); });
            var removeThird=orbMenu.Items.Add("Remove file 3",null,delegate {ClearOrbAttachment(Hermes.Core.CommandSource.Desktop,2);});
            var removeFourth=orbMenu.Items.Add("Remove file 4",null,delegate {ClearOrbAttachment(Hermes.Core.CommandSource.Desktop,3);});
            orbMenu.Items.Add("Settings", null, delegate {
                minimalBox.Checked = false;
                settingsButton.PerformClick();
            });
            // One continuous rounded silhouette instead of a separate disc and toolbar.
            Paint += delegate(object sender, PaintEventArgs e) {
                if (!orbActive || ClientSize.Width < 8 || ClientSize.Height < 8) return;
                var bounds = Rectangle.Inflate(ClientRectangle,-1,-1);
                using (var outline = Glass.Round(bounds,ScalePixels(34)))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    if (SystemInformation.HighContrast)
                        e.Graphics.DrawPath(SystemPens.WindowText,outline);
                    else Glass.Rim(e.Graphics,outline,bounds,HermesTheme.Current.Light,145,Math.Max(1,DeviceDpi/96f));
                }
            };
            Layout += delegate { if (orbActive) LayoutOrb(); };
            DpiChanged += delegate
            {
                SetOrbCaptionFont();
                if (!orbActive || pendingOrbFit) return;
                pendingOrbFit = true;
                BeginInvoke(new Action(() =>
                {
                    pendingOrbFit = false;
                    if (!orbActive || closing || WindowState != FormWindowState.Normal) return;
                    var size = OrbWindowSize();
                    // Keep the original point under the pointer across scale boundaries.
                    // Clamping here causes a jump back to the first monitor. Clamp on release.
                    Bounds = draggingOrb ? HeldOrbBounds(Cursor.Position,dragAnchor,size) :
                        FitWindow(new Rectangle(Left + (Width - size.Width) / 2, Top, size.Width, size.Height),
                            Screen.FromControl(this).WorkingArea);
                    LayoutOrb();
                }));
            };
            var sound = new ToolStripMenuItem("Mute sound");
            sound.Click += delegate { mute.Checked = !mute.Checked; };
            orbMenu.Items.Add(sound);
            var microphone = new ToolStripMenuItem("Mute microphone");
            microphone.Click += delegate { microphoneMute.Checked = !microphoneMute.Checked; };
            orbMenu.Items.Add(microphone);
            var handsFree = orbMenu.Items.Add("Hands-free follow-ups") as ToolStripMenuItem;
            handsFree.Click += delegate {
                if (assistant == null) return;
                try {
                    var next = assistant.EditPreferences();
                    next.HandsFree = !next.HandsFree;
                    assistant.Apply(next);
                    if (!next.HandsFree) { followUps = 0; CancelVoice(); ApplyVoiceSettings(); }
                } catch (Exception error) {
                    if (!Program.IsStorageError(error)) throw;
                    MessageBox.Show(this, "Could not save your follow-up preference.", RoninIdentity.Display);
                }
            };
            orbMenu.Items.Add("Open Work chat", null, delegate { ShowWorkChat(); });
            orbMenu.Items.Add("Show mini-player", null, delegate { minimalBox.Checked = false; });
            orbMenu.Items.Add("Stop listening", null, delegate {
                wakeEnabled = false;
                minimalBox.Checked = false;
                SavePlayerOptions();
                CancelVoice();
                ApplyVoiceSettings();
            });
            orbMenu.Items.Add(new ToolStripSeparator());
            orbMenu.Items.Add("Minimise to taskbar", null, delegate { WindowState = FormWindowState.Minimized; });
            orbMenu.Items.Add("Exit " + RoninIdentity.Spoken, null, delegate { Close(); });
            orbMenu.Opening += delegate {
                music.Checked = musicReaction != null;
                sound.Checked = mute.Checked;
                microphone.Checked = microphoneMute.Checked;
                handsFree.Enabled = assistant != null;
                handsFree.Checked = assistant != null && assistant.Preferences.HandsFree;
                grow.Enabled = orbSize < 236;
                shrink.Enabled = orbSize > 84;
                compare.Visible = core.AttachmentCount>=2;
                removeThird.Visible=orbFiles[2]!=null;
                removeFourth.Visible=orbFiles[3]!=null;
                remove.Visible = core.HasPrimaryAttachment;
                remove.Text = core.AttachmentCount>=2 ? "Remove file 1" : "Remove attached file";
                removeComparison.Visible = core.HasComparisonAttachment;
            };
            core.MouseDown += (_, e) => {
                if (e.Button != MouseButtons.Left) return;
                core.Focus();
                BeginOrbPress(core);
                core.SetPointerState(true, false);
                if (orbActive) orbHoldTimer.Start();
                else orbVoiceHeld = BeginOrbVoiceCapture();
            };
            orbGrip.MouseDown += (_, e) => {
                if (orbActive && e.Button == MouseButtons.Left) BeginOrbPress(orbGrip);
            };
            MouseDown += (_, e) => {
                if (orbActive && e.Button == MouseButtons.Left) BeginOrbPress(this);
            };
            BindOrbMovement(this);
            BindOrbMovement(core);
            BindOrbMovement(orbGrip);
            core.MouseWheel += (_, e) => {
                if (!orbActive || e.Delta == 0) return;
                if ((ModifierKeys & Keys.Shift) != 0) core.Spin(Math.Sign(e.Delta));
                else ResizeOrb(Math.Sign(e.Delta));
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
            };
            minimalBox.CheckedChanged += delegate { SetOrb(minimalBox.Checked); SavePlayerOptions(); };
            optionsReady = true;
        }

        private void BeginOrbPress(Control origin)
        {
            orbPressOrigin = origin;
            orbPressed = true;
            draggingOrb = false;
            dragStart = Cursor.Position;
            dragWindow = Location;
            dragAnchor = new PointF((dragStart.X-Left)/(float)Math.Max(1,Width),
                (dragStart.Y-Top)/(float)Math.Max(1,Height));
            origin.Capture = true;
        }

        internal static Rectangle HeldOrbBounds(Point cursor, PointF anchor, Size size)
        {
            return new Rectangle(cursor.X-(int)Math.Round(size.Width*anchor.X),
                cursor.Y-(int)Math.Round(size.Height*anchor.Y),size.Width,size.Height);
        }

        private void BindOrbMovement(Control origin)
        {
            origin.MouseMove += delegate {
                if (!orbActive || orbPressOrigin != origin || orbVoiceHeld || !origin.Capture) return;
                Point cursor = Cursor.Position;
                var threshold = SystemInformation.DragSize;
                draggingOrb |= Math.Abs(cursor.X - dragStart.X) >= Math.Max(1, threshold.Width / 2) ||
                    Math.Abs(cursor.Y - dragStart.Y) >= Math.Max(1, threshold.Height / 2);
                if (!draggingOrb) return;
                orbHoldTimer.Stop();
                if (origin == core)
                {
                    core.Cursor = Cursors.SizeAll;
                    core.SetPointerState(true, true);
                }
                var target = HeldOrbBounds(cursor,dragAnchor,Size);
                if (Location != target.Location) Location = target.Location;
            };
            origin.MouseUp += (_, e) => {
                if (e.Button != MouseButtons.Left || orbPressOrigin != origin) return;
                if (orbActive && draggingOrb)
                    Bounds = FitWindow(Bounds, Screen.FromPoint(Cursor.Position).WorkingArea);
                ResetOrbPress();
                origin.Capture = false;
            };
            origin.MouseCaptureChanged += delegate {
                if (orbPressOrigin == origin && !origin.Capture) ResetOrbPress();
            };
        }

        private static IntPtr LoadOrbCursor()
        {
            using (var source = typeof(MainWindow).Assembly.GetManifestResourceStream("Hermes.Pointer.cur"))
            {
                if (source == null) return IntPtr.Zero;
                using (var cursor = new BinaryReader(source))
                {
                    if (cursor.ReadUInt16() != 0 || cursor.ReadUInt16() != 2 || cursor.ReadUInt16() != 1)
                        return IntPtr.Zero;
                    cursor.ReadUInt32();
                    ushort hotX = cursor.ReadUInt16(), hotY = cursor.ReadUInt16();
                    int length = cursor.ReadInt32(), offset = cursor.ReadInt32();
                    if (length < 40 || offset < 22 || (long)offset + length > source.Length)
                        return IntPtr.Zero;
                    source.Position = offset;
                    using (var data = new MemoryStream(length + 4))
                    using (var resource = new BinaryWriter(data))
                    {
                        // A native cursor resource begins with the two hotspot coordinates.
                        resource.Write(hotX);
                        resource.Write(hotY);
                        resource.Write(cursor.ReadBytes(length));
                        return CreateIconFromResourceEx(data.GetBuffer(), (uint)data.Length, false, 0x00030000, 32, 32, 0);
                    }
                }
            }
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr CreateIconFromResourceEx(byte[] resource, uint length, bool icon, uint version,
            int width, int height, uint flags);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyCursor(IntPtr handle);

        private void ResetOrbPress()
        {
            if (!orbPressed) return;
            orbHoldTimer.Stop();
            if (orbActive && draggingOrb)
                orbMoveOffset.Offset(Left - dragWindow.X, Top - dragWindow.Y);
            bool finishVoice = orbVoiceHeld;
            orbPressOrigin = null;
            orbVoiceHeld = false;
            orbPressed = draggingOrb = false;
            core.Cursor = orbCursor ?? Cursors.Hand;
            core.SetPointerState(false, false);
            if (finishVoice) EndOrbVoiceCapture();
        }

        private sealed class OrbCaption : Label
        {
            protected override void WndProc(ref Message message)
            {
                if (message.Msg == 0x84) { message.Result = new IntPtr(-1); return; } // WM_NCHITTEST / HTTRANSPARENT
                base.WndProc(ref message);
            }
        }

        private sealed class OrbDragGrip : Control
        {
            internal OrbDragGrip()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false;
                Cursor = Cursors.SizeAll;
                AccessibleName = "Move minimalist orb";
                AccessibleDescription = "Drag to move the orb without starting the microphone.";
                AccessibleRole = AccessibleRole.Grip;
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                var graphics = args.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float height = Math.Max(2f, 2f * DeviceDpi / 96f);
                Color colour = SystemInformation.HighContrast ? SystemColors.WindowText : HermesTheme.Muted;
                using (var handle = new Pen(colour, height) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    graphics.DrawLine(handle, Width * .24f, Height / 2f, Width * .76f, Height / 2f);
            }
        }

        private Button CreateOrbSizeButton(string label, string name, int direction)
        {
            var button = MakeButton(label, false);
            button.Name = direction > 0 ? "LargerOrb" : "SmallerOrb";
            ((DesktopButton)button).Quiet = true;
            button.AccessibleName = name;
            button.Dock = DockStyle.None;
            button.Visible = false;
            button.Click += (_, __) => ResizeOrb(direction);
            orbTip.SetToolTip(button, name);
            return button;
        }

        private Size OrbWindowSize()
        {
            int diameter = ScalePixels(orbSize);
            return new Size(Math.Max(diameter + 2*OrbMargin, OrbFooterWidth),
                diameter + OrbFooterHeight + 2*OrbMargin);
        }

        private void SetOrbCaptionFont()
        {
            // A pixel font belongs to this monitor, even if Windows' message font came from a higher-DPI screen.
            var previous = orbStatusFont;
            orbStatusFont = HermesTheme.ScreenFont(Font.FontFamily.Name,ScalePixels(11));
            orbStatus.Font = normalViewBox.Font = smallerOrb.Font = largerOrb.Font = orbMicrophone.Font = orbStatusFont;
            if (previous != null) previous.Dispose();
        }

        private int OrbCaptionHeight { get { return Math.Max(ScalePixels(23), CaptionHeight(orbStatus)); } }
        private int OrbActionHeight { get { return Math.Max(ScalePixels(24), CaptionHeight(normalViewBox)); } }
        private int OrbGripHeight { get { return ScalePixels(11); } }
        private int OrbMargin { get { return ScalePixels(5); } }
        private int OrbFooterHeight { get { return OrbCaptionHeight + ScalePixels(16) + OrbActionHeight + OrbGripHeight; } }

        private void ResizeOrbFooter()
        {
            if (!orbActive || closing || Disposing || IsDisposed) return;
            var size = OrbWindowSize();
            Bounds = FitWindow(new Rectangle(Left + (Width - size.Width) / 2, Top, size.Width, size.Height),
                Screen.FromControl(this).WorkingArea);
            LayoutOrb();
        }

        private int OrbFooterWidth
        {
            get
            {
                var format = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                int textWidth;
                using (var graphics = normalViewBox.CreateGraphics())
                    textWidth = TextRenderer.MeasureText(graphics, normalViewBox.Text, normalViewBox.Font, Size.Empty, format).Width;
                int checkbox = textWidth + normalViewBox.Padding.Horizontal + 24 * normalViewBox.DeviceDpi / 96 + 1;
                int resizeControls = 2 * ScalePixels(8) + 2 * ScalePixels(24) + ScalePixels(2) + ScalePixels(3);
                int statusWidth = TextRenderer.MeasureText("Hearing you",orbStatus.Font,Size.Empty,format).Width + ScalePixels(56);
                return Math.Max(Math.Max(ScalePixels(144),statusWidth), resizeControls + checkbox);
            }
        }

        private void ResizeOrb(int direction)
        {
            if (!orbActive) return;
            int size = Math.Max(84, Math.Min(236, orbSize + direction * 16));
            if (size == orbSize) return;
            orbSize = size;
            Size bounds = OrbWindowSize();
            Bounds = FitWindow(new Rectangle(Left + (Width - bounds.Width) / 2, Top, bounds.Width, bounds.Height),
                Screen.FromControl(this).WorkingArea);
            LayoutOrb();
            try { if (workShortcut != null) workShortcut.SaveOrbSize(orbSize); }
            catch (Exception e) { if (!Program.IsStorageError(e)) throw; }
        }

        private void RestoreSavedOrb()
        {
            // A layout restore fires CheckedChanged, but the launch-time
            // mutes are session defaults, not edits to the saved profile.
            optionsReady = false;
            try { minimalBox.Checked = true; }
            finally { optionsReady = true; }
        }

        private void SavePlayerOptions()
        {
            if (!optionsReady || workShortcut == null) return;
            try { workShortcut.SaveOptions(mute.Checked, minimalBox.Checked, wakeEnabled, microphoneMute.Checked); }
            catch (Exception e) { if (!Program.IsStorageError(e)) throw; voiceStatus.Text = "Could not save mini-player preferences."; }
        }

        private void SetOrb(bool enabled)
        {
            if (enabled == orbActive) return;
            if (enabled && (voice == null || launchRequest != null)) { minimalBox.Checked = false; return; }
            if (enabled) SetCompact(true);
            Rectangle targetWorkArea = Screen.FromRectangle(Bounds).WorkingArea;
            float previousDiameter = core.Diameter;
            if (!enabled) ResetOrbPress();
            SuspendLayout();
            try {
                orbActive = enabled;
                SyncMediaMotion();
                core.SetStandalone(enabled);
                if (enabled) {
                    beforeOrb = Bounds;
                    orbMoveOffset = Point.Empty;
                    MinimumSize = Size.Empty;
                    FormBorderStyle = FormBorderStyle.None;
                    root.Visible = false;
                    core.Dock = DockStyle.None;
                    Controls.Add(core);
                    PlaceOrbVolume(this);
                    core.BringToFront();
                    core.ContextMenuStrip = orbMenu;
                    Size size = OrbWindowSize();
                    Bounds = FitWindow(new Rectangle(new Point(beforeOrb.Right - size.Width, beforeOrb.Top), size),
                        Screen.FromRectangle(beforeOrb).WorkingArea);
                    normalViewBox.Checked = false;
                    normalViewBox.Visible = true;
                    orbMicrophone.Visible = true;
                    orbMicrophone.BringToFront();
                    orbGrip.Visible = true;
                    orbGrip.BringToFront();
                    smallerOrb.Visible = largerOrb.Visible = true;
                    normalViewBox.BringToFront();
                    smallerOrb.BringToFront();
                    largerOrb.BringToFront();
                    Text = RoninIdentity.Display + " orb";
                    core.Focus();
                } else {
                    core.Capture = false;
                    orbGrip.Capture = false;
                    orbGrip.Visible = false;
                    normalViewBox.Visible = false;
                    orbMicrophone.Visible = false;
                    smallerOrb.Visible = largerOrb.Visible = false;
                    orbStatus.Visible = false;
                    var oldRegion = Region;
                    Region = null;
                    lastOrbLens = lastOrbFooter = Rectangle.Empty;
                    if (oldRegion != null) oldRegion.Dispose();
                    Point corner = beforeOrb.Location;
                    corner.Offset(orbMoveOffset);
                    core.ContextMenuStrip = null;
                    core.Dock = DockStyle.Fill;
                    orbStack.Controls.Add(core, 0, 0);
                    PlaceOrbVolume(orbStack);
                    FormBorderStyle = FormBorderStyle.Sizable;
                    MinimumSize = MiniPlayerMinimumSize;
                    Bounds = FitWindow(new Rectangle(corner,beforeOrb.Size), targetWorkArea);
                    root.Visible = true;
                    Text = RoninIdentity.Display + " · Mini-player";
                    command.Focus();
                }
            } finally { ResumeLayout(true); }
            TopMost = enabled || pinMini;
            if (!enabled) ApplyShellCaptionPalette();
            core.TransitionFrom(previousDiameter);
            if (!enabled && !wakeEnabled && assistant != null && !assistant.Preferences.HandsFree)
                CancelVoice();
            ApplyVoiceSettings();
            UpdateCoreActivity();
        }

        private void LayoutOrb()
        {
            int footerHeight = OrbFooterHeight;
            int diameter = Math.Min(ClientSize.Width, ClientSize.Height - footerHeight) - 2*OrbMargin;
            if (diameter < 1) return;
            var lens = new Rectangle((ClientSize.Width - diameter) / 2, OrbMargin, diameter, diameter);
            int footerWidth = Math.Min(ClientSize.Width, OrbFooterWidth);
            int footerLeft = (ClientSize.Width - footerWidth) / 2;
            var footer = new Rectangle(footerLeft, lens.Bottom, footerWidth, footerHeight);
            if (lens == lastOrbLens && footer == lastOrbFooter) return;
            lastOrbLens = lens;
            lastOrbFooter = footer;
            int sideInset = ScalePixels(8);
            int buttonWidth = ScalePixels(24);
            int statusHeight = OrbCaptionHeight, railHeight = ScalePixels(16);
            core.Bounds = lens;
            orbMicrophone.Bounds = new Rectangle(footer.Left + sideInset, lens.Bottom, ScalePixels(24), statusHeight);
            orbStatus.Bounds = new Rectangle(orbMicrophone.Right + sideInset, lens.Bottom,
                footer.Right - orbMicrophone.Right - 2 * sideInset, statusHeight);
            orbVolume.Bounds = new Rectangle(footer.Left + sideInset, lens.Bottom + statusHeight, footer.Width - 2 * sideInset, railHeight);
            int actionTop = orbVolume.Bottom;
            int actionHeight = OrbActionHeight;
            smallerOrb.Bounds = new Rectangle(footer.Left + sideInset, actionTop, buttonWidth, actionHeight);
            largerOrb.Bounds = new Rectangle(smallerOrb.Right + ScalePixels(2), actionTop, buttonWidth, actionHeight);
            int labelLeft = largerOrb.Right + ScalePixels(3);
            normalViewBox.Bounds = new Rectangle(labelLeft, actionTop, footer.Right - sideInset - labelLeft, actionHeight);
            int gripWidth = ScalePixels(54);
            orbGrip.Bounds = new Rectangle((ClientSize.Width - gripWidth) / 2, actionTop + actionHeight, gripWidth, OrbGripHeight);
            smallerOrb.Enabled = orbSize > 84;
            largerOrb.Enabled = orbSize < 236;
            using (var outline = Glass.Round(ClientRectangle, ScalePixels(34)))
            {
                var previous = Region;
                Region = new Region(outline);
                if (previous != null) previous.Dispose();
                Invalidate();
            }
        }

        private void UpdateOrbStatus(CoreActivity activity)
        {
            if (!orbActive || orbStatus == null) return;
            string micAction = microphoneMute.Checked ? "Unmute microphone" : "Mute microphone";
            if (orbMicrophone.AccessibleName != micAction)
            {
                orbMicrophone.AccessibleName = micAction;
                orbMicrophone.ForeColor = microphoneMute.Checked ? subdued : accent;
                ((DesktopButton)orbMicrophone).MicOff = microphoneMute.Checked;
                orbMicrophone.Invalidate();
                orbTip.SetToolTip(orbMicrophone, micAction);
            }
            string text;
            var countdown = FocusCaption;
            bool quiet = activity == CoreActivity.Idle || activity == CoreActivity.Wake || activity == CoreActivity.Muted;
            if (countdown != null && quiet) text = countdown;
            else if (microphoneMute.Checked) text = "Mic muted";
            else switch (activity)
            {
                case CoreActivity.Acknowledged: text = "Wake heard"; break;
                case CoreActivity.Listening: text = "Your turn"; break;
                case CoreActivity.Recording: text = "Hearing you"; break;
                case CoreActivity.Thinking: case CoreActivity.Working: text = "Thinking"; break;
                case CoreActivity.Speaking: text = "Speaking"; break;
                case CoreActivity.Wake: text = RoninIdentity.FullWake; break;
                case CoreActivity.Muted: text = "Muted"; break;
                default: text = ""; break;
            }
            if (orbStatus.Text == text && orbStatus.Visible == (text.Length > 0)) return;
            orbStatus.Text = text;
            orbStatus.Visible = text.Length > 0;
            orbStatus.BringToFront();
        }
    }
}
