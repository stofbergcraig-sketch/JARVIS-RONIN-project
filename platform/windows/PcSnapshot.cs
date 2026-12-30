using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace Hermes.Platform
{
    internal sealed class PcSnapshot
    {
        private readonly Dictionary<string, long> memory = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, string> processes = new Dictionary<int, string>();
        internal static PcSnapshot Read(CancellationToken token)
        {
            var result = new PcSnapshot();
            var list = Process.GetProcesses();
            try
            {
                foreach (var process in list)
                {
                    token.ThrowIfCancellationRequested();
                    try { result.Add(process.Id, process.ProcessName, process.WorkingSet64); }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
            finally { foreach (var process in list) process.Dispose(); }
            return result;
        }
        internal void Add(int id, string name, long bytes)
        {
            processes[id] = name;
            long previous;
            memory.TryGetValue(name, out previous);
            memory[name] = previous + bytes;
        }
        internal string Compare(PcSnapshot earlier, CultureInfo locale)
        {
            var started = processes.Where(p => {
                string old;
                return !earlier.processes.TryGetValue(p.Key, out old) || old != p.Value;
            }).Select(p => p.Value).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p).ToArray();
            var largest = memory.Select(p => {
                long old;
                earlier.memory.TryGetValue(p.Key, out old);
                return new { Name = p.Key, Growth = p.Value - old };
            }).OrderByDescending(p => p.Growth).FirstOrDefault();
            string names = started.Length == 0 ? "No newly running processes." : "Newly running: " +
                string.Join(", ", started.Take(6)) + (started.Length > 6 ? " and " + (started.Length - 6) + " more." : ".");
            return names + (largest == null || largest.Growth <= 0 ? " No process group increased its working set." :
                string.Format(locale, " Largest RAM increase: {0}, up {1:0.0} MiB in working set.", largest.Name, largest.Growth / 1048576.0));
        }
    }
}
