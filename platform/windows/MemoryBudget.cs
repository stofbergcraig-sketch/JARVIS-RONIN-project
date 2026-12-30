using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Hermes.Platform
{
    // Windows x64. The limits are on committed private memory. A working-set
    // trim would only move pages to disk and leave the allocations alive.
    internal static class MemoryBudget
    {
        internal const ulong DesktopBytes = 1UL << 30;
        internal const ulong WorkerBytes = 6UL << 30;
        private const uint JobMemory = 0x200, SilentBreakaway = 0x1000;
        private const int ExtendedLimits = 9;
        private static readonly object Gate = new object();
        private static SafeFileHandle desktop, workers;

        // Keep both handles for the process lifetime. User-launched programs,
        // shared services and brokered browsers are not RONIN-owned workers.
        // They must never be restricted by an inherited desktop job.
        internal static void Install()
        {
            lock (Gate)
            {
                if (desktop != null) return;
                PrepareWorkers();
                var job = Create(DesktopBytes, SilentBreakaway);
                if (!AssignProcessToJobObject(job, GetCurrentProcess()))
                {
                    var error = new Win32Exception(Marshal.GetLastWin32Error());
                    job.Dispose();
                    throw error;
                }
                desktop = job;
            }
        }

        // Enrol only handles obtained from our own launch. The worker job is
        // the parent of each existing per-task cancellation job. Descendants
        // (notably the venv's Python child) share the same aggregate budget.
        internal static void PrepareWorkers()
        {
            lock (Gate)
            {
                if (workers == null) workers = Create(WorkerBytes, 0);
            }
        }

        internal static bool AddWorker(IntPtr process)
        {
            return AssignProcessToJobObject(workers, process);
        }

        private static SafeFileHandle Create(ulong bytes, uint options)
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            try
            {
                var limits = new Limits { Flags = JobMemory | options, JobBytes = bytes };
                int size = Marshal.SizeOf(typeof(Limits));
                Limits actual;
                if (job.IsInvalid || !SetInformationJobObject(job, ExtendedLimits, ref limits, size) ||
                    !QueryInformationJobObject(job, ExtendedLimits, out actual, size, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if ((actual.Flags & limits.Flags) != limits.Flags || actual.JobBytes != bytes)
                    throw new Win32Exception(13); // ERROR_INVALID_DATA
                return job;
            }
            catch { job.Dispose(); throw; }
        }

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on the supported x64 target.
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        private struct Limits
        {
            [FieldOffset(16)] public uint Flags;
            [FieldOffset(120)] public ulong JobBytes;
        }
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref Limits limits, int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryInformationJobObject(SafeFileHandle job, int type, out Limits limits, int size, IntPtr written);
    }
}
