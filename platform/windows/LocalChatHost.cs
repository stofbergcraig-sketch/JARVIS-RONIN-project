using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Hermes.Platform
{
    // Local provider worker only. Never accepts executable names, paths, model names
    // or arguments from chat. Never manages an independently running Ollama.
    internal static class LocalChatHost
    {
        // Verified Ollama Inc. signed Windows CLI. An updated CLI can still be used
        // by opening Ollama normally until a new digest has been qualified.
        private const string Digest = "2740607A6D0898948E645F9FCEF03C1C213371938C845FBFA2AAD991A8459045";
        private const string Digest4026 = "7D8D05B2DAD1811FE0B4A7A5B9372E78F8775E74233D99C635EBD0586BBA625E";
        internal static bool ApprovedDigest(string value)
        {
            return value == Digest || value == Digest4026;
        }

        private static readonly object Gate = new object();
        private static SafeFileHandle job;
        private static Process server;
        private static bool stopping;

        internal static bool EnsureStarted(CancellationToken token)
        {
            lock (Gate)
            {
                token.ThrowIfCancellationRequested();
                if (stopping) return false;
                if (server != null && !server.HasExited) return true;
                Release();
                try
                {
                    var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Programs", "Ollama", "ollama.exe");
                    using (var pinned = new LocalPaths(path, false))
                    {
                        using (var file = File.OpenRead(pinned.Pathname))
                        using (var sha = SHA256.Create())
                            if (!ApprovedDigest(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""))) return false;

                        var start = new ProcessStartInfo(pinned.Pathname, "serve") {
                            UseShellExecute = false, CreateNoWindow = true,
                            RedirectStandardOutput = true, RedirectStandardError = true,
                            WorkingDirectory = Path.GetDirectoryName(pinned.Pathname)
                        };
                        start.EnvironmentVariables["OLLAMA_HOST"] = "127.0.0.1:11434";
                        start.EnvironmentVariables["OLLAMA_NO_CLOUD"] = "1";
                        start.EnvironmentVariables["OLLAMA_NOPRUNE"] = "1";
                        start.EnvironmentVariables["OLLAMA_NUM_PARALLEL"] = "1";
                        start.EnvironmentVariables["OLLAMA_MAX_LOADED_MODELS"] = "1";
                        start.EnvironmentVariables["OLLAMA_DEBUG"] = "0";
                        start.EnvironmentVariables["OLLAMA_DEBUG_LOG_REQUESTS"] = "0";
                        start.EnvironmentVariables.Remove("OLLAMA_ORIGINS");

                        token.ThrowIfCancellationRequested();
                        MemoryBudget.PrepareWorkers();
                        job = CreateJobObject(IntPtr.Zero, null);
                        var limits = new JobLimits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                        if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(JobLimits))))
                            return false;
                        server = Process.Start(start);
                        if (server == null) return false;
                        // Keep diagnostic streams drained without logging local prompts or paths.
#if LEGACY_PROVIDER_TESTS
                        if (Environment.GetEnvironmentVariable("HERMES_TEST_CHAT_HOST") == "1")
                            server.ErrorDataReceived += (sender,eventArgs) => {
                                if (eventArgs.Data == null) return;
                                var line = System.Text.RegularExpressions.Regex.Match(eventArgs.Data,
                                    @"level=\w+ source=[^\s]+ msg=""[^""]{1,120}""");
                                if (line.Success) Console.WriteLine(line.Value);
                            };
#endif
                        server.BeginOutputReadLine();
                        server.BeginErrorReadLine();
                        if (!MemoryBudget.AddWorker(server.Handle) || !AssignProcessToJobObject(job, server.Handle))
                        {
                            if (!server.HasExited) server.Kill();
                            return false;
                        }
                    }
                    // No prompt leaves the app until the fixed metadata request succeeds.
                    if (token.WaitHandle.WaitOne(600)) token.ThrowIfCancellationRequested();
                    return !server.HasExited;
                }
                catch (System.ComponentModel.Win32Exception) { return false; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
                catch (InvalidOperationException) { return false; }
                catch (ArgumentException) { return false; }
                finally { if (server == null || server.HasExited) Release(); }
            }
        }

        internal static void ReleaseAfterPressure()
        {
            // Release only the bounded server we started. A user's server is never owned.
            lock (Gate) Release();
        }

        internal static void Shutdown()
        {
            lock (Gate) { stopping = true; Release(); }
        }

        private static void Release()
        {
            if (job != null) { job.Dispose(); job = null; }
            if (server != null) { server.Dispose(); server = null; }
        }

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on the Windows x64 build.
        [StructLayout(LayoutKind.Explicit, Size = 144)]
        private struct JobLimits { [FieldOffset(16)] public uint Flags; }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")]
        private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, int size);
        [DllImport("kernel32.dll")]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    }
}
