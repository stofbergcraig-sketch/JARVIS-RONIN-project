using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Hermes.Platform
{
    // A convenience filter, never authority for an action. Shared listening is the default.
    internal sealed class BusyRoom : IDisposable
    {
        internal const string FileName = "busy-room-v1.bin";
        internal const string Pending = FileName + ".pending";
        private const int Dimensions = 192;

        // The wake phrase is much shorter than a normal request. Teach both
        // from the same three readings without changing stored profiles.
        internal static readonly string[] EnrolmentLines = {
            "Hey Ronin, check my calendar.",
            "Could you check my appointments and tell me when I have time for lunch?",
            "Hey Ronin, what is on my calendar this week?"
        };
        private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("HERMES.BusyRoom.ERes2Net." + SpeakerEmbedding.ModelHash);
        private readonly string file, modelDirectory;
        private readonly object gate = new object();
        private SpeakerEmbedding engine;
        private float[][] samples;
        private volatile bool enabled, invalid, disposed;

        internal bool Enabled { get { return enabled; } }
        internal bool Invalid { get { return invalid; } }
        internal bool Enrolled { get { return samples != null; } }
        internal bool Installed { get { return File.Exists(Path.Combine(modelDirectory, SpeakerEmbedding.Model)); } }

        internal BusyRoom(string directory, string models = null)
        {
            modelDirectory = models ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RONIN-Community-Voice", "BusyRoom-v1");
            file = Path.Combine(directory, FileName);
            try
            {
                CheckPath(file);
                byte[] cipher;
                using (var input = File.OpenRead(file))
                {
                    if (input.Length < 16 || input.Length > 8192) throw new InvalidDataException();
                    cipher = new BinaryReader(input).ReadBytes((int)input.Length);
                }
                byte[] bytes = ProtectedData.Unprotect(cipher, Purpose, DataProtectionScope.CurrentUser);
                try
                {
                    if (bytes.Length != 1 + 3 * Dimensions * sizeof(float) || bytes[0] > 1)
                        throw new InvalidDataException();
                    var set = new float[3][];
                    for (int i = 0; i < set.Length; i++)
                    {
                        var vector = new float[Dimensions];
                        Buffer.BlockCopy(bytes, 1 + i * Dimensions * sizeof(float), vector, 0, Dimensions * sizeof(float));
                        if (!AcceptSample(set, i, vector)) throw new InvalidDataException();
                        set[i] = vector;
                    }
                    samples = set;
                    enabled = bytes[0] == 1;
                }
                finally { Array.Clear(bytes, 0, bytes.Length); }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception error)
            {
                if (!Recoverable(error)) throw;
                // Never silently open access to other speakers if a profile failed to load.
                enabled = invalid = true;
            }
        }

        internal static bool Recoverable(Exception e)
        {
            return e is IOException || e is InvalidDataException || e is CryptographicException ||
                e is UnauthorizedAccessException || e is System.Security.SecurityException || e is DllNotFoundException ||
                e is BadImageFormatException || e is EntryPointNotFoundException;
        }

        private static void CheckPath(string path)
        {
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Voice profiles cannot use redirected files.");
        }

        internal void Prepare(CancellationToken token)
        {
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (disposed) throw new OperationCanceledException();
                if (engine == null) engine = SpeakerEmbedding.Open(modelDirectory);
                token.ThrowIfCancellationRequested();
            }
        }

        internal float[] EnrolSample(byte[] wave, CancellationToken token)
        {
            lock (gate)
            {
                Prepare(token);
                return engine.ExtractWave(wave, 1200, token);
            }
        }

        internal static bool AcceptSample(float[][] set, int index, float[] candidate)
        {
            if (candidate == null || candidate.Length != Dimensions || !VoiceVector.Unit(candidate)) return false;
            for (int i = 0; i < index; i++)
            {
                double score = VoiceVector.Similarity(set[i], candidate);
                if (score < .60 || score > .99999) return false;
            }
            return true;
        }

        internal bool Accept(byte[] wave, bool wake, CancellationToken token)
        {
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (disposed || invalid) return false;
                if (!enabled) return true;
                if (samples == null) return false;
                Prepare(token);
                var candidate = engine.ExtractWave(wave, wake ? 320 : 500, token);
                if (candidate == null) return false;
                try
                {
                    double mean;
                    if(Matches(candidate,wake ? .60 : .68,out mean))
                    {
                        // Near the command threshold, a quieter enrolled voice
                        // can bias a bystander's request. Verify the foreground
                        // separately. A failed raw match never gains access.
                        if(wake || mean>=.73)return true;
                        Array.Clear(candidate,0,candidate.Length);
                        candidate=engine.ExtractWave(wave,500,token,true);
                        return candidate!=null && Matches(candidate,.68,out mean);
                    }
                    // A borderline, short wake can contain a quieter second speaker.
                    // Try one cleaner embedding with the same two-reference gate.
                    // Never grant command access on a retry.
                    if (!wake || mean < .54 || wave.Length > 3 * 16000 * 2 + 4096) return false;
                    Array.Clear(candidate,0,candidate.Length);
                    candidate = engine.ExtractWave(wave,320,token,true);
                    return candidate != null && Matches(candidate,.60,out mean);
                }
                finally { if (candidate != null) Array.Clear(candidate, 0, candidate.Length); }
            }
        }


        private bool Matches(float[] candidate, double floor, out double mean)
        {
            int matches = 0;
            double sum = 0;
            foreach (var sample in samples)
            {
                double score = VoiceVector.Similarity(sample,candidate);
                if (score >= floor) matches++;
                sum += score;
            }
            mean = sum / samples.Length;
            return matches >= 2 && mean >= floor;
        }

        internal void Save(float[][] set, bool on)
        {
            lock (gate)
            {
                if (disposed || set == null || set.Length != 3) throw new InvalidDataException();
                var copied = new float[3][];
                var bytes = new byte[1 + 3 * Dimensions * sizeof(float)];
                string pending = file + ".pending";
                try
                {
                    bytes[0] = on ? (byte)1 : (byte)0;
                    for (int i = 0; i < set.Length; i++)
                    {
                        if (!AcceptSample(set, i, set[i])) throw new InvalidDataException();
                        copied[i] = (float[])set[i].Clone();
                        Buffer.BlockCopy(set[i], 0, bytes, 1 + i * Dimensions * sizeof(float), Dimensions * sizeof(float));
                    }
                    var cipher = ProtectedData.Protect(bytes, Purpose, DataProtectionScope.CurrentUser);
                    CheckPath(file);
                    CheckPath(pending);
                    File.Delete(pending);
                    try
                    {
                        using (var destination = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            destination.Write(cipher, 0, cipher.Length);
                        if (File.Exists(file)) File.Replace(pending, file, null);
                        else File.Move(pending, file);
                    }
                    finally { File.Delete(pending); }
                    Clear(samples);
                    samples = copied;
                    invalid = false;
                    enabled = on;
                    if (!on) Unload();
                }
                finally { Array.Clear(bytes, 0, bytes.Length); }
            }
        }

        internal void SetEnabled(bool value) { lock (gate) Save(samples, value); }

        internal void Delete()
        {
            lock (gate)
            {
                CheckPath(file);
                CheckPath(file + ".pending");
                File.Delete(file + ".pending");
                File.Delete(file);
                Clear(samples);
                samples = null;
                enabled = invalid = false;
                Unload();
            }
        }

        internal static void Clear(float[][] set)
        {
            if (set != null)
                foreach (var row in set)
                    if (row != null) Array.Clear(row, 0, row.Length);
        }

        internal void Unload()
        {
            lock (gate)
            {
                if (engine != null) engine.Dispose();
                engine = null;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                Clear(samples);
                samples = null;
                Unload();
            }
        }
    }
}
