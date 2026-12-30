using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Hermes.Core;

namespace Hermes.Platform
{
    internal sealed partial class WindowsLocalTools : IWindowsTools
    {
        private static readonly HashSet<string> DisallowedExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cmd.exe", "powershell.exe", "powershell_ise.exe", "pwsh.exe", "wscript.exe", "cscript.exe",
            "mshta.exe", "rundll32.exe", "regsvr32.exe", "wt.exe", "wsl.exe", "bash.exe", "python.exe",
            "pythonw.exe", "node.exe", "msiexec.exe"
        };

        internal static string ValidateTarget(Capability capability, string target)
        {
            if (capability == Capability.Website)
            {
                Uri address;
                if (target.Length > 2048 || target.Any(char.IsControl) ||
                    !Uri.TryCreate(target, UriKind.Absolute, out address) || address.Scheme != Uri.UriSchemeHttps ||
                    address.UserInfo.Length > 0 || !address.IsDefaultPort || string.IsNullOrEmpty(address.Host))
                    throw new ArgumentException("Enter an HTTPS URL without credentials or a custom port.");
                if (address.AbsoluteUri.Length > 2048)
                    throw new ArgumentException("The URL is too long.");
                return address.AbsoluteUri;
            }
            using (var path = new LocalPaths(target, capability == Capability.Folder))
            {
                if (capability == Capability.App &&
                    (!string.Equals(Path.GetExtension(path.Pathname), ".exe", StringComparison.OrdinalIgnoreCase) ||
                     DisallowedExecutables.Contains(Path.GetFileName(path.Pathname))))
                    throw new ArgumentException("Choose a local application executable.");
                return path.Pathname;
            }
        }

        public string Launch(Capability capability, string target, CancellationToken cancellation)
        {
            if (capability == Capability.Website)
            {
                var address = ValidateTarget(capability, target);
                cancellation.ThrowIfCancellationRequested();
                using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { }
                return "I asked Windows to open " + new Uri(address).IdnHost + " in your browser.";
            }
            string approved = ValidateTarget(capability, target);
            using (var path = new LocalPaths(approved, false))
            {
                cancellation.ThrowIfCancellationRequested();
                using (var process = Process.Start(new ProcessStartInfo(path.Pathname)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(path.Pathname)
                }))
                {
                    if (process == null)
                        return null;
                }
                return "I asked Windows to open " + Path.GetFileNameWithoutExtension(approved) + ".";
            }
        }

        public string Search(string root, string query, CancellationToken cancellation)
        {
            return LocalPaths.Find(root, query, cancellation);
        }

        public string Cpu(CancellationToken cancellation)
        {
            var value=ProcessorUsage(cancellation);
            return value.HasValue ? string.Format(CultureInfo.CurrentCulture,"Windows CPU usage is {0:0.0}%.",value.Value):null;
        }

        internal static double? ProcessorUsage(CancellationToken cancellation)
        {
            ulong idle1, kernel1, user1, idle2, kernel2, user2;
            if (Environment.ProcessorCount > 64 || !GetSystemTimes(out idle1, out kernel1, out user1))
                return null;
            if (cancellation.WaitHandle.WaitOne(240))
                cancellation.ThrowIfCancellationRequested();
            if (!GetSystemTimes(out idle2, out kernel2, out user2) || idle2 < idle1 || kernel2 < kernel1 || user2 < user1)
                return null;
            ulong total = (kernel2 - kernel1) + (user2 - user1);
            ulong idle = idle2 - idle1;
            return total == 0 || idle > total ? (double?)null : (total-idle)*100.0/total;
        }

        public string ProcessMemory(CancellationToken cancellation)
        {
            var list = new List<KeyValuePair<string, long>>();
            var processes = Process.GetProcesses();
            try
            {
                foreach (var process in processes)
                {
                    cancellation.ThrowIfCancellationRequested();
                    try { list.Add(new KeyValuePair<string, long>(process.ProcessName, process.WorkingSet64)); }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
            if (list.Count == 0)
                return null;
            return "Top readable processes by working set (includes shared pages)" + Environment.NewLine +
                string.Join(Environment.NewLine, list.OrderByDescending(i => i.Value).ThenBy(i => i.Key).Take(5)
                    .Select(i => string.Format(CultureInfo.CurrentCulture, "{0} · {1:0.0} MiB", i.Key, i.Value / 1048576.0)));
        }

        public string Gpu(CancellationToken cancellation)
        {
            return GpuCounters.Read(cancellation);
        }

        public OutputState Volume(int? set, CancellationToken cancellation, bool relative = false, bool? mute = null)
        {
            return EndpointVolume.Apply(set, relative, mute, cancellation);
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    }
}
