using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Hermes.Platform
{
    internal static partial class LocalSpeech
    {
        internal const string VoiceName = "Northern English · Piper";
        internal const string CoriName = "Cori · British English · Piper";
        internal const string VctkName = "British English · VCTK p226 · Piper";
        private const int PiperSampleRate = 22050;
        private static readonly string Pack = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "speech");
        private static readonly string Piper = Path.Combine(Pack, "piper", "piper.exe");
        private static readonly string Voice = Path.Combine(Pack, "en_GB-northern_english_male-medium.onnx");
        // Legacy settings can still be recognised, but this source is never loaded.
        internal static bool HasVctk { get { return false; } }
        private static readonly string Cori = Path.Combine(Pack, "en_GB-cori-medium.onnx");
        private static readonly string Whisper = Path.Combine(Pack, "whisper", "whisper-cli.exe");
        private static readonly string English = Path.Combine(Pack, "ggml-small.en-q5_1.bin");
        private static readonly string Multilingual = Path.Combine(Pack, "ggml-base-q5_1.bin");
        private static readonly string Vad = Path.Combine(Pack, "ggml-silero-v5.1.2.bin");
        private static readonly object cueGate = new object();
        private static string cueVoice;
        private static int cueRate;
        private static byte[] cue;
        internal static bool HasVoice { get { return Installed(Voice); } }
        internal static bool HasCori { get { return Installed(Cori); } }
        // One policy for the picker, the wake cue and every conversational segment.
        internal static string Automatic { get { return HasVoice ? VoiceName : null; } }
        internal static bool Available(string name)
        {
            if (RvcSpeech.Trained(name)) return RvcSpeech.Available && HasVoice;
            return name == VoiceName ? HasVoice : name == CoriName && HasCori;
        }
        internal static bool UsesLocalRenderer(string name) { return RvcSpeech.Trained(name) || IsPiper(name); }
        internal static bool IsPiper(string name) { return name == VoiceName || name == CoriName; }
        private static bool Installed(string model) { return File.Exists(Piper) && File.Exists(model) && File.Exists(model + ".json"); }
        // The installer verifies the model hashes. Recheck lengths cheaply at use
        // time too, so a partial repair cannot select a truncated speech model.
        private static bool Complete(string path,long size)
        {
            try { var info=new FileInfo(path); return info.Exists && info.Length==size; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        internal static bool HasDictation { get { return File.Exists(Whisper) && Complete(English,190098681) && Complete(Vad,885098); } }
        private static bool HasMultilingual { get { return Complete(Multilingual,59707625); } }

        // A dying process can close stdin partway through a local decode. Allow
        // one fresh, smaller thread pool within the original timeout. Never
        // retry empty transcripts, cancelled requests, or time-critical cut-ins.
        internal static async Task<byte[]> WhisperWorker(Func<int,int,Task<byte[]>> launch, int seconds,
            CancellationToken token, bool interruption=false)
        {
            token.ThrowIfCancellationRequested();
            var elapsed=Stopwatch.StartNew();
            try { return await launch(Math.Min(6,Environment.ProcessorCount),seconds).ConfigureAwait(false); }
            catch (IOException ex)
            {
                token.ThrowIfCancellationRequested();
                if (interruption || ex is FileNotFoundException || ex is DirectoryNotFoundException ||
                    elapsed.ElapsedMilliseconds>=2000 || !HasDictation) throw;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                token.ThrowIfCancellationRequested();
                if (interruption || (ex.NativeErrorCode!=8 && ex.NativeErrorCode!=14 && ex.NativeErrorCode!=1455) ||
                    elapsed.ElapsedMilliseconds>=2000 || !HasDictation) throw;
            }
            await Task.Delay(75,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return await launch(Math.Min(2,Environment.ProcessorCount),
                Math.Max(1,seconds-(int)Math.Ceiling(elapsed.Elapsed.TotalSeconds))).ConfigureAwait(false);
        }

        // Only fixed, installed programs and application-owned options enter the command line.
        // Text and audio travel through anonymous pipes. No recordings are written to disk.
        private static async Task<byte[]> Run(string exe, string options, byte[] input, int limit, CancellationToken token, int timeoutSeconds = 40, bool cutIn = false)
        {
            token.ThrowIfCancellationRequested();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var process = new Process { StartInfo = new ProcessStartInfo(exe, options) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe),
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            } })
            {
                MemoryBudget.PrepareWorkers();
                process.Start();
                if (!MemoryBudget.AddWorker(process.Handle))
                {
                    Stop(process);
                    throw new IOException("Windows could not apply the speech worker memory budget.");
                }
                // One short, bounded cut-in decode may compete with ongoing chat
                // and dictation. Never elevate the UI, model server or playback.
                if (cutIn)
                {
                    try { process.PriorityClass = ProcessPriorityClass.AboveNormal; }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (UnauthorizedAccessException) { }
                }
                timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                using (timeout.Token.Register(() => Stop(process)))
                using (var output = new MemoryStream())
                {
                    try
                    {
                        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
                        var feed = Feed(process, input);
                        var buffer = new byte[16384];
                        int count;
                        while ((count = await process.StandardOutput.BaseStream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                        {
                            if (output.Length + count > limit) throw new InvalidDataException("Speech output exceeded its limit.");
                            output.Write(buffer, 0, count);
                        }
                        await Task.WhenAll(feed, errors).ConfigureAwait(false);
                        process.WaitForExit();
                        timeout.Token.ThrowIfCancellationRequested();
                        if (process.ExitCode != 0) throw new IOException("Local speech engine stopped.");
                        return output.ToArray();
                    }
                    catch (Exception)
                    {
                        token.ThrowIfCancellationRequested();
                        if (timeout.IsCancellationRequested) throw new IOException("Local speech engine timed out.");
                        throw;
                    }
                    finally { Stop(process); }
                }
            }
        }

        private static async Task Feed(Process process, byte[] bytes)
        {
            using (var pipe = process.StandardInput.BaseStream)
                await pipe.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        }

        private static void Stop(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        internal static async Task<byte[]> Synthesize(string text, int rate, CancellationToken token, string selected = null,
            bool fixedCue = false)
        {
            string line = PiperLine(text);
            var speed = (1.0 / (1 + Math.Max(-5, Math.Min(5, rate)) * 0.07)).ToString("0.000", CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(selected) && !IsPiper(selected)) throw new IOException("Unknown local source.");
            string model = selected == CoriName ? Cori : Voice;
            // Use the same model settings for a wake acknowledgement and every reply segment.
            const string delivery = " --noise_scale 0 --noise_w 0 --sentence_silence 0.15";
            var raw = await Run(Piper, "-q -m \"" + model + "\" --output_raw --length_scale " + speed + delivery,
                Encoding.UTF8.GetBytes(line + "\n"), 8000000, token).ConfigureAwait(false);
            return FinishPiper(raw, selected, fixedCue);
        }

        private static string PiperLine(string text)
        {
            string line = Regex.Replace(WindowsSpeech.BoundedReply(text), @"\s+", " ");
            return Regex.Replace(line, @"\b" + RoninIdentity.Spelling + @"(?!\w)", RoninIdentity.Spoken, RegexOptions.IgnoreCase);
        }

        private static byte[] FinishPiper(byte[] raw, string selected, bool fixedCue)
        {
            if (raw.Length < 200 || raw.Length % 2 != 0) throw new InvalidDataException("Empty speech.");
            SpeechLevel.Balance(raw, PiperSampleRate);
            return Wave(SpeechLevel.TrimPadding(raw, PiperSampleRate, fixedCue ? 40 : 110), PiperSampleRate);
        }

        internal static async Task<byte[]> SynthesizeWakeCue(int rate, CancellationToken token, string selected)
        {
            token.ThrowIfCancellationRequested();
            lock (cueGate)
            {
                if (cue != null && cueVoice == selected && cueRate == rate)
                    return cue;
            }
            var wave = await Synthesize("Yes, sir.", rate, token, selected, fixedCue: true).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            lock (cueGate)
            {
                cueVoice = selected;
                cueRate = rate;
                cue = wave;
            }
            return wave;
        }

        internal static byte[] Wave(byte[] pcm, int sampleRate, bool padForDictation = false)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = new WaveFileWriter(stream, new WaveFormat(sampleRate, 16, 1)))
                {
                    var margin = padForDictation ? new byte[sampleRate * 2 * 150 / 1000] : null;
                    if (margin != null) writer.Write(margin, 0, margin.Length);
                    writer.Write(pcm, 0, pcm.Length);
                    if (margin != null) writer.Write(margin, 0, margin.Length);
                }
                return stream.ToArray();
            }
        }

        internal static async Task<AudioOutcome> Recognize(Stream fixture, CancellationToken token, Action<string> status,
            Action<int> level, Task release = null, Guid trace = default(Guid), Action<byte[]> preview = null)
        {
            if (fixture == null)
                return await RecognizeCapture((quiet, resumed) => SpeechMicrophone.Record(token, status, level, quiet, resumed, release, trace),
                    token, status, preview).ConfigureAwait(false);
            return await Decode(DictationWave(fixture), status, token).ConfigureAwait(false);
        }

        internal static byte[] DictationWave(Stream fixture)
        {
            using (var reader = new WaveFileReader(fixture))
            using (var pcm = new MemoryStream())
            {
                if (reader.WaveFormat.Channels != 1 || reader.TotalTime.TotalSeconds > 31)
                    throw new InvalidDataException("Expected a short mono test recording.");
                var samples = new WdlResamplingSampleProvider(reader.ToSampleProvider(), 16000);
                var resampled = new SampleToWaveProvider16(samples);
                byte[] buffer = new byte[8192];
                int count;
                while ((count = resampled.Read(buffer, 0, buffer.Length)) > 0) pcm.Write(buffer, 0, count);
                return Wave(pcm.ToArray(), 16000, true);
            }
        }

        internal static async Task<AudioOutcome> RecognizeCapture(Func<Action<byte[]>, Action, Task<byte[]>> capture,
            CancellationToken token, Action<string> status, Action<byte[]> preview = null)
        {
            using (var prefix = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                Task<AudioOutcome> pending = null;
                try
                {
                    var captured = await capture(
                        wave => pending = Task.Run(() => DecodePrefix(wave, prefix.Token)),
                        prefix.Cancel).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (captured == null)
                        return new AudioOutcome(null, "I didn't hear clear speech. Press Talk to try again.");
                    if(preview!=null)preview(captured);
                    if (pending != null)
                    {
                        status("Transcribing…");
                        var early = await pending.ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        if (!prefix.IsCancellationRequested && early != null && !string.IsNullOrWhiteSpace(early.Transcript))
                            return early;
                    }
                    token.ThrowIfCancellationRequested();
                    return await DecodeLive(captured, status, token).ConfigureAwait(false);
                }
                finally
                {
                    prefix.Cancel();
                    if (pending != null && !pending.IsCompleted) pending.GetAwaiter().GetResult();
                }
            }
        }

        private static async Task<AudioOutcome> DecodePrefix(byte[] wav, CancellationToken token)
        {
            try { return await DecodeLive(wav, delegate {}, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return null; }
            catch (IOException) { return null; }
        }

        internal static async Task<AudioOutcome> DecodeLive(byte[] wav, Action<string> status, CancellationToken token)
        {
            var quick = await WindowsSpeech.TryFastCommand(wav, token).ConfigureAwait(false);
            // A short grammar can confidently mistake a real "stop" for "start".
            // Check the recording rather than replacing one word with its opposite.
            if (quick != null && quick.Transcript != null && !DreamPair(quick.Transcript)) return quick;
            return await Decode(wav, status, token, dreamCheck:quick != null && quick.Transcript != null).ConfigureAwait(false);
        }

        private static bool DreamPair(string text)
        {
            return Regex.IsMatch(text, @"\A(?:(?:hey )?ronin[, ]+)?(?:start|stop|stock) dream mode[.?!]*\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static string DreamQualifier(string text)
        {
            return Regex.Match(text ?? "", @"\A(how do i|how can i|do not|don't) (?:start|stop|stock) dream mode[.?!]*\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Groups[1].Value;
        }

        internal static string ConfirmMusic(string candidate,string transcript)
        {
            if (VoicePolicy.StrictWake || !MusicCandidate(candidate)) return null;
            string clean=Regex.Replace((transcript ?? "").ToLowerInvariant().Replace('’','\''),@"[\s,.?!]+"," ").Trim();
            var match=Regex.Match(clean,@"\A(hey )?ronin (play (?:a |at)?tune|wake up (?:daddy(?:'?s| is)|dad is) home)\z");
            if (!match.Success || (!VoicePolicy.ShortWake && !match.Groups[1].Success)) return null;
            bool tune=match.Groups[2].Value.StartsWith("play ",StringComparison.Ordinal);
            if (tune != candidate.ToLowerInvariant().Contains("play ")) return null;
            if (tune && clean==match.Groups[2].Value) return null;
            return tune ? "play a tune" : FilmProtocols.HomeWake;
        }

        internal static bool MusicCandidate(string text)
        {
            return Regex.IsMatch(text ?? "", @"\A(?:hey )?ronin (?:play (?:a )?tune|wake up daddy(?:'s| is) home)\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        internal static async Task<string> VerifyShortWake(byte[] wav, string candidate, CancellationToken token)
        {
            // The music grammar and the independent transcription must agree.
            // A music verb alone or an address alone is never sufficient.
            bool tune = MusicCandidate(candidate) && candidate.IndexOf("play ",StringComparison.OrdinalIgnoreCase)>=0;
            var decoded = await Decode(wav,delegate{},token,dreamCheck:!tune).ConfigureAwait(false);
            if (MusicCandidate(candidate))
            {
                return ConfirmMusic(candidate,decoded.Transcript);
            }
            var match = Regex.Match(decoded.Transcript ?? "", @"\A(hey[ ,]+)?ronin[ ,.!?]+((?:start|stop|enter) dream mode)[.?!]*\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success || (!match.Groups[1].Success && !VoicePolicy.ShortWake)) return null;
            return match.Groups[2].Value.ToLowerInvariant();
        }

        // A conflicting dimension is a reason to listen to the original WAV again,
        // never a licence to reinterpret kilograms as force. Only accept a complete,
        // read-only conversion with exactly the same numeric token on both passes.
        private const string Conversion = @"\A(?:(?:what(?:'s| is)?|convert) )?(?<value>-?\d{1,10}(?:\.\d{1,8})?)\s*";
        private const string End = @"[.?!]*\z";
        private const RegexOptions UnitFlags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex UncertainUnits = new Regex(Conversion +
            @"(?:(?<force>(?:kg|k) new ?t[a-z']{2,8} (?:in|to|into) (?:newtons?|n))|" +
            @"(?<distance>km2 *(?:m|metres?|meters?))|" +
            @"(?<pressure>(?<source>mpc|mpa|megapascals?|bar) (?:in|to|into|and) (?:[a-z]{1,9} pass?cal'?s?|qpc|key lpc)))" + End,UnitFlags);
        private static bool NeedsUnitCheck(string heard)
        {
            if (heard.Length > 96) return false;
            var parse = UncertainUnits.Match(heard);
            if (!parse.Success) return false;
            return !parse.Groups["pressure"].Success || parse.Groups["source"].Value.Equals("mpc",StringComparison.OrdinalIgnoreCase)
                || !Regex.IsMatch(heard,@"\b(?:killa|kie?la|keala|keeler|killer|kilo|kiva|kewa) pass?cal'?s?" + End,UnitFlags);
        }

        internal static bool VerifiedUnits(string original, string candidate)
        {
            if (String.IsNullOrWhiteSpace(candidate) || candidate.Length > 96) return false;
            var heard = UncertainUnits.Match(original);
            if (!heard.Success) return false;
            string pair = heard.Groups["force"].Success ? @"(?:kn|kilo ?newtons?) (?:in|to|into) (?:newtons?|n)" :
                heard.Groups["distance"].Success ? @"(?:km|kilomet(?:re|er)s?) (?:in|to|into) (?:m|met(?:re|er)s?)" :
                (heard.Groups["source"].Value.Equals("bar",StringComparison.OrdinalIgnoreCase) ? "bar" : @"(?:mpa|mega ?pascals?)") +
                @" (?:in|to|into) (?:kpa|kilo ?pascals?)";
            var second = Regex.Match(candidate,Conversion + pair + End, UnitFlags);
            return second.Success && heard.Groups["value"].Value == second.Groups["value"].Value;
        }

        internal static async Task<string> DecodeInterruption(byte[] wave, CancellationToken token, bool vowel = false)
        {
            var outcome = await Decode(wave, delegate { }, token, interruption: true, vowel: vowel).ConfigureAwait(false);
            return outcome.Transcript;
        }

        private static async Task<AudioOutcome> Decode(byte[] wav, Action<string> status, CancellationToken token, bool interruption = false, bool vowel = false, bool dreamCheck = false, bool englishCheck = false, bool technical = false, bool mechanical = false)
        {
            token.ThrowIfCancellationRequested();
            status("Transcribing with Whisper…");
            // Whisper uses 50 encoder frames/second. Keep a margin and its full window for longer requests.
            bool shortClip = wav.Length <= 16000 * 2 * 6;
            int minimum = wav.Length <= 16000 * 2 * 4 ? 384 : shortClip ? 512 : 768;
            int context = Math.Max(minimum, Math.Min(1500, (wav.Length / 640) + 150));
            string search = shortClip ? " -bo 1 -bs 1" : "";
            // A short cut-in has already passed the local speech gate. Avoid
            // resampling the same word at progressively higher temperatures.
            if (interruption)
            {
                context = vowel ? 192 : 256;
                if (!vowel) search += " -nf -vspd 125";
            }
            // An acoustically gated short /ɔɪ/ often decodes as "boy". Include
            // its confusables rather than prompting with the activation word alone.
            bool useBase = shortClip && !englishCheck && !interruption && HasMultilingual;
            string prompt = vowel ? " --prompt \"Boy, oil, Oi! Oh, why? I.\"" : interruption ?
                " --prompt \"How long? Go on. Hang on. Hold on. All right. Stop. Shop.\"" :
                !useBase ? " --prompt \""+ RoninIdentity.FullWake + ". How much RAM am I using? Check my reminders. Cancel break timer. Brave Browser, Microsoft Teams, Great Launcher, File Explorer, Steam, Prime Video, Netflix, Disney Plus.\"" :
                " --prompt \"British English: " + RoninIdentity.Spoken + ", sharks, porpoises, bears, giraffes, dolphins, killer whales, an orca, orcas. Ireland, Wales, Italy, torque, aluminium, carbon fibre, gears, processors, rap, cricket, cars, tea. "+ RoninIdentity.FullWake + ". Brief me. Clear my screen. How much RAM am I using? Check my reminders. Cancel break timer. Brave Browser, Microsoft Teams, Great Launcher, File Explorer, Notepad, Steam, Prime Video, Netflix, Disney Plus.\"";
            // A non-dash output prefix enables stdout segment callbacks on Windows. No output file format is selected.
            // Keep the cut-in classifier's calibrated model and use the larger
            // English model on long dictation. Older speech packs remain usable.
            // The small English model distinguishes the short Oi glide. The faster
            // multilingual model handles complete consonant-led interruption words.
            string model = useBase || (interruption && !vowel && HasMultilingual) ? Multilingual : English;
            if (useBase)
            {
                // Too little encoder context can loop the last few words.
                // Avoid temperature retries that amplify these loops.
                context = Math.Max(context, 512);
                search += " -nf";
            }
            // Start and stop share the onset and the rest of this command.
            // Use more audio context without a vocabulary prompt for this pair.
            // The command vocabulary helps short requests, but biases longer
            // sentences towards app names. Keep a single pass for normal speech.
            if (dreamCheck || (!interruption && wav.Length > 44 + 4 * 16000 * 2))
            {
                prompt = "";
                context = Math.Max(context, 768);
            }
            if (technical)
            {
                model = Multilingual;
                prompt = mechanical ? " --prompt \"British engineering units. Kilonewtons in newtons. Bar in kilopascals. Kilograms, newtons and pascals.\"" :
                    " --prompt \"British engineering. Convert kilonewtons to newtons, kilometres to metres, megapascals to kilopascals. Kilograms. Square kilometres. Bar. Watts.\"";
                context = 512;
                search = " -bo 1 -bs 1 -nf";
            }
            var bytes = await WhisperWorker((threads,seconds)=>Run(Whisper, "-m \"" + model + "\" --vad -vm \"" + Vad +
                "\" -vp 350 -vsd 600 -l en -ng -nt -np -sns" + prompt + " -of transcript -t " +
                threads.ToString(CultureInfo.InvariantCulture) + " -ac " +
                context.ToString(CultureInfo.InvariantCulture) + search + " -f -",
                wav, 8192, token, seconds, interruption), shortClip ? 10 : 16, token, interruption).ConfigureAwait(false);
            string heard = Regex.Replace(Encoding.UTF8.GetString(bytes).Trim(), @"\s+", " ");
            if (!interruption)
            {
                heard = Regex.Replace(heard, @"\A(cancel|pause|resume) (break|focus) timeer(?=[.?!,]*\z)", "$1 $2 timer", RegexOptions.IgnoreCase);
                heard = Regex.Replace(heard, @"\Alock-in(?= for \d)", "Lock in", RegexOptions.IgnoreCase);
            }
            if (useBase && !dreamCheck && !technical)
            {
                if (NeedsUnitCheck(heard))
                {
                    using (var bound = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        bound.CancelAfter(2200);
                        try
                        {
                            var second = await Decode(wav, delegate {}, bound.Token, englishCheck:true, technical:true,
                                mechanical:Regex.IsMatch(heard,@"\bbar\b|\bnewtons?\b",UnitFlags)).ConfigureAwait(false);
                            if (VerifiedUnits(heard, second.Transcript)) return second;
                        }
                        catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); }
                        catch (IOException) { token.ThrowIfCancellationRequested(); }
                        catch (System.ComponentModel.Win32Exception) { token.ThrowIfCancellationRequested(); }
                    }
                }
                if (DreamPair(heard)) return await Decode(wav, status, token, dreamCheck:true).ConfigureAwait(false);
                string qualifier = DreamQualifier(heard);
                if (qualifier.Length > 0)
                {
                    // A second reading must never turn a question or a refusal into an action.
                    var checkedText = await Decode(wav, status, token, dreamCheck:true, englishCheck:true).ConfigureAwait(false);
                    if (qualifier.Equals(DreamQualifier(checkedText.Transcript), StringComparison.OrdinalIgnoreCase))
                        return checkedText;
                }
            }
            if (heard.Length == 0 || heard == "[BLANK_AUDIO]" || heard.StartsWith("[") || heard.StartsWith("("))
                return new AudioOutcome(null, "I couldn't make that out. Press Talk to try again.");
            if (heard.Length > 240) return new AudioOutcome(null, "That was too long. Try one shorter request.");
            return new AudioOutcome(heard, "Voice ready.");
        }
    }
}
