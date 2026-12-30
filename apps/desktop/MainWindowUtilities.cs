using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Form finder;

        private Form UtilityWindow(string title, Size size)
        {
            var form = new Form {
                Text = title,
                Font = new Font("Segoe UI", 10), StartPosition = FormStartPosition.CenterParent,
                ClientSize = size, BackColor = BackColor, ForeColor = ink, ShowInTaskbar = false,
                MaximizeBox = false, MinimizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog,
                Padding = new Padding(12)
            };
            WindowEntrance.Prepare(form);
            form.SuspendLayout();
            form.AutoScaleDimensions = new SizeF(96, 96);
            form.AutoScaleMode = AutoScaleMode.Dpi;
            form.HandleCreated += delegate { ApplyDarkFrame(form.Handle); };
            return form;
        }

        internal void OpenFind()
        {
            RemoveWelcomeArt();
            if (orbActive) minimalBox.Checked = false;
            if (compact) SetCompact(false);
            if (finder != null && !finder.IsDisposed) { finder.Activate(); return; }
            var form = UtilityWindow("Find in conversation", new Size(444, 108));
            finder = form;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            var field = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Search messages",
                BackColor = surface, ForeColor = ink, MaxLength = 240, Margin = new Padding(3, 8, 6, 3) };
            var previous = MakeButton("Previous", false);
            var next = MakeButton("Next", true);
            var count = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = subdued };
            layout.Controls.Add(field, 0, 0);
            layout.Controls.Add(previous, 1, 0);
            layout.Controls.Add(next, 2, 0);
            layout.Controls.Add(count, 0, 1);
            layout.SetColumnSpan(count, 3);
            form.Controls.Add(layout);
            bool hide = conversation.HideSelection;
            conversation.HideSelection = false;
            Action<int> find = direction => {
                string query = field.Text, content = conversation.Text;
                int selected = -1, seen = 0;
                var hits = new System.Collections.Generic.List<int>();
                if (query.Length != 0)
                    for (int at = 0; at < content.Length; at += query.Length)
                    {
                        at = content.IndexOf(query, at, StringComparison.OrdinalIgnoreCase);
                        if (at < 0) break;
                        if (direction < 0 && at < conversation.SelectionStart) selected = seen;
                        if (direction >= 0 && selected < 0 && (direction == 0 || at > conversation.SelectionStart)) selected = seen;
                        hits.Add(at);
                        seen++;
                    }
                if (seen == 0)
                {
                    count.Text = query.Length == 0 ? "Search the last 15 messages" : "No matches";
                    conversation.Select(conversation.SelectionStart, 0);
                    return;
                }
                if (selected < 0) selected = direction < 0 ? seen - 1 : 0;
                conversation.StopScroll();
                conversation.Select(hits[selected], query.Length);
                conversation.ScrollToCaret();
                count.Text = (selected + 1) + " of " + seen + "   ·   Esc to close";
            };
            field.TextChanged += delegate { find(0); };
            previous.Click += delegate { find(-1); };
            next.Click += delegate { find(1); };
            form.KeyPreview = true;
            form.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Escape) form.Close();
                else if (e.KeyCode == Keys.Enter) find(e.Shift ? -1 : 1);
                else return;
                e.SuppressKeyPress = true;
            };
            form.FormClosed += delegate {
                finder = null;
                if (!conversation.IsDisposed) conversation.HideSelection = hide;
            };
            find(0);
            form.ResumeLayout(true);
            form.Show(this);
            field.Focus();
        }

        internal bool ReportShortcut(Keys key, Control focused)
        {
            return key == Keys.Oemplus && assistant != null && !assistant.Preferences.DisableReportKey &&
                !orbActive && (focused is ButtonBase || focused == conversation || focused == core);
        }

        internal string DiagnosticDraft()
        {
            return string.Join(Environment.NewLine, new[] {
                RoninIdentity.Display + " " + Application.ProductVersion + " · Windows desktop",
                "View: " + (orbActive ? "orb" : compact ? "mini-player" : "dashboard") + " · " + DeviceDpi + " DPI",
                "Last command: " + (lastOutcome.HasValue ? lastOutcome.Value.ToString() : "no result this session"),
                "Local settings: " + (storageAvailable ? "available" : "unavailable"),
                "Microphone: " + (MicrophoneBlocked ? "blocked" : voice == null ? "unavailable" : "permitted"),
                "Speech output: " + (mute != null && mute.Checked ? "muted" : "unmuted"),
                "Background RAM check: " + (watch.Cancelling ? "stopping" : watch.Running ? "running" : "idle"),
                Hermes.Core.InteractionTiming.LatestSpeech(),
                Hermes.Core.InteractionTiming.Summary(),
                "Please help diagnose this issue. Steps and expected behaviour:"
            });
        }

        private void PreviewReport()
        {
            using (var form = UtilityWindow("Bug report preview", new Size(482, 332)))
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 2 };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
                var draft = new TextBox { ReadOnly = true, Multiline = true, Text = DiagnosticDraft(), Dock = DockStyle.Fill,
                    BackColor = surface, ForeColor = ink, ScrollBars = ScrollBars.Vertical, AccessibleName = "Report preview" };
                var info = new Label { Text = "Copy this into ChatGPT and add what went wrong. Nothing is sent automatically.",
                    Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
                var copy = MakeButton("Copy for ChatGPT", true);
                copy.Click += delegate {
                    try { Clipboard.SetText(draft.Text); info.Text = "Copied. Paste into ChatGPT when ready. Nothing sent."; }
                    catch (ExternalException) { info.Text = "Clipboard busy. Select the text and copy manually."; }
                };
                var cancel = MakeButton("Close", false);
                cancel.DialogResult = DialogResult.Cancel;
                form.CancelButton = cancel;
                layout.Controls.Add(draft, 0, 0);
                layout.SetColumnSpan(draft, 2);
                layout.Controls.Add(info, 0, 1);
                layout.SetColumnSpan(info, 2);
                layout.Controls.Add(copy, 0, 2);
                layout.Controls.Add(cancel, 1, 2);
                form.Controls.Add(layout);
                form.ResumeLayout(true);
                form.ShowDialog(this);
            }
        }

        private void PaintSettingsIcon()
        {
            // Keep the original anti-aliased outline, including partially transparent pixels.
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Hermes.Settings.png"))
            using (var artwork = Image.FromStream(stream))
            {
                var image = new Bitmap(artwork);
                var tint = SystemInformation.HighContrast ? SystemColors.WindowText : HermesTheme.Current.Glint;
                for (int y = 0; y < image.Height; y++)
                    for (int x = 0; x < image.Width; x++)
                        image.SetPixel(x, y, Color.FromArgb(image.GetPixel(x, y).A, tint));
                var previous = settingsButton.Image;
                settingsButton.Image = image;
                if (previous != null) previous.Dispose();
            }
        }

        private PaletteWave paletteWave;
        private OrbDesign? colourOverride;

        private void ApplyOrbStyle(OrbDesign design)
        {
            if (paletteWave != null) { paletteWave.Dispose(); paletteWave = null; }
            var target = colourOverride ?? HermesTheme.DefaultColour(design);
            bool changed = core.Colour != target;
            // The floating player reparents the real core outside the hidden
            // dashboard. Bound its effect to the lens, never the desktop.
            Control surfaceToCover = orbActive ? (Control)core : root;
            if ((changed || core.Design != design || core.Triangle != (colourOverride == OrbDesign.Classic)) &&
                core.Visible && surfaceToCover.Visible && surfaceToCover.Parent == this &&
                surfaceToCover.Width > 0 && surfaceToCover.Height > 0 &&
                (long)surfaceToCover.Width * surfaceToCover.Height <= 10000000 &&
                DesktopButton.SurfaceMotionEnabled && (assistant == null || !assistant.Preferences.ReduceMotion))
            {
                try { paletteWave = new PaletteWave(surfaceToCover, core, HermesTheme.ForColour(target)); }
                catch (ArgumentException) { }
                catch (ExternalException) { }
                // A large monitor can exhaust the optional bitmap allocation.
                // A style change is still usable without the effect.
                catch (OutOfMemoryException) { }
            }
            // A pinned colour or a shared palette still has a new shape to
            // reveal, but the transcript and icon do not need rebuilding.
            if (!changed)
            {
                HermesTheme.Select(design,colourOverride);
                core.SetDesign(design, colourOverride);
                if (workPanel != null && !workPanel.IsDisposed) workPanel.Orb.SetDesign(design,colourOverride);
                StartPaletteWave();
                return;
            }
            var previous = HermesTheme.Current;
            HermesTheme.Select(design, colourOverride);
            core.SetDesign(design, colourOverride);
            var oldIcon = icon;
            icon = CoreGraphic.CreateIcon();
            Icon = tray.Icon = icon;
            SyncDialogIcons(this, EventArgs.Empty);
            oldIcon.Dispose();
            if (SystemInformation.HighContrast) return;

            subdued = Paper.Note;
            surface = Paper.Control;
            border = HermesTheme.Line;
            accent = accentFill = HermesTheme.Amber;
            highlight = HermesTheme.ActionInk;
            PaintTimerFace();
            PaintSettingsIcon();
            RecolourControls(this, previous);
            if (workPanel != null && !workPanel.IsDisposed)
            {
                workPanel.Orb.SetDesign(design, colourOverride);
                RecolourControls(workPanel, previous);
            }
            RecolourTranscript(previous);
            StartPaletteWave();
            Invalidate(true);
        }

        private void RecolourTranscript(HermesTheme.Palette previous)
        {
            // A colour change doesn't alter line breaks, paragraph indents or
            // the zoom. Reflowing the entire chat for every change stalls long
            // conversations, particularly on the high-DPI monitor.
            int offset=0, start=conversation.SelectionStart, length=conversation.SelectionLength;
            var scroll=conversation.ScrollPosition;
            bool follow=length==0 && conversation.IsFollowingLatest;
            bool updated=false;
            foreach(var run in transcriptStyles)
            {
                var heading=previous.Translate(run.HeadingColor,HermesTheme.Current);
                var body=previous.Translate(run.BodyColor,HermesTheme.Current);
                if(heading!=run.HeadingColor || body!=run.BodyColor)
                {
                    if(!updated)conversation.StopScroll();
                    updated=true;
                    if(heading!=run.HeadingColor && run.HeadingLength>0)
                    {
                        conversation.Select(offset,run.HeadingLength);
                        conversation.SelectionColor=heading;
                    }
                    if(body!=run.BodyColor && run.Length>run.HeadingLength)
                    {
                        conversation.Select(offset+run.HeadingLength,run.Length-run.HeadingLength);
                        conversation.SelectionColor=body;
                    }
                    run.HeadingColor=heading;
                    run.BodyColor=body;
                }
                offset+=run.Length;
            }
            if(updated)
            {
                conversation.ClearUndo();
                RestoreTranscriptPosition(follow,scroll,start,length);
            }
        }

        private void StartPaletteWave()
        {
            if (paletteWave == null) return;
            paletteWave.Disposed += delegate(object sender, EventArgs args) {
                if (sender == paletteWave) paletteWave = null;
            };
            paletteWave.Begin(this);
        }

        // Repaint the existing controls in place, including hidden mini-player
        // controls. Recreating them would interrupt speech and lose the draft.
        private static void RecolourControls(Control parent, HermesTheme.Palette previous)
        {
            var next = HermesTheme.Current;
            var button = parent as DesktopButton;
            if (button != null) button.Recolour(previous);
            var foreground = previous.Translate(parent.ForeColor, next);
            var background = previous.Translate(parent.BackColor, next);
            if (parent.ForeColor != foreground) parent.ForeColor = foreground;
            if (parent.BackColor != background) parent.BackColor = background;
            foreach (Control child in parent.Controls) RecolourControls(child, previous);
        }

        private ToolStripMenuItem orbColours;
        private static readonly string[] ColourNames = { "Match orb style", "Gold", "Triangle", "Purple", "Blue", "Tide" };

        private void ChooseAppearance(OrbDesign design, OrbDesign? colour)
        {
            if (core.Design == design && colourOverride == colour) return;
            colourOverride = colour;
            if (core.Design != design || HermesTheme.PinnedColour != colour)
                ApplyOrbStyle(design);
            RefreshActivityLabel();
            RefreshGalleryChoice();
            foreach (ToolStripMenuItem entry in orbStyles.DropDownItems)
                entry.Checked = entry == orbStyles.DropDownItems[(int)design];
            foreach (ToolStripMenuItem entry in orbColours.DropDownItems)
                entry.Checked = entry == orbColours.DropDownItems[colour.HasValue ? (int)colour.Value+1 : 0];
            try
            {
                if (settings == null) ShowState("Appearance changed for this session only");
                else
                {
                    settings.SaveAppearance(design, colour);
                    SyncLauncherIcon();
                }
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                ShowState("Appearance changed for this session only");
            }
        }

        private ToolStripItemCollection SettingsGroup(string name)
        {
            var item = new ToolStripMenuItem(name) { DropDown = HermesTheme.Menu() };
            settingsMenu.Items.Add(item);
            return item.DropDownItems;
        }

        private void AddOrbStyleMenu(ToolStripItemCollection effects)
        {
            var styles = new ToolStripMenuItem("Orb style") { DropDown = HermesTheme.Menu() };
            orbStyles = styles;
            var names = StyleNames;
            effects.Add(styles);
            for (int i = 0; i < names.Length; i++)
            {
                var design = (OrbDesign)i;
                var item = new ToolStripMenuItem(names[i]) { Checked = core.Design == design };
                styles.DropDownItems.Add(item);
                item.Click += delegate { ChooseAppearance(design, colourOverride); };
            }

            var colours = new ToolStripMenuItem("Orb colour") { DropDown = HermesTheme.Menu() };
            effects.Add(colours);
            orbColours = colours;
            var labels = ColourNames;
            for (int i = 0; i < labels.Length; i++)
            {
                OrbDesign? choice = i == 0 ? null : (OrbDesign?)(i - 1);
                var item = new ToolStripMenuItem(labels[i]) { Checked = colourOverride == choice };
                colours.DropDownItems.Add(item);
                item.Click += delegate { ChooseAppearance(core.Design, choice); };
            }
        }

        private void AddEmotionMenu(ToolStripItemCollection effects)
        {
            var moods = new ToolStripMenuItem("Emotion orb") { DropDown = HermesTheme.Menu() };
            effects.Add(moods);
            foreach (int tone in CoreGraphic.Emotions)
            {
                var item = new ToolStripMenuItem(CoreGraphic.EmotionName(tone)) {
                    AccessibleDescription = "Preview this emotion on the orb"
                };
                item.Click += delegate { core.ShowEmotion(tone); };
                moods.DropDownOpening += delegate { item.Checked = core.Emotion == tone; };
                moods.DropDownItems.Add(item);
            }
            moods.DropDownItems.Add(new ToolStripSeparator());
            var reset = new ToolStripMenuItem("Neutral") { AccessibleDescription = "Restore the selected orb style" };
            reset.Click += delegate { core.ShowEmotion(CoreGraphic.Neutral); };
            moods.DropDownOpening += delegate { reset.Checked = core.Emotion == CoreGraphic.Neutral; };
            moods.DropDownItems.Add(reset);
        }

        private void AddSettingsHeading(string text)
        {
            settingsMenu.Items.Add(new ToolStripLabel(text.ToUpperInvariant()) {
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(0, 5, 0, 2)
            });
        }

        private void StyleSettingsMenu()
        {
            settingsMenu.AccessibleName = RoninIdentity.Spoken + " settings";
            if (SystemInformation.HighContrast) return;
            // WinForms can leave a popup's graphics at the first display's
            // DPI. Size the text in pixels from the owning window at open.
            int fontDpi=0;
            Font caption=null,body=null;
            settingsMenu.Disposed += delegate {
                if(caption!=null)caption.Dispose();
                if(body!=null)body.Dispose();
            };
            // Retain WinForms navigation and child menus. On shorter monitors
            // reduce padding first, so daily tools and Help stay reachable.
            settingsMenu.Opening+=delegate {
                var area=Screen.FromControl(this).WorkingArea;
                if(fontDpi!=DeviceDpi)
                {
                    var oldCaption=caption;
                    var oldBody=body;
                    fontDpi=DeviceDpi;
                    body=new Font("Segoe UI",10f*fontDpi/72f,GraphicsUnit.Pixel);
                    caption=new Font("Segoe UI Semibold",8.5f*fontDpi/72f,GraphicsUnit.Pixel);
                    settingsMenu.Font=body;
                    foreach(ToolStripItem item in settingsMenu.Items)
                        if(item is ToolStripLabel)item.Font=caption;
                    if(oldCaption!=null)oldCaption.Dispose();
                    if(oldBody!=null)oldBody.Dispose();
                }
                int pixel=Math.Max(1,DeviceDpi/96);
                int inset=Math.Max(2,ScalePixels(5));
                int available=(area.Height-ScalePixels(60))/Math.Max(1,settingsMenu.Items.Count);
                int pad=Math.Max(0,Math.Min(inset,(available-settingsMenu.Font.Height-5)/2));
                settingsMenu.Padding=new Padding(inset,inset,inset,inset);
                settingsMenu.MinimumSize=Size.Empty;
                settingsMenu.BackColor=Paper.Card;
                foreach(ToolStripItem row in settingsMenu.Items)
                {
                    bool heading=row is ToolStripLabel;
                    row.Padding=new Padding(ScalePixels(15),heading?pad+pixel:pad,ScalePixels(27),pad);
                    if(heading)
                    {
                        // A real ToolStrip item sets the menu's measured width.
                        // A minimum on the popup alone leaves its hit targets short.
                        row.AutoSize=false;
                        row.Size=new Size(Math.Min(area.Width-12,ScalePixels(258)),row.Font.Height+pad*2+pixel*3);
                    }
                    row.Margin=Padding.Empty;
                }
            };
            // Draw small monochrome Windows glyphs in the existing check gutter.
            // The two checkbox rows retain the full gutter for their state.
            var icons = new System.Collections.Generic.Dictionary<string,string> {
                { "Voice settings", "\uE720" }, { "Assistant settings", "\uE713" }, { "Audio controls", "\uE767" },
                { "Find a setting…", "\uE721" }, { "Orb gallery…", "\uE91B" }, { "Orb effects", "\uE790" },
                { "Daily tools", "\uE787" }, { "Music and movies", "\uE8D6" }, { "Film protocols", "\uE8B2" },
                { "Dream & startup", "\uE708" }, { "Local tools", "\uE90F" }, { "Change app shortcut", "\uE8A7" },
                { RoninIdentity.About, "\uE946" }, { "Support and shortcuts", "\uE9D9" },
                { "Preview bug report…", "\uE90A" },
                { "Personal tools…", "\uE77B" }, { "Controls / Functions", "\uE9E9" }
            };
            foreach (ToolStripItem item in settingsMenu.Items)
            {
                string icon;
                if (icons.TryGetValue(item.Text, out icon)) item.Tag = icon;
            }
            settingsMenu.Opening += delegate {
                foreach (ToolStripItem item in settingsMenu.Items)
                    if (item is ToolStripLabel) item.ForeColor = Paper.Note;
            };
        }

        private void ShowAbout()
        {
            using (var form = UtilityWindow(RoninIdentity.About, new Size(692, 632)))
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 2 };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
                var title = MakeLabel(form,RoninIdentity.Display + "    ·    " + Application.ProductVersion,
                    16,FontStyle.Bold,Paper.Title,ContentAlignment.MiddleLeft);
                layout.Controls.Add(title, 0, 0);
                layout.SetColumnSpan(title, 2);
                AddGuide(layout, form);
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
                var label = new Label { Text = "Emotion orb", Dock = DockStyle.Fill, ForeColor = Paper.Note,
                    TextAlign = ContentAlignment.MiddleLeft };
                layout.Controls.Add(label, 0, 3);
                layout.Controls.Add(new Label { Text = "Choose a mood to preview it on your orb.", Dock = DockStyle.Fill,
                    ForeColor = subdued, TextAlign = ContentAlignment.MiddleLeft }, 1, 3);
                var gallery = new TableLayoutPanel { Name = "MoodGallery", Dock = DockStyle.Fill, Margin = Padding.Empty,
                    RowCount = 1, ColumnCount = CoreGraphic.Emotions.Length };
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 95));
                layout.Controls.Add(gallery, 0, 4);
                layout.SetColumnSpan(gallery, 2);
                foreach (int tone in CoreGraphic.Emotions)
                {
                    gallery.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / CoreGraphic.Emotions.Length));
                    var tile = new MoodButton { Text = CoreGraphic.EmotionName(tone), Dock = DockStyle.Fill,
                        FlatStyle = FlatStyle.Flat, TextImageRelation = TextImageRelation.ImageAboveText,
                        AccessibleDescription = "Preview this mood on the main orb", Margin = new Padding(2) };
                    tile.FlatAppearance.BorderSize = 0;
                    tile.FlatAppearance.MouseOverBackColor = surface;
                    tile.FlatAppearance.MouseDownBackColor = border;
                    tile.Click += delegate { core.ShowEmotion(tone); form.Close(); };
                    gallery.Controls.Add(tile);
                    if (SystemInformation.HighContrast) continue;
                    var preview = new CoreGraphic(HermesTheme.ForColour(OrbDesign.Gold).Accent, border) { BackColor = Color.Black };
                    preview.SetDesign(core.Design, colourOverride);
                    preview.SetActivity(CoreActivity.Idle, true);
                    preview.ShowEmotion(tone);
                    form.Shown += delegate {
                        int size = Math.Max(1, Math.Min(tile.Width - 8, tile.Height - tile.Font.Height - 10));
                        preview.Size = new Size(size, size);
                        var frame = new Bitmap(size, size);
                        tile.Image = frame;
                        preview.DrawToBitmap(frame, preview.ClientRectangle);
                    };
                    tile.Disposed += delegate { preview.Dispose(); if (tile.Image != null) tile.Image.Dispose(); };
                }
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
                var close = MakeButton("Close", false);
                close.DialogResult = DialogResult.Cancel;
                layout.Controls.Add(close, 0, 5);
                form.CancelButton = close;
                form.Controls.Add(layout);
                form.ResumeLayout(true);
                form.ShowDialog(this);
            }
        }

        private void AddUtilityMenu()
        {
            ((ToolStripMenuItem)settingsMenu.Items.Add(RoninIdentity.About, null, delegate { ShowAbout(); })).ShortcutKeyDisplayString = "F1";
            var support = SettingsGroup("Support and shortcuts");
            support.Add("Technical details", null, delegate {
                var prefs = assistant == null ? null : assistant.Preferences;
                string route = prefs == null ? "Unavailable" : "Automatic · local Ollama";
                MessageBox.Show(this, RoninIdentity.Display + "  " + Application.ProductVersion + Environment.NewLine +
                    Application.ExecutablePath + Environment.NewLine +
                    "Profile · " + (assistant == null ? "Unavailable" : assistant.DataDirectory) + Environment.NewLine +
                    "Local chat · " + route + Environment.NewLine +
                    (prefs == null ? "Speech unavailable" : Hermes.Platform.WindowsVoice.ActiveProfile(prefs.Voice)) + Environment.NewLine +
                    "Output · " + (output == null ? "Unavailable" : output.Device), RoninIdentity.About, MessageBoxButtons.OK);
            });
            ((ToolStripMenuItem)support.Add("Find in conversation", null, delegate { OpenFind(); })).ShortcutKeyDisplayString = "Ctrl+F";
            settingsMenu.Items.Add("Preview bug report…", null, delegate { PreviewReport(); });
            if (assistant == null) return;
            var key = new ToolStripMenuItem("Enable = on dashboard controls") { Checked = !assistant.Preferences.DisableReportKey };
            key.Click += delegate {
                try
                {
                    var prefs = assistant.EditPreferences();
                    prefs.DisableReportKey = key.Checked;
                    assistant.Apply(prefs);
                    if (!prefs.LocalPlanning) CancelSessionPlan();
                    key.Checked = !prefs.DisableReportKey;
                }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error)) throw;
                    ShowState("Shortcut setting could not be saved");
                }
            };
            support.Add(key);
        }
    }
}
