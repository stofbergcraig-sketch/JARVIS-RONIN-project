using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace Hermes.Platform
{
    internal static class GpuCounters
    {
        internal static string Read(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            // Loading every Windows engine instance can take several seconds
            // on a busy desktop. Prefer a complete driver reading when present.
            bool complete;
            string driver = NvidiaMetrics.Read(cancellation, out complete);
            cancellation.ThrowIfCancellationRequested();
            if (complete && driver != null) return driver;
            var before = Sample("GPU Engine", "Utilization Percentage");
            double? busiest = null;
            if (before != null && before.Count > 0)
            {
                if (cancellation.WaitHandle.WaitOne(240))
                    cancellation.ThrowIfCancellationRequested();
                var after = Sample("GPU Engine", "Utilization Percentage");
                if (after != null)
                    busiest = Busiest(before, after);
            }
            cancellation.ThrowIfCancellationRequested();
            var dedicated = Sample("GPU Adapter Memory", "Dedicated Usage");
            cancellation.ThrowIfCancellationRequested();
            var allocated = dedicated == null ? null : dedicated.Values.Where(i => i.RawValue >= 0).ToArray();
            bool hasDedicated = allocated != null && allocated.Length > 0;
            var gpu = busiest.HasValue ? busiest.Value.ToString("0.0", CultureInfo.CurrentCulture) + "% (busiest engine)" : "unavailable";
            var vram = hasDedicated
                ? allocated.Sum(i => (double)i.RawValue / 1048576).ToString("0.0", CultureInfo.CurrentCulture) + " MiB dedicated across reported adapters"
                : "unavailable";
            string summary = "Windows GPU usage: " + gpu + ". Windows VRAM usage: " + vram + ".";
            return driver == null || (busiest.HasValue && hasDedicated)
                ? summary : summary + Environment.NewLine + driver;
        }

        private static Dictionary<string, CounterSample> Sample(string category, string counter)
        {
            try
            {
                var results = new Dictionary<string, CounterSample>(StringComparer.Ordinal);
                var instances = new PerformanceCounterCategory(category).ReadCategory()[counter];
                if (instances == null)
                    return null;
                foreach (InstanceData instance in instances.Values)
                    results[instance.InstanceName] = instance.Sample;
                return results;
            }
            catch (InvalidOperationException) { return null; }
            catch (Win32Exception) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }

        private static double? Busiest(Dictionary<string, CounterSample> before, Dictionary<string, CounterSample> after)
        {
            var engines = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var instance in after)
            {
                CounterSample previous;
                int luid = instance.Key.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
                if (luid < 0 || !before.TryGetValue(instance.Key, out previous) ||
                    instance.Value.TimeStamp <= previous.TimeStamp || instance.Value.RawValue < previous.RawValue)
                    continue;
                float usage = CounterSample.Calculate(previous, instance.Value);
                if (float.IsNaN(usage) || float.IsInfinity(usage) || usage < 0)
                    continue;
                string engine = instance.Key.Substring(luid);
                double current;
                engines.TryGetValue(engine, out current);
                engines[engine] = current + usage;
            }
            return engines.Count == 0 ? (double?)null : Math.Min(100, engines.Values.Max());
        }
    }
}
