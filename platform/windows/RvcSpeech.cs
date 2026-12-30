using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Hermes.Core;

namespace Hermes.Platform
{
    // The desktop owns one serial converter. Piper and the player keep their existing
    // cancellation tokens. An interrupted conversion is drained but never played.
    internal static class RvcSpeech
    {
        internal const string Name = RoninIdentity.OfflineVoice;
        internal const string Ryan = RoninIdentity.OnlineVoice;
        internal const string Backup = RoninIdentity.BackupVoice;
        // Old profile constants are migration sentinels only. They never
        // reach the local WAV pipe and there is no network request path.
        internal static bool Trained(string name) { return name == Name; }
        internal static bool UsingBackup { get { return false; } }
        internal static bool Verified { get { lock (Gate) return current != null && current.Pinned && !current.Exited; } }
        internal static string Unavailable(string source)
        {
            if (!Available) return "HERMES unavailable. Restore the packaged model, index and local Applio runtime.";
            if (!LocalSpeech.HasVoice) return "HERMES unavailable. Restore the local source pack.";
            return "HERMES unavailable. Read the reply on screen.";
        }
        internal static bool Warming
        {
            get { lock (Gate) return current != null && current.Loading; }
        }
        internal sealed class RyanUnavailable : IOException { }
        private static readonly string Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "speech");
        private static readonly string Runtime = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Applio\data\runtime");
        private static readonly string Python = Path.Combine(Runtime, @".venv\Scripts\python.exe");
        private static readonly string Script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "speech", "hermes_rvc.py");
        private static readonly object Gate = new object();
        private static Worker current;
        private static long generation;
        private static int outputs;
        private static ChatLease borrowed;
        private static long nextPark;

        // Count both speculative synthesis and the lifetime of buffered
        // playback. Neither a pending frame nor a live cue may be evicted.
        private sealed class OutputLease : IDisposable
        {
            public void Dispose() { lock (Gate) outputs--; }
        }
        internal static IDisposable HoldOutput()
        {
            lock (Gate) outputs++;
            return new OutputLease();
        }

        internal sealed class ChatLease : IDisposable
        {
            internal readonly Task<bool> Retired;
            internal ChatLease(Task<bool> retired) { Retired=retired; }
            public void Dispose()
            {
                lock (Gate) if (borrowed==this) borrowed=null;
            }
        }

        internal static ChatLease TryParkForChat()
        {
            lock (Gate)
            {
                if (outputs!=0 || borrowed!=null || current==null || Stopwatch.GetTimestamp()<nextPark) return null;
                var retired=current.Park();
                if (retired==null) return null;
                // A failed admission cannot induce a teardown loop on rapid retries.
                nextPark=Stopwatch.GetTimestamp()+25L*Stopwatch.Frequency;
                return borrowed=new ChatLease(retired);
            }
        }

        internal static bool ResumeHeadroom(RouteBudget budget)
        {
            // CUDA conversion has peaked just above 2 GiB of resident host
            // memory. Leave the live 1.25 GiB guard and an extra margin.
            return budget.AvailableMiB>=3600 && budget.GpuMiB>=1800 && budget.GpuLoad<85;
        }
        internal sealed class VoicePressure : IOException { }
        internal static bool Available
        {
            get { return File.Exists(Python) && File.Exists(Script) &&
                HasSize("HERMES.pth",55174290) && HasSize("HERMES.index",225388379); }
        }
        private static bool HasSize(string name, long expected)
        {
            try
            {
                var file = new FileInfo(Path.Combine(Folder,name));
                return file.Exists && file.Length == expected && (file.Attributes & FileAttributes.ReparsePoint)==0;
            }
            catch(IOException) { return false; }
            catch(UnauthorizedAccessException) { return false; }
        }

        // Keep verified file handles open without write or delete sharing
        // until this worker exits. Never mix a shipped file with a Desktop
        // copy, or accept another source renamed as the Northern English pack.
        internal static FileStream[] PinAssets(string directory)
        {
            var files = new System.Collections.Generic.List<FileStream>();
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked voice directory.");
                Action<string,string> pin = (name, expected) => {
                    string path = Path.Combine(directory,name);
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Linked voice asset.");
                    var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
                    files.Add(file);
                    using(var sha = System.Security.Cryptography.SHA256.Create())
                        if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-","") != expected)
                            throw new IOException("Unexpected local voice asset " + name);
                };
                pin("HERMES.pth","PRIVATE_VOICE_NOT_DISTRIBUTED");
                pin("HERMES.index","PRIVATE_VOICE_NOT_DISTRIBUTED");
                pin("en_GB-northern_english_male-medium.onnx","57A219AE8E638873DB7D18893304BE5069C42868F392BB95C3FF17F0690D0689");
                pin("en_GB-northern_english_male-medium.onnx.json","69557ED3D974463453E9B0C09DD99A7ED0E52B8B87B64B357DBEEB2540A97D47");
                return files.ToArray();
            }
            catch
            {
                foreach(var file in files) file.Dispose();
                throw;
            }
        }
        internal static string Device
        {
            get { lock (Gate) return current == null ? null : current.Device; }
        }

        internal static void Warm(string name)
        {
            lock (Gate)
            {
                // A device reset or an idle worker exit must not consume the next
                // reply. Replace only a process that has actually terminated.
                if (current != null && (current.Profile != name || current.Exited)) Shutdown();
                if (current != null || borrowed!=null || !Trained(name) || !LocalSpeech.Available(name)) return;
                current = new Worker(name);
                current.Begin();
            }
        }

        internal static void Shutdown()
        {
            Worker old;
            lock (Gate) { generation++; old = current; current = null; }
            if (old != null) old.Stop();
        }

        // Explicit output is authorised by the caller. Keep cold-start
        // verification off the UI thread and let Stop release the caller.
        internal static async Task<bool> ReadyForClip(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Verified) return true;
            if (VoicePolicy.PrivateReview || VoicePolicy.Isolated) return false;
            Worker worker;
            lock (Gate)
            {
                token.ThrowIfCancellationRequested();
                Warm(Name);
                worker = current;
            }
            if (worker == null) return false;
            var stop = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => stop.TrySetResult(true)))
            {
                var pin = worker.PinReady;
                await Task.WhenAny(pin,stop.Task).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (pin.Status != TaskStatus.RanToCompletion) return false;
                lock(Gate) return worker == current && Verified;
            }
        }

        internal static async Task<byte[]> Render(string text, bool cue, string name, CancellationToken token)
        {
            using (HoldOutput())
                return await RenderActive(text,cue,name,token).ConfigureAwait(false);
        }

        private static async Task<byte[]> RenderActive(string text, bool cue, string name, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (name != Name) throw new IOException("Unknown HERMES source.");
            long session;
            lock (Gate)
            {
                // Mute may have cancelled a speculative request while it waited
                // for the last worker to shut down. Never warm on its behalf.
                token.ThrowIfCancellationRequested();
                Warm(name);
                session = generation;
            }
            return await RecoverPipe(() => {
                Worker worker;
                lock (Gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (session != generation) throw new OperationCanceledException();
                    Warm(name);
                    worker = current;
                    if (worker == null) throw new IOException("Trained voice assets missing.");
                }
                return RenderFrame(worker, text, cue, token);
            }, token).ConfigureAwait(false);
        }

        internal sealed class WorkerLost : IOException
        {
            internal WorkerLost(Exception error) : base("Trained voice worker disconnected.", error) { }
        }

        // Only a broken local pipe can trigger a restart. Nothing from this
        // frame has played, so there is no partial sentence to duplicate.
        internal static async Task<byte[]> RecoverPipe(Func<Task<byte[]>> attempt, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try { return await attempt().ConfigureAwait(false); }
            catch (WorkerLost) { token.ThrowIfCancellationRequested(); }
            return await attempt().ConfigureAwait(false);
        }

        private static async Task<byte[]> RenderFrame(Worker worker, string text, bool cue, CancellationToken token)
        {
            var render = worker.Synthesize(text, cue, token);
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => cancelled.TrySetResult(true)))
            {
                if (await Task.WhenAny(render, cancelled.Task).ConfigureAwait(false) != render)
                {
                    ObserveFailure(render);
                    token.ThrowIfCancellationRequested();
                }
                byte[] audio = await render.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return audio;
            }
        }

        private static void ObserveFailure(Task task)
        {
            task.ContinueWith(t => t.Exception.Handle(_ => true), CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        // A suspended or stalled child can still look alive to Process.HasExited.
        // Probe once on resumption, never by polling while the application is idle.
        internal static void CheckIdlePipe(Stream input, Stream output)
        {
            byte[] header = BitConverter.GetBytes(0);
            input.Write(header, 0, header.Length);
            input.Flush();
            for (int i = 0; i < header.Length; i++)
                if (output.ReadByte() != 0) throw new IOException("The trained voice worker did not resume.");
        }

        private sealed class Worker
        {
            private readonly LocalSpeech.ResidentPiper piper = new LocalSpeech.ResidentPiper();
            private readonly SemaphoreSlim serial = new SemaphoreSlim(1, 1);
            private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
            private OwnedWorker process;
            private volatile Task<bool> retired;
            private FileStream[] pinned;
            internal bool Pinned { get { return pinned != null; } }
            private Task<byte[]> ready;
            private Task deviceReady;
            private volatile bool loadingDevice;
            private Task<byte[]> savedCue;
            // Reuse only these fixed, impersonal replies. Never retain arbitrary
            // model output, reminders, file contents or user questions.
            private readonly System.Collections.Generic.Dictionary<string, byte[]> confirmations =
                new System.Collections.Generic.Dictionary<string, byte[]>();
            private const int FixedLimit = 6 * 40000 * 2 + 128;

            internal Task PinReady { get { return savedCue; } }

            private bool Reusable(string line)
            {
                switch (line)
                {
                    case "Right away, sir.":
                    case "Very good, sir.":
                    case "Hello, sir. How can I help?":
                    case "You're welcome, sir.":
                        return true;
                    case "Very well, sir. How can I help?":
                    case RoninIdentity.Home:
                    case "How can I help?":
                    case "I'm listening.":
                    case "Understood, sir.":
                    case RoninIdentity.Introduction:
                    case "Quite well, sir. The machinery is behaving itself.":
                    case "Of course, sir. What’s on your mind?":
                        return true;
                    default: return false;
                }
            }

            // Read under Gate, which also protects publication and removal.
            // A null process is still starting and must not trigger a second load.
            internal bool Exited { get { return process != null && process.HasExited; } }
            internal volatile string Device;
            internal readonly string Profile;
            private long lastExchange;
            internal bool Loading { get { return loadingDevice || (ready != null && !ready.IsCompleted); } }

            // Gate is held. Keep the exact verified files, cached cues and
            // source owner alive. Only our own idle Python job is released.
            internal Task<bool> Park()
            {
                if (!Pinned || process==null || Exited || Loading || Device!="CUDA" ||
                    deviceReady==null || deviceReady.Status!=TaskStatus.RanToCompletion ||
                    serial.CurrentCount!=1 || lifetime.IsCancellationRequested) return null;
                var old=process;
                process=null;
                Device=null;
                return retired=Task.Run(()=>{
                    try { old.Dispose(); return true; }
                    catch (IOException) { return false; }
                    catch (InvalidOperationException) { return false; }
                    catch (System.ComponentModel.Win32Exception) { return false; }
                });
            }

            private void Resume(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                var budget=RouteBudget.Settled(()=>RouteBudget.Read(true),ResumeHeadroom,token);
                lock (Gate)
                {
                    token.ThrowIfCancellationRequested();
                    lifetime.Token.ThrowIfCancellationRequested();
                    if (retired==null) return;
                    if (borrowed!=null || retired.Status!=TaskStatus.RanToCompletion || !retired.Result ||
                        !ResumeHeadroom(budget)) throw new VoicePressure();
                    try
                    {
                        Launch();
                        BeginDevice();
                        retired=null;
                    }
                    catch (Exception error)
                    {
                        Stop();
                        throw new IOException("Trained voice could not resume.", error);
                    }
                }
            }
            internal Worker(string name)
            {
                if (name != Name) throw new ArgumentException("Unknown HERMES source.", "name");
                Profile = name;
            }

            private Task<byte[]> Source(string text, CancellationToken token, bool cue = false)
            {
                if (!Pinned) throw new IOException("HERMES assets unavailable.");
                return piper.Prepare(text, cue, token);
            }

            internal void Begin()
            {
                // Pin off the UI thread before returning any cached audio.
                savedCue = Task.Run(() => {
                    Start();
                    return OpeningAudio.YesCue();
                });
                ready = Task.Run(async () => {
                    try
                    {
                        await savedCue.ConfigureAwait(false);
                        BeginDevice();
                        return (byte[])null;
                    }
                    catch (Exception ex)
                    {
                        Stop();
                        throw new IOException("Trained voice could not start.", ex);
                    }
                });
                ObserveFailure(ready);
            }

            private void BeginDevice()
            {
                loadingDevice = true;
                deviceReady = Task.Run(() => {
                    try
                    {
                        using (var deadline = new Timer(_ => Stop(), null, 120000, Timeout.Infinite))
                            ReadDevice(process.Output.BaseStream);
                    }
                    catch { Stop(); throw; }
                    finally { loadingDevice = false; }
                });
                ObserveFailure(deviceReady);
            }

            private void Launch()
            {
                var info = new ProcessStartInfo(Python, "-I -B -u \"" + Script + "\" \"" + Folder + "\" piper") {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Runtime,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                process = new OwnedWorker(info, null, CancellationToken.None, true);
            }

            private void Start()
            {
                lifetime.Token.ThrowIfCancellationRequested();
                var files = PinAssets(Folder);
                try
                {
                    lock (Gate)
                    {
                        lifetime.Token.ThrowIfCancellationRequested();
                        Launch();
                        pinned = files;
                        files = null;
                    }
                }
                finally { if (files != null) foreach (var file in files) file.Dispose(); }
            }

            internal async Task<byte[]> Synthesize(string text, bool cue, CancellationToken token)
            {
                byte[] cached;
                try { cached = await savedCue.ConfigureAwait(false); }
                catch (Exception ex)
                {
                    token.ThrowIfCancellationRequested();
                    throw new IOException("HERMES validation failed.",ex);
                }
                if (cue)
                {
                    token.ThrowIfCancellationRequested();
                    if (cached != null) return cached;
                }
                bool reusable = !cue && Reusable(text);
                if (reusable)
                {
                    byte[] known;
                    lock (confirmations)
                        if (confirmations.TryGetValue(text, out known)) return (byte[])known.Clone();
                }
                var acknowledgement = await ready.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (cue && acknowledgement != null) return acknowledgement;
                if (retired!=null) await Task.Run(()=>Resume(token),token).ConfigureAwait(false);
                var source = await Source(text, token, cue).ConfigureAwait(false);
                await serial.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    return await ConvertSource(source, text, cue, reusable, token).ConfigureAwait(false);
                }
                finally { serial.Release(); }
            }

            private async Task<byte[]> ConvertSource(byte[] source, string text, bool cue, bool reusable, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                byte[] result = await Task.Run(() => Exchange(source, false), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (reusable && result.Length <= FixedLimit)
                {
                    lock (confirmations) confirmations[text] = (byte[])result.Clone();
                }
                return result;
            }

            private void ReadDevice(Stream output)
            {
                string tag = Encoding.ASCII.GetString(Read(output, 4)).Trim();
                if (tag != "CUDA" && tag != "CPU") throw new IOException("Applio model load failed.");
                lastExchange = Stopwatch.GetTimestamp();
                Device = tag;
            }

            private byte[] Exchange(byte[] input, bool first)
            {
                try
                {
                    lifetime.Token.ThrowIfCancellationRequested();
                    var output = process.Output.BaseStream;
                    var pipe = process.Input;
                    if (!first && !loadingDevice && Device != null &&
                        Stopwatch.GetTimestamp() - lastExchange >= 120L * Stopwatch.Frequency)
                    {
                        using (var probe = new Timer(_ => Stop(), null, 2500, Timeout.Infinite))
                            CheckIdlePipe(pipe, output);
                    }
                    using (var deadline = new Timer(_ => Stop(), null, first || loadingDevice ? 120000 : 45000, Timeout.Infinite))
                    {
                        if (first) ReadDevice(output);
                        pipe.Write(BitConverter.GetBytes(input.Length), 0, 4);
                        pipe.Write(input, 0, input.Length);
                        pipe.Flush();
                        if (deviceReady != null) deviceReady.GetAwaiter().GetResult();
                        int count = BitConverter.ToInt32(Read(output, 4), 0);
                        lastExchange = Stopwatch.GetTimestamp();
                        if (count < 200 || count > 8000000) throw new IOException("Invalid conversion length.");
                        byte[] result = Read(output, count);
                        lifetime.Token.ThrowIfCancellationRequested();
                        using (var reader = new WaveFileReader(new MemoryStream(result, false)))
                        {
                            var format = reader.WaveFormat;
                            if (format.SampleRate != 40000 || format.Channels != 1 || format.BitsPerSample != 16 ||
                                format.Encoding != WaveFormatEncoding.Pcm || reader.Length < 200 || reader.Length % 2 != 0)
                                throw new IOException("Invalid trained voice output.");
                            var pcm = Read(reader, (int)reader.Length);
                            SpeechLevel.Balance(pcm, 40000);
                            return LocalSpeech.Wave(SpeechLevel.TrimPadding(pcm, 40000, first ? 60 : 125, trainedVoice: true), 40000);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Stop();
                    if (!first && Device != null && (ex is IOException || ex is ObjectDisposedException ||
                        ex is InvalidOperationException || ex is OperationCanceledException))
                        throw new WorkerLost(ex);
                    throw new IOException("Trained voice conversion failed.", ex);
                }
            }

            private static byte[] Read(Stream stream, int count)
            {
                var bytes = new byte[count];
                for (int offset = 0; offset < count; )
                {
                    int n = stream.Read(bytes, offset, count - offset);
                    if (n == 0) throw new EndOfStreamException();
                    offset += n;
                }
                return bytes;
            }

            internal void Stop()
            {
                lock (Gate)
                {
                    if (lifetime.IsCancellationRequested) return;
                    lifetime.Cancel();
                    if (pinned != null) { foreach (var file in pinned) file.Dispose(); pinned = null; }
                    Task.Run(() => piper.Dispose());
                    if (current == this) current = null;
                }
                if (process == null) return;
                Task.Run(() => {
                    try
                    {
                        process.Input.Close();
                        process.Succeeded(1800);
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (IOException) { }
                    finally { process.Dispose(); }
                });
            }
        }
    }
}
