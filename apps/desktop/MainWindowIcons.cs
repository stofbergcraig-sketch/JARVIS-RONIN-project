using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // Keep the shell's large identity stable while the caption and tray
        // continue to follow the chosen colour. WM_GETICON returns a borrowed handle.
        private Icon launcherMark;
        private Icon LauncherMark
        {
            get { return launcherMark ?? (launcherMark = CoreGraphic.CreateLauncherIcon()); }
        }

        private void SyncDialogIcons(object sender, EventArgs args)
        {
            if (closing || IsDisposed) return;
            var windows = Application.OpenForms;
            for (int i = 0; i < windows.Count; ++i)
            {
                var window = windows[i];
                if (window == null || window.IsDisposed || window.InvokeRequired || window.Icon == icon) continue;
                for (var owner = window.Owner; owner != null; owner = owner.Owner)
                    if (owner == this) { window.Icon = icon; break; }
            }
            if (workPanel != null && !workPanel.IsDisposed && workPanel.Icon != icon) workPanel.Icon = icon;
        }

        // Only the installer-owned sidecar is mutable. Portable builds and isolated
        // test profiles never touch shortcuts or another installation's icon.
        private void SyncLauncherIcon()
        {
            if (VoicePolicy.Isolated || !Visible || settings == null || !storageAvailable ||
                !String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HERMES_DATA_DIR"))) return;
            try
            {
                string folder = Path.GetDirectoryName(Application.ExecutablePath);
                string path = Path.Combine(folder,"Ronin-theme.ico");
                if (!File.Exists(path) || !ReplaceThemeIcon(folder,LauncherMark)) return;
                const uint updateItem = 0x2000, unicodePath = 5;
                SHChangeNotify(updateItem,unicodePath,path,IntPtr.Zero);
                var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"RONIN.lnk");
                if (File.Exists(link)) SHChangeNotify(updateItem,unicodePath,link,IntPtr.Zero);
            }
            catch (Exception error)
            {
                if (!Program.IsStorageError(error) && !(error is System.ComponentModel.Win32Exception)) throw;
                ShowState("Window icon changed. Windows could not refresh the launcher icon.");
            }
        }

        internal static bool ReplaceThemeIcon(string folder, Icon next)
        {
            using (var parent = new LocalPaths(folder,true))
            using (var data = new MemoryStream())
            {
                string path = Path.Combine(parent.Pathname,"Ronin-theme.ico");
                if (!File.Exists(path)) return false;
                next.Save(data);
                byte[] bytes = data.ToArray();
                using (var pinned = new LocalPaths(path,false))
                {
                    var length = new FileInfo(path).Length;
                    if (length > 1024 * 1024) throw new InvalidDataException("Unexpected launcher icon size.");
                    if (length == bytes.Length && File.ReadAllBytes(path).SequenceEqual(bytes)) return false;
                }
                string temp = Path.Combine(parent.Pathname,Guid.NewGuid().ToString("N")+".ico");
                bool created = false;
                try
                {
                    using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        created = true;
                        output.Write(bytes,0,bytes.Length);
                    }
                    using (var check = new Icon(temp)) { if (check.Width < 16) throw new InvalidDataException(); }
                    File.Replace(temp,path,null);
                    created = false;
                    return true;
                }
                finally { if (created) File.Delete(temp); }
            }
        }

        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern void SHChangeNotify(uint change,uint flags,string path,IntPtr unused);
    }
}
