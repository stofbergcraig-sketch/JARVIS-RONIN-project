using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            try { MemoryBudget.Install(); }
            catch (System.ComponentModel.Win32Exception error)
            {
                MessageBox.Show("Windows could not apply the memory limits (error " + error.NativeErrorCode +
                    "). Start RONIN directly from its folder. If this continues, check your Windows app restrictions.",
                    RoninIdentity.Display, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            SetCurrentProcessExplicitAppUserModelID(RoninIdentity.ShellId);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool review = Array.Exists(args, argument => string.Equals(argument, "--review-profile", StringComparison.OrdinalIgnoreCase));
            bool startInWorkPanel = Array.Exists(args, argument => string.Equals(argument, "--work-panel", StringComparison.OrdinalIgnoreCase));
            string data = Environment.GetEnvironmentVariable("HERMES_DATA_DIR");
            bool defaultMini = args.Length == 0 && string.IsNullOrWhiteSpace(data);
            review |= defaultMini;
            if (string.IsNullOrWhiteSpace(data))
                data = DefaultProfile(review);
            try
            {
                data = ValidateDataDirectory(data);
            }
            catch (Exception error)
            {
                if (!IsStorageError(error))
                    throw;
                MessageBox.Show("Choose a local data directory on a fixed drive.", RoninIdentity.Display,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // One settings owner per Windows session and data directory.
            bool ownsInstance;
            using (var instance = new Mutex(true, InstanceName(data), out ownsInstance))
            {
                if (!ownsInstance)
                {
                    MessageBox.Show(RoninIdentity.Display + " is already running. Open it from the notification area.", RoninIdentity.Display,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try { Run(data, review, startInWorkPanel, Array.Exists(args, argument => argument == "--live"), Array.Exists(args, argument => argument == "--mini") || defaultMini); }
                finally { instance.ReleaseMutex(); }
            }
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            ExactSpelling = true)]
        [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        private static string DefaultProfile(bool review)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "RONIN Community");
        }

        internal static string ValidateLocalDirectory(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length < 3 || path[1] != ':' ||
                (path[2] != '\\' && path[2] != '/') || path.IndexOf(':', 2) >= 0)
                throw new ArgumentException("The data directory must use an absolute drive path.");

            string fullPath = Path.GetFullPath(path);
            string root = Path.GetPathRoot(fullPath);
            if (fullPath.Length <= root.Length || new DriveInfo(root).DriveType != DriveType.Fixed)
                throw new ArgumentException("The data directory must be below a local fixed drive.");
            fullPath = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // Check ancestors first so an existing junction or symlink is never followed.
            var ancestors = new Stack<DirectoryInfo>();
            for (var directory = new DirectoryInfo(fullPath); directory.Parent != null; directory = directory.Parent)
                ancestors.Push(directory);
            foreach (var directory in ancestors)
                RejectReparsePoint(directory.FullName);
            return fullPath;
        }

        internal static string ValidateDataDirectory(string path)
        {
            string fullPath = ValidateLocalDirectory(path);
            foreach (var file in new[] { WorkShortcut.OrbSizeFile, WorkShortcut.OrbSizePending, "settings.db", "settings.db-journal", "settings.db-wal",
                "settings.db-shm", "events.log", "events.previous.log", "events.lock", RecordedVoice.FileName, RecordedVoice.PendingName, RecordedVoice.AppReplyName, RecordedVoice.TaskReplyName, WorkShortcut.FileName, WorkShortcut.TemporaryName, WorkShortcut.PositionName, WorkShortcut.TemporaryPositionName, WorkShortcut.MiniFile, WorkShortcut.VoiceFile, WorkShortcut.WindowPending, WorkShortcut.OptionsFile, WorkShortcut.OptionsPending, SoundtrackProfile.FileName, SoundtrackProfile.Pending, "saved-music.bin", "SiteWatchBrowser", "WorkBrowser" })
                RejectReparsePoint(Path.Combine(fullPath, file));
            return fullPath;
        }

        private static void RejectReparsePoint(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException("Reparse points are outside the local data directory policy.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        private static string InstanceName(string data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(data.ToUpperInvariant()));
                // Coordinate with a previous release using the same settings directory.
                return @"Local\Kronos-" + BitConverter.ToString(digest).Replace("-", "");
            }
        }

        private static void Run(string data, bool review, bool startInWorkPanel, bool startLive, bool startMini)
        {
            var log = new RedactedLog(data);
            SettingsStore settings = null;
            bool ramAllowed = false;
            try
            {
                bool firstRun = !File.Exists(Path.Combine(data, "settings.db"));
                settings = new SettingsStore(data);
                ramAllowed = settings.RamAllowed;
                if (firstRun && (review || Environment.GetEnvironmentVariable("HERMES_REVIEW_DEFAULT_VOICE") == "1"))
                {
                    var initial = settings.GetAssistantPreferences();
                    initial.ReadTypedReplies = true;
                    initial.VoiceRate = -1;
                    initial.VoicePitch = -1;
                    settings.SaveAssistantPreferences(initial);
                }
            }
            catch (Exception error)
            {
                if (!IsStorageError(error))
                    throw;
                if (settings != null)
                    settings.Dispose();
                settings = null;
                log.Write(Guid.Empty, LogEvent.SettingsUnavailable);
            }

            var windows = new WindowsLocalTools();
            var media = new MediaPause(new WindowsMediaPause(),
                () => settings != null && settings.FindGrant(Capability.VolumeWrite, "output") != null);
            var local = new LocalTools(settings, windows, () => DateTime.UtcNow,
                settings == null ? null : new LaunchTargets(settings, windows), media);
            var conversation = new ConversationEngine(settings, () => DateTime.UtcNow);
            AssistantRuntime assistant = null;
            try
            {
                if (settings != null)
                    assistant = new AssistantRuntime(settings, data, conversation);
            }
            catch (Exception error)
            {
                if (!IsStorageError(error) && !(error is System.ComponentModel.Win32Exception))
                    throw;
                log.Write(Guid.Empty, LogEvent.SettingsUnavailable);
            }
            // WindowsVoice starts the trained converter on explicit sound unmute.
            var session = new TurnSession(new SkillRegistry(new WindowsMemory(), local), IntentRouter.Route, null, conversation);
            using (settings)
            using (var window = new MainWindow(session, settings, ramAllowed, log, assistant, new WorkShortcut(data), startInWorkPanel))
            {
                window.StartInMiniPlayer = startMini || startLive;
                if (review && startMini)
                {
                    string display = Environment.GetEnvironmentVariable("RONIN_REVIEW_DISPLAY");
                    var screen = Array.Find(Screen.AllScreens, candidate =>
                        string.Equals(candidate.DeviceName, display, StringComparison.OrdinalIgnoreCase));
                    if (screen != null)
                    {
                        var area = screen.WorkingArea;
                        window.StartPosition = FormStartPosition.Manual;
                        window.Location = new System.Drawing.Point(area.Left + Math.Max(0, (area.Width - window.Width) / 2),
                            area.Top + Math.Max(0, (area.Height - window.Height) / 2));
                    }
                }
                try { Application.Run(window); }
                finally { LocalChatHost.Shutdown(); RvcSpeech.Shutdown(); media.ReleaseVolume(); }
            }
        }

        internal static bool IsStorageError(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException || error is InvalidOperationException ||
                error is ArgumentException || error is DllNotFoundException || error is EntryPointNotFoundException ||
                error is ExternalException || error is NotSupportedException || error is System.Security.SecurityException;
        }
    }
}
