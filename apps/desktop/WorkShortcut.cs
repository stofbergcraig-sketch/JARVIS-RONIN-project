using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed class WorkShortcut
    {
        // /work/ redirects to a marketing page. The user chooses Work on the
        // signed-in home page. Only a saved conversation is a direct deep link.
        internal const string DefaultAddress = "https://chatgpt.com/";
        internal const string FileName = "work-shortcut.txt";
        internal const string TemporaryName = "work-shortcut.pending";
        internal const string OptionsFile = "player-options.txt", OptionsPending = "player-options.pending";
        internal const string OrbSizeFile = "orb-size.txt", OrbSizePending = "orb-size.pending";
        private const int WakeFlag = 4;
        private const int MicrophoneMuteFlag = 8;
        internal int Options() {
            string path=Path.Combine(directory, OptionsFile);
            int flags;
            return File.Exists(path) && new FileInfo(path).Length <= 4 && int.TryParse(File.ReadAllText(path),out flags) && flags>=0 && flags<=15 ? flags : 0;
        }
        internal static bool WakeEnabled(int flags) { return (flags & WakeFlag) != 0; }
        internal static bool MicrophoneMuted(int flags) { return (flags & MicrophoneMuteFlag) != 0; }
        internal void SaveOptions(bool mute, bool orb, bool wake = false, bool muteMicrophone = false) {
            int flags = (mute ? 1 : 0) | (orb ? 2 : 0) | (wake ? WakeFlag : 0) | (muteMicrophone ? MicrophoneMuteFlag : 0);
            WriteSetting(Path.Combine(directory,OptionsFile), OptionsPending, flags.ToString(CultureInfo.InvariantCulture));
        }
        internal int OrbSize()
        {
            var path = Path.Combine(directory, OrbSizeFile);
            int size;
            return File.Exists(path) && new FileInfo(path).Length <= 4 && int.TryParse(File.ReadAllText(path), out size)
                && size >= 84 && size <= 236 ? size : 116;
        }
        internal void SaveOrbSize(int size)
        {
            WriteSetting(Path.Combine(directory, OrbSizeFile), OrbSizePending, size.ToString(CultureInfo.InvariantCulture));
        }
        internal const string PositionName = "work-button-position.txt";
        internal const string TemporaryPositionName = "work-button-position.pending";
        internal const string MiniFile = "mini-window.txt", VoiceFile = "voice-window.txt", WindowPending = "window.pending";
        private static readonly Regex ConversationPath = new Regex(
            @"\A/(?:(?:work/)?(?:g/[a-zA-Z0-9_-]+/)?c/|work/(?:chats|threads)/)[a-zA-Z0-9_-]+/?\z", RegexOptions.CultureInvariant);
        private readonly string directory;

        internal WorkShortcut(string directory) { this.directory = directory; }

        internal static string Validate(string text)
        {
            Uri address;
            if (string.IsNullOrWhiteSpace(text) || text.Length > 2048 ||
                !Uri.TryCreate(text.Trim(), UriKind.Absolute, out address) ||
                !string.Equals(address.IdnHost, "chatgpt.com", StringComparison.OrdinalIgnoreCase) ||
                address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || address.UserInfo.Length != 0 ||
                !ConversationPath.IsMatch(address.AbsolutePath))
                throw new ArgumentException("Paste the address of an open ChatGPT Work conversation.");
            return address.GetLeftPart(UriPartial.Path);
        }

        internal string Load()
        {
            string path = Path.Combine(directory, FileName);
            if (!File.Exists(path))
                return null;
            if (new FileInfo(path).Length > 2048)
                throw new InvalidDataException("The saved Work address is too long.");
            return Validate(File.ReadAllText(path));
        }

        internal void Save(string text)
        {
            string path = Path.Combine(directory, FileName);
            if (string.IsNullOrWhiteSpace(text))
            {
                File.Delete(path);
                return;
            }
            WriteSetting(path, TemporaryName, Validate(text));
        }

        internal Point? LoadPosition()
        {
            string path = Path.Combine(directory, PositionName);
            if (!File.Exists(path) || new FileInfo(path).Length > 64)
                return null;
            string[] coordinates = File.ReadAllText(path).Trim().Split(',');
            int x, y;
            if (coordinates.Length != 2 ||
                !int.TryParse(coordinates[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) ||
                !int.TryParse(coordinates[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ||
                x < -100000 || x > 100000 || y < -100000 || y > 100000)
                return null;
            return new Point(x, y);
        }

        internal void SavePosition(Point position)
        {
            string value = string.Format(CultureInfo.InvariantCulture, "{0},{1}", position.X, position.Y);
            WriteSetting(Path.Combine(directory, PositionName), TemporaryPositionName, value);
        }

        internal Rectangle LoadWindow(bool live)
        {
            string path = Path.Combine(directory, live ? VoiceFile : MiniFile);
            if (!File.Exists(path) || new FileInfo(path).Length > 96) return Rectangle.Empty;
            var fields = File.ReadAllText(path).Split(',');
            if (fields.Length != 4) return Rectangle.Empty;
            var values = new int[4];
            for (var i = 0; i < values.Length; i++)
                if (!int.TryParse(fields[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]) ||
                    values[i] < -100000 || values[i] > 100000) return Rectangle.Empty;
            return values[2] < 1 || values[3] < 1 || values[2] > 32768 || values[3] > 32768 ? Rectangle.Empty :
                new Rectangle(values[0],values[1],values[2],values[3]);
        }

        internal void SaveWindow(bool live, Rectangle bounds)
        {
            WriteSetting(Path.Combine(directory, live ? VoiceFile : MiniFile), WindowPending,
                string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", bounds.X,bounds.Y,bounds.Width,bounds.Height));
        }

        private void WriteSetting(string path, string temporaryName, string value)
        {
            Directory.CreateDirectory(directory);
            string pending = Path.Combine(directory, temporaryName);
            File.Delete(pending);
            try
            {
                File.WriteAllText(pending, value);
                if (File.Exists(path))
                    File.Replace(pending, path, null);
                else
                    File.Move(pending, path);
            }
            finally { File.Delete(pending); }
        }

        internal static bool Open(string address)
        {
            try
            {
                new WindowsLocalTools().Launch(Capability.Website, address, CancellationToken.None);
                return true;
            }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }

    internal sealed class WorkShortcutDialog : Form
    {
        internal WorkShortcutDialog(WorkShortcut shortcut, Action changed, string current=null)
        {
            string offered=current==null?null:WorkShortcut.Validate(current);
            Text = "Link a Work conversation";
            WindowEntrance.Prepare(this);
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(565, 242);
            MinimumSize = new Size(505, 270);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            Font = new Font("Segoe UI", 10f);
            bool highContrast = SystemInformation.HighContrast;
            BackColor = highContrast ? SystemColors.Window : Paper.Ground;
            ForeColor = highContrast ? SystemColors.WindowText : Paper.Ink;
            var rows = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16,12,16,12)
            };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            rows.Controls.Add(new Label
            {
                Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(3,3,3,8),
                Text = offered==null ?
                    "Choose Work in ChatGPT. Paste a conversation address here. Save a blank address to unlink. Your open page stays in place." :
                    "Choose Use open chat or paste a conversation address. Check the link before saving. Save a blank address to unlink."
            }, 0, 0);
            var address = new TextBox { Dock = DockStyle.Fill, MaxLength = 2048, AccessibleName = "Work conversation address" };
            PlannerStyle.Field(address);
            var status = new Label { Dock = DockStyle.Fill, AccessibleName = "Work link status", AutoEllipsis = true, ForeColor = highContrast ? SystemColors.WindowText : Paper.Note };
            try { address.Text = shortcut.Load() ?? ""; }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error)) throw;
                status.Text = "The saved link couldn't be read. Paste a fresh Work address.";
            }
            rows.Controls.Add(address, 0, 1);
            // A wrapping flow row could place Cancel entirely below the clip
            // when a native button scaled for a second time on the primary display.
            var buttons = new TableLayoutPanel { Dock=DockStyle.Fill, Margin=Padding.Empty, ColumnCount=3, RowCount=1 };
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,46));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,28));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,26));
            var open = new DesktopButton { Text = offered==null?"Open ChatGPT Work":"Use open chat", Dock = DockStyle.Fill };
            open.Click += delegate
            {
                if(offered!=null)
                {
                    address.Text=offered;
                    status.Text="Check the address, then choose Save link.";
                    address.Focus();
                    return;
                }
                if (!WorkShortcut.Open(WorkShortcut.DefaultAddress))
                    status.Text = "Windows couldn't open your default browser.";
            };
            var save = new DesktopButton { Text = "Save link", Dock = DockStyle.Fill };
            save.Click += delegate
            {
                try
                {
                    shortcut.Save(address.Text);
                    changed();
                    DialogResult = DialogResult.OK;
                }
                catch (ArgumentException error) { status.Text = error.Message; }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error)) throw;
                    status.Text = "Couldn't save the link on this PC.";
                }
            };
            var close = new DesktopButton { Text = "Cancel", Dock = DockStyle.Fill, DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(open,0,0);
            buttons.Controls.Add(save,1,0);
            buttons.Controls.Add(close,2,0);
            rows.Controls.Add(buttons, 0, 3);
            rows.Controls.Add(status, 0, 2);
            Controls.Add(rows);
            ResumeLayout(true);
            AcceptButton = save;
            CancelButton = close;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MainWindow.ApplyDarkFrame(Handle);
        }
    }
}
