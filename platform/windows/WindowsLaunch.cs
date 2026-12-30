using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;
using Hermes.Core;

namespace Hermes.Platform
{
    internal sealed partial class WindowsLocalTools
    {
        private static readonly Dictionary<string, string> PackagedApps = new Dictionary<string, string>(StringComparer.Ordinal) {
            { "codex", "OpenAI.Codex_2p2nqsd0c76g0!App" },
            { "spotify", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" },
            { "teams", "MSTeams_8wekyb3d8bbwe!MSTeams" },
            { "calculator", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" },
            { "netflix", "4DF9E0F8.Netflix_mcm4njqhnhss8!Netflix.App" },
            { "disney plus", "Disney.37853FC22B2CE_6rarf9sa4v8jt!App" },
            { "prime", "AmazonVideo.PrimeVideo_pwbj9vvecjh7j!PWA" }
        };
        internal LaunchCandidate ResolveLaunch(Capability capability, string alias, string saved, string chosen, CancellationToken token, string braveAddress = null)
        {
            token.ThrowIfCancellationRequested();
            if (capability == Capability.Website)
            {
                var inBrave = alias.EndsWith(LaunchTargets.BraveSuffix, StringComparison.Ordinal);
                var website = inBrave ? alias.Substring(0, alias.Length - LaunchTargets.BraveSuffix.Length) : alias;
                if (braveAddress != null && (alias != LaunchTargets.LinkAlias ||
                    LaunchTargets.PublicAddress(braveAddress) == null || braveAddress.Length > 1600)) return null;
                string address = braveAddress != null ? braveAddress : alias == LaunchTargets.TuneAlias ? LaunchTargets.TuneUrl :
                    (inBrave ? null : DisplayGrant(saved)) ?? LaunchTargets.WebsiteAddress(website);
                if (address == null)
                    return null;
                address = ValidateTarget(capability, address);
                if (!inBrave)
                    return new LaunchCandidate(capability, alias, address, address, address);
                string browser = FindDesktopApp("brave.exe");
                return browser == null ? null : IdentifyFile(capability, alias, browser, address, token);
            }

            var packaged = FindPackagedApp(alias);
            if (chosen != null)
                return IdentifyInstalledTarget(alias, chosen, token);
            string previous = DisplayGrant(saved);
            if (previous != null)
            {
                if (packaged != null && previous == packaged.Target)
                    return packaged;
                if (InstalledApps.IsPackage(previous))
                {
                    var savedPackage = IdentifyInstalledTarget(alias, previous, token);
                    if (savedPackage != null) return savedPackage;
                }
                if (File.Exists(previous))
                    return IdentifyFile(capability, alias, previous, null, token);
            }
            if (packaged != null) return packaged;
            if (alias == "spotify" || alias == "spotify desktop")
            {
                string path = FindDesktopApp("spotify.exe");
                if (path != null)
                    return IdentifyFile(capability, alias, path, null, token);
            }
            if (alias == "brave" || alias == "brave browser")
            {
                string path = FindDesktopApp("brave.exe");
                if (path != null)
                    return IdentifyFile(capability, alias, path, null, token);
            }
            if (alias == "file explorer")
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (File.Exists(path)) return IdentifyFile(capability, alias, path, null, token);
            }
            if (alias == "steam")
            {
                var path = FindRegisteredApp("steam.exe");
                if (path == null)
                {
                    var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                    if (!string.IsNullOrEmpty(root)) path = Path.Combine(root, "Steam", "steam.exe");
                }
                if (File.Exists(path)) return IdentifyFile(capability, alias, path, null, token);
            }
            if (alias == "great launcher")
            {
                string path = FindGreatLauncher();
                if (path != null) return IdentifyFile(capability, alias, path, null, token);
            }
            var apps = InstalledApps.Read(token);
            string displayName = alias == "prime" ? "Prime Video" : alias == "disney plus" ? "Disney+" : alias;
            string discovered = InstalledApps.FindByName(apps, displayName);
            if (discovered != null)
                return InstalledApps.IsPackage(discovered) ? PackageCandidate(alias, discovered) :
                    IdentifyFile(capability, alias, discovered, null, token);
            if (alias == "prime" || alias == "netflix")
            {
                string url = LaunchTargets.WebsiteAddress(alias);
                return new LaunchCandidate(capability, alias, url, "web|" + url, url);
            }
            return new LaunchCandidate(capability, alias, null, null);
        }

        internal static string DisplayGrant(string stored)
        {
            if (stored == null)
                return null;
            if (stored.StartsWith("package|", StringComparison.Ordinal))
                return stored.Substring(8);
            if (stored.StartsWith("web|", StringComparison.Ordinal))
                return stored.Substring(4);
            if (stored.StartsWith("file|", StringComparison.Ordinal) && stored.Length > 70 && stored[69] == '|')
                return stored.Substring(70);
            if (stored.StartsWith("brave|", StringComparison.Ordinal))
            {
                int end = stored.IndexOf('|', 71);
                return end >= 0 ? stored.Substring(end + 1) + "  •  Brave" : stored;
            }
            return stored;
        }

        internal static LaunchCandidate IdentifyFile(Capability capability, string alias, string file, string address, CancellationToken token)
        {
            using (var pinned = new LocalPaths(ValidateTarget(Capability.App, file), false))
            {
                string fingerprint = Fingerprint(pinned.Pathname, token);
                string identity = address == null ? "file|" + fingerprint + "|" + pinned.Pathname :
                    "brave|" + fingerprint + "|" + pinned.Pathname + "|" + address;
                if (identity.Length > 2048)
                    throw new ArgumentException("The launch target is too long.");
                return new LaunchCandidate(capability, alias, pinned.Pathname, identity, address);
            }
        }

        private static string Fingerprint(string path, CancellationToken token)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                if (stream.Length > 512L * 1024 * 1024)
                    throw new ArgumentException("Choose an executable under 512 MiB.");
                var buffer = new byte[65536];
                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer, 0, count, buffer, 0);
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "");
            }
        }

        private static readonly HashSet<string> SharedDesktopExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer.exe", "applicationframehost.exe", "sihost.exe", "shellexperiencehost.exe", "hermes.exe", "ronin.exe",
            "brave.exe", "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "vivaldi.exe", "iexplore.exe",
            "browser.exe", "arc.exe", "waterfox.exe", "librewolf.exe", "msedge_proxy.exe", "chrome_proxy.exe"
        };

        internal bool CloseAppWindow(string alias, string saved, LaunchCandidate once, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string identity = once == null ? saved : once.Identity;
            string windowClass = alias == "file explorer" ? "CabinetWClass" : alias == "brave" ? "Chrome_WidgetWin_1" : null;
            string explorer = alias == "file explorer" ?
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") : null;
            if (identity == null)
            {
                if (windowClass != null)
                {
                    string known = explorer ?? FindDesktopApp("brave.exe");
                    if (known == null || !File.Exists(known)) return false;
                    using (var pinned = new LocalPaths(ValidateTarget(Capability.App, known), false))
                        return CloseUniqueAppWindow(null, pinned.Pathname, windowClass, token);
                }
                var builtIn = FindPackagedApp(alias);
                return builtIn != null && CloseUniqueAppWindow(builtIn.Target, null, null, token);
            }
            if (identity.StartsWith("package|", StringComparison.Ordinal))
            {
                var package = IdentifyInstalledTarget(alias, identity.Substring(8), token);
                return package != null && string.Equals(package.Identity, identity, StringComparison.OrdinalIgnoreCase) &&
                    CloseUniqueAppWindow(package.Target, null, null, token);
            }
            if (!identity.StartsWith("file|", StringComparison.Ordinal) || (once != null && once.Address != null)) return false;
            string path = DisplayGrant(identity);
            string name = Path.GetFileName(path);
            if (path == identity || !File.Exists(path)) return false;
            if ((explorer != null && !string.Equals(path, explorer, StringComparison.OrdinalIgnoreCase)) ||
                (alias == "brave" && !string.Equals(name, "brave.exe", StringComparison.OrdinalIgnoreCase)) ||
                (windowClass == null && SharedDesktopExecutables.Contains(name))) return false;
            using (var pinned = new LocalPaths(ValidateTarget(Capability.App, path), false))
            {
                string current = "file|" + Fingerprint(pinned.Pathname, token) + "|" + pinned.Pathname;
                return string.Equals(identity, current, StringComparison.Ordinal) &&
                    CloseUniqueAppWindow(null, pinned.Pathname, windowClass, token);
            }
        }

        private static bool CloseUniqueAppWindow(string appId, string executable, string windowClass, CancellationToken token)
        {
            IntPtr target = IntPtr.Zero;
            uint processId = 0, threadId = 0;
            bool scanned = EnumWindows((window, ignored) =>
            {
                if (token.IsCancellationRequested) return false;
                uint process, thread;
                if (!MatchAppWindow(window, appId, executable, windowClass, out process, out thread)) return true;
                if (target != IntPtr.Zero) return false;
                target = window;
                processId = process;
                threadId = thread;
                return true;
            }, IntPtr.Zero);
            token.ThrowIfCancellationRequested();
            if (!scanned || target == IntPtr.Zero) return false;
            uint currentProcess, currentThread;
            if (!MatchAppWindow(target, appId, executable, windowClass, out currentProcess, out currentThread) ||
                processId != currentProcess || threadId != currentThread) return false;
            token.ThrowIfCancellationRequested();
            return PostMessageW(target, 0x10, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
        }

        // A short-lived animation overlay can share both PID and executable
        // with the document window during a restore. Never target this helper,
        // even when it is the only window left. Keep real duplicates ambiguous.
        internal static bool IsPlacementOverlay(string name, int style, int extended)
        {
            const int popup = unchecked((int)0x80000000), caption = 0x00C00000;
            const int layered = 0x80000, toolWindow = 0x80, transparent = 0x20, topmost = 8;
            const int mask = layered | toolWindow | transparent | topmost;
            return (extended & mask) == mask && (style & (popup | caption)) == popup &&
                string.Equals(name, "Static", StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchAppWindow(IntPtr window, string appId, string executable, string windowClass, out uint process, out uint thread)
        {
            process = thread = 0;
            if (!IsWindowVisible(window) || GetWindow(window, 4) != IntPtr.Zero) return false; // GW_OWNER
            thread = GetWindowThreadProcessId(window, out process);
            if (thread == 0) return false;
            int extended = GetWindowLongW(window, -20); // GWL_EXSTYLE
            if (windowClass != null || (extended & 0x80) != 0)
            {
                var name = new StringBuilder(64);
                if (GetClassNameW(window, name, name.Capacity) == 0) return false;
                string actual = name.ToString();
                if (windowClass != null && !string.Equals(windowClass, actual, StringComparison.Ordinal)) return false;
                if (IsPlacementOverlay(actual, GetWindowLongW(window, -16), extended)) return false;
            }
            if (appId != null)
            {
                string explicitId = WindowAppId(window);
                if (explicitId != null)
                    return string.Equals(explicitId, appId, StringComparison.OrdinalIgnoreCase);
            }
            using (var handle = OpenProcess(0x1000, false, process))
            {
                if (handle.IsInvalid) return false;
                if (executable != null)
                {
                    int size = 2048;
                    var image = new StringBuilder(size);
                    return QueryFullProcessImageNameW(handle, 0, image, ref size) &&
                        string.Equals(image.ToString(), executable, StringComparison.OrdinalIgnoreCase);
                }
                uint length = 256;
                var id = new StringBuilder((int)length);
                return GetApplicationUserModelId(handle, ref length, id) == 0 &&
                    string.Equals(id.ToString(), appId, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static string WindowAppId(IntPtr window)
        {
            WindowPropertyStore store;
            Guid iid = typeof(WindowPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(window, ref iid, out store) != 0 || store == null) return null;
            var key = new WindowPropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new WindowPropertyValue();
            try
            {
                return store.GetValue(ref key, out value) == 0 && value.Type == 31 && value.String != IntPtr.Zero ?
                    Marshal.PtrToStringUni(value.String) : null;
            }
            finally
            {
                PropVariantClear(ref value);
                Marshal.ReleaseComObject(store);
            }
        }

        private delegate bool WindowVisitor(IntPtr window, IntPtr state);

        [StructLayout(LayoutKind.Sequential)] private struct WindowPropertyKey { internal Guid Format; internal uint Id; }
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct WindowPropertyValue
        {
            [FieldOffset(0)] internal ushort Type;
            [FieldOffset(8)] internal IntPtr String;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface WindowPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out WindowPropertyKey key);
            [PreserveSig] int GetValue(ref WindowPropertyKey key, out WindowPropertyValue value);
        }

        [DllImport("shell32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, out WindowPropertyStore store);
        [DllImport("ole32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int PropVariantClear(ref WindowPropertyValue value);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int GetWindowLongW(IntPtr window, int index);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int GetClassNameW(IntPtr window, StringBuilder name, int count);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern SafeProcessHandle OpenProcess(uint access,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags,
            StringBuilder executable, ref int length);

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int GetApplicationUserModelId(SafeProcessHandle process,
            ref uint length, StringBuilder appId);

        internal string LaunchResolved(LaunchCandidate candidate, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (candidate.Address != null && candidate.Target == candidate.Address)
                return Launch(Capability.Website, candidate.Address, token);
            if (candidate.Identity.StartsWith("package|", StringComparison.Ordinal))
            {
                var installed = IdentifyInstalledTarget(candidate.Alias, candidate.Target, token);
                if (installed == null || installed.Identity != candidate.Identity || installed.Target != candidate.Target)
                    return null;
                var app = (IApplicationActivationManager)new ApplicationActivationManager();
                try
                {
                    token.ThrowIfCancellationRequested();
                    uint processId;
                    app.ActivateApplication(installed.Target, null, 0, out processId);
                    return "Windows accepted the request to open " + candidate.Alias + ".";
                }
                finally { Marshal.ReleaseComObject(app); }
            }
            using (var pinned = new LocalPaths(candidate.Target, false))
            {
                var current = IdentifyFile(candidate.Capability, candidate.Alias, pinned.Pathname, candidate.Address, token);
                if (!string.Equals(current.Identity, candidate.Identity, StringComparison.Ordinal))
                    return null;
                token.ThrowIfCancellationRequested();
                var start = new ProcessStartInfo(pinned.Pathname)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(pinned.Pathname)
                };
                if (candidate.Address != null)
                {
                    string address = ValidateTarget(Capability.Website, candidate.Address);
                    if (address.IndexOfAny(new[] { '"', '\\' }) >= 0)
                        return null;
                    start.Arguments = "--new-tab \"" + address + "\"";
                }
                using (var process = Process.Start(start))
                {
                    if (process == null)
                        return null;
                }
                if (candidate.Address == LaunchTargets.TuneUrl)
                    return "Opening Back in Black by AC/DC in Brave.";
                return candidate.Address == null ? "Windows accepted the request to open " + candidate.Alias + "." :
                    "I asked Brave to open " + new Uri(candidate.Address).IdnHost + " in a new tab.";
            }
        }

        private static LaunchCandidate FindPackagedApp(string alias)
        {
            string appId;
            if (!PackagedApps.TryGetValue(alias == "spotify desktop" ? "spotify" : alias, out appId)) return null;
            return CreatePackage(alias, appId);
        }

        internal static LaunchCandidate IdentifyInstalledTarget(string alias, string target, CancellationToken token)
        {
            if (!InstalledApps.IsPackage(target)) return IdentifyFile(Capability.App, alias, target, null, token);
            var builtIn = FindPackagedApp(alias);
            if (builtIn != null && string.Equals(builtIn.Target, target, StringComparison.OrdinalIgnoreCase))
                return builtIn;
            var selected = InstalledApps.Read(token).FirstOrDefault(app =>
                string.Equals(app.Target, target, StringComparison.OrdinalIgnoreCase));
            return selected == null ? null : PackageCandidate(alias, selected.Target);
        }

        private static LaunchCandidate CreatePackage(string alias, string appId)
        {
            string family = appId.Substring(0, appId.IndexOf('!'));
            uint count = 0, length = 0;
            const int InsufficientBuffer = 122;
            int result = GetPackagesByPackageFamily(family, ref count, IntPtr.Zero, ref length, IntPtr.Zero);
            return result == InsufficientBuffer && count > 0 ?
                PackageCandidate(alias, appId) : null;
        }

        private static LaunchCandidate PackageCandidate(string alias, string appId)
        {
            return new LaunchCandidate(Capability.App, alias, appId, "package|" + appId);
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern int GetPackagePathByFullName(string fullName,ref uint length,StringBuilder path);

        // Resolve the registered desktop package, never a script from the selected project or PATH.
        internal static ProcessStartInfo CodexWorkspace(string folder)
        {
            using (var selected = new LocalPaths(folder,true))
            {
                if (selected.Pathname.IndexOf('"') >= 0 || selected.Pathname.Length > 240) throw new InvalidDataException();
                var family = PackagedApps["codex"].Split('!')[0];
                uint count=0, length=0;
                if (GetPackagesByPackageFamily(family,ref count,IntPtr.Zero,ref length,IntPtr.Zero)!=122 ||
                    count==0 || count>16 || length>8192) return null;
                var names=Marshal.AllocHGlobal((int)count*IntPtr.Size);
                var buffer=IntPtr.Zero;
                try
                {
                    buffer=Marshal.AllocHGlobal((int)length*2);
                    if (GetPackagesByPackageFamily(family,ref count,names,ref length,buffer)!=0) return null;
                    for (int i=0;i<count;i++)
                    {
                        var package=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,i*IntPtr.Size));
                        uint size=2048;
                        var path=new StringBuilder((int)size);
                        if (GetPackagePathByFullName(package,ref size,path)!=0) continue;
                        var executable=Path.Combine(path.ToString(),@"app\resources\codex.exe");
                        if (!File.Exists(executable)) continue;
                        return new ProcessStartInfo(executable,"app \""+selected.Pathname+"\"") {
                            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(executable) };
                    }
                    return null;
                }
                finally
                {
                    Marshal.FreeHGlobal(names);
                    if (buffer!=IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                }
            }
        }

        private static string FindGreatLauncher()
        {
            const string executable = "GreatLauncher.exe";
            string registered = FindRegisteredApp(executable);
            if (registered != null) return registered;
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(user)) return null;
            var downloads = new DirectoryInfo(Path.Combine(user, "Downloads"));
            if (!downloads.Exists) return null;
            foreach (var folder in downloads.EnumerateDirectories("GreatLauncher-*-Windows*").Take(32)
                .OrderByDescending(info => info.LastWriteTimeUtc))
            {
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                string path = Path.Combine(folder.FullName, executable);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        private static string FindDesktopApp(string executable)
        {
            string relative = executable == "brave.exe" ? @"BraveSoftware\Brave-Browser\Application\brave.exe" : @"Spotify\Spotify.exe";
            var roots = executable == "brave.exe" ? new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.LocalApplicationData } : new[] { Environment.SpecialFolder.ApplicationData };
            foreach (var folder in roots)
            {
                string path = Path.Combine(Environment.GetFolderPath(folder), relative);
                if (Path.IsPathRooted(path) && File.Exists(path))
                    return path;
            }
            return FindRegisteredApp(executable);
        }

        private static string FindRegisteredApp(string executable)
        {
            foreach (var hive in new[] { "HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER" })
            {
                try
                {
                    var path = Registry.GetValue(hive + @"\Software\Microsoft\Windows\CurrentVersion\App Paths\" + executable, "", null) as string;
                    if (path != null && string.Equals(Path.GetFileName(path), executable, StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(path))
                        return path;
                }
                catch (SecurityException) { }
            }
            return null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names, ref uint length, IntPtr buffer);

        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
        private class ApplicationActivationManager { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D")]
        private interface IApplicationActivationManager
        {
            void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
        }
    }
}
