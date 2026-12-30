using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Platform
{
    internal static class ReplyInterruption
    {
        internal const string Speaking = "Speaking · mic active · say “Stop”, “Hang on” or “Oi”, or press F8.";
        internal const int WhisperCutInDeadlineMs = 1850;
        internal static bool HasEchoCancellation
        {
            get
            {
                string root = AppDomain.CurrentDomain.BaseDirectory;
                return System.IO.File.Exists(System.IO.Path.Combine(root, EchoProcessor.BridgeFile)) &&
                    System.IO.File.Exists(System.IO.Path.Combine(root, "webrtc-audio-processing-3-1.dll"));
            }
        }

        // A generated reply can contain the activation phrase itself, including across a chunk boundary.
        internal static string EchoContext(string previous, string current)
        {
            if (string.IsNullOrWhiteSpace(previous)) return current;
            // Keep both words of a phrase ending the previous segment, as
            // well as phrases split across two segments.
            var words = Regex.Split(previous.Trim(), @"\s+");
            int count = Math.Min(3, words.Length);
            return string.Join(" ", words, words.Length - count, count) + " " + current;
        }

        // Only applied to an automatic follow-up which started hearing speech
        // immediately. Never rewrite a command or strip a possibly negated prefix.
        internal static bool IsReplyTail(string reply, string heard)
        {
            if (string.IsNullOrWhiteSpace(reply) || string.IsNullOrWhiteSpace(heard)) return false;
            var words = Regex.Replace(heard.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
            if (words.Length < 5 || words.IndexOf(' ') < 0) return false;
            var spoken = Regex.Replace(reply.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();
            return (" " + spoken).EndsWith(" " + words, StringComparison.Ordinal);
        }

        internal static bool EchoRisk(string text)
        {
            return string.IsNullOrEmpty(text) || Regex.IsMatch(text,
                @"\b(?:(?:hang|hold)\W+on\b|hangong\b|stop\b|wait\b|cancel\W+that\b|o[iy]\b|hey\W+(?:ronin\b|r\.o\.n\.i\.n\b))",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        internal static bool IsStopPhrase(string text)
        {
            return Regex.IsMatch(text, @"\A(?:(?:can|could|will) you[ ,]+)?(?:(?:ronin|please)[ ,]+)?(?:just )?stop(?: (?:talking|speaking|it))?(?:[ ,]+now)?(?:[ ,]+(?:ronin|please))?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static readonly string[] PageWords = { "", "one", "two", "three", "four", "five", "six", "seven", "eight" };
        internal static int PageRevision(string text, bool requireWait)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 90) return 0;
            var match = Regex.Match(text.Trim(), @"\A(?:(?:ronin|please)[ ,]+)?(?:(wait)[ ,.!?-]+)?(?:only|just) page (one|two|three|four|five|six|seven|eight|[1-9][0-9]{0,2})(?:[ ,]+please)?[.!?]*\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success || (requireWait && !match.Groups[1].Success)) return 0;
            int number;
            string page = match.Groups[2].Value.ToLowerInvariant();
            return int.TryParse(page, out number) ? number : Array.IndexOf(PageWords, page);
        }

        internal static bool CancelPhrase(string text)
        {
            return !string.IsNullOrWhiteSpace(text) && Regex.IsMatch(text.Trim(),
                @"\Acancel that(?:[.?!,]*\s+cancel that){0,2}[.?!,]*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        internal static bool AcceptPhrase(string text, string reply)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            if (PageRevision(text, true) > 0)
                return !Regex.IsMatch(reply ?? "", @"\b(?:wait|weight|page)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            string phrase = CanonicalCue(text);
            if (!WindowsSpeech.IsInterruptionPhrase(phrase)) return false;
            // Windows can transcribe the homophone "weight" as "wait".
            // Other interruption words remain available during that reply.
            if (phrase == "wait" && Regex.IsMatch(reply ?? "", @"\bweight\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
            if (string.IsNullOrEmpty(reply) || !EchoRisk(reply)) return true;
            string pattern = phrase == "hang on" ? @"(?:hang\W+on|hangong)" :
                phrase == "oi" || phrase == "oy" ? "o[iy]" :
                phrase == "hey ronin" ? @"hey\W+(?:ronin|r\.o\.n\.i\.n)" :
                phrase.Replace(" ", @"\W+");
            return !Regex.IsMatch(reply, @"\b" + pattern + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        internal static string CanonicalCue(string text)
        {
            string phrase = (text ?? "").Trim().TrimEnd('?', '.', '!', ',', ' ').ToLowerInvariant();
            // A greeting alone is not an interruption. Strip an address only
            // before these two controls, then require a whole command below.
            phrase = Regex.Replace(phrase,
                @"\A(?:please[ ,]+)?(?:hey[ ,]+)?ronin[ ,.!?]+(?=(?:please[ ,]+)?(?:hang|(?:just )?stop)\b)", "");
            // Whisper sometimes duplicates a short command. Never take a prefix
            // of an unrelated sentence, or relax this rule for a lone vowel.
            if (phrase == "hangong" || Regex.IsMatch(phrase, @"\A(?:please,?\s+)?hang(?:[\s,\-]+)on(?:[,.!]?\s+(?:ronin|please))?\z")) phrase = "hang on";
            else if (Regex.IsMatch(phrase, @"\Ao[iy][,.!]?\s+ronin\z")) phrase = "oi";
            else if (Regex.IsMatch(phrase, @"^hang\s+on(?:[.?!,]*\s+hang\s+on){1,2}$")) phrase = "hang on";
            else if (Regex.IsMatch(phrase, @"^o[iy](?:[.?!,]*\s+o[iy]){1,2}$")) phrase = "oi";
            else phrase = Regex.Replace(phrase, @"^(wait|stop|hold on|cancel that)(?:[.?!,]*\s+\1){1,2}$", "$1");
            return IsStopPhrase(phrase) ? "stop" : phrase;
        }

        internal static string SpeakingStatus(string reply, bool canSeparateStop = false)
        {
            bool stop = canSeparateStop || AcceptPhrase("Stop", reply), hang = AcceptPhrase("Hang on", reply), oi = AcceptPhrase("Oi", reply);
            if (stop && hang && oi) return Speaking;
            var available = new List<string>(3);
            if (stop) available.Add("“Stop”");
            if (hang) available.Add("“Hang on”");
            if (oi) available.Add("“Oi”");
            // When a primary cue is in the reply, offer a supported alternative.
            if (available.Count == 0 && AcceptPhrase("Hold on", reply)) available.Add("“Hold on”");
            if (available.Count == 0 && AcceptPhrase("Wait", reply)) available.Add("“Wait”");
            if (available.Count == 0 && AcceptPhrase("Cancel that", reply)) available.Add("“Cancel that”");
            return available.Count == 0 ? "Speaking · mic active · press F8 to interrupt." :
                "Speaking · mic active · say " + string.Join(" or ", available) + ", or press F8.";
        }

        // Measure voice periodicity before normalisation. Breath and taps can peak
        // well above speech on a close mic. Compare two periods at speech pitches
        // on the existing 30 ms, 16 kHz frame, without allocating a second buffer.
        internal static bool VoicedFrame(byte[] frame)
        {
            for (int lag = 80; lag <= 432; lag += 8)
            {
                double xx = 0, yy = 0, xy = 0, sx = 0, sy = 0;
                int count = 0;
                for (int i = lag; i < frame.Length; i += 8)
                {
                    double x = (short)(frame[i] | frame[i+1] << 8);
                    double y = (short)(frame[i-lag] | frame[i-lag+1] << 8);
                    xx += x*x;
                    yy += y*y;
                    xy += x*y;
                    sx += x;
                    sy += y;
                    count++;
                }
                // A biased microphone or very slow drift can make even a puff
                // look periodic. Correlate the AC component of each window.
                xx -= sx*sx/count;
                yy -= sy*sy/count;
                xy -= sx*sy/count;
                if (xy > 0 && xy*xy > .24 * xx*yy) return true;
            }
            return false;
        }

        private static bool ReadFrame(Stream stream, byte[] frame, CancellationToken token)
        {
            int filled = 0;
            while (filled < frame.Length)
            {
                token.ThrowIfCancellationRequested();
                int count = stream.Read(frame, filled, frame.Length - filled);
                if (count == 0) return false;
                filled += count;
            }
            return true;
        }

        internal static Task<AudioOutcome> Listen(Stream pcm, CancellationToken token, Action<string> status,
            Action interrupt, string reply = null)
        {
            return ListenMeasured(pcm, token, status, interrupt, reply, null);
        }

        // This observer is used by the isolated synthetic replay harness. The
        // runtime does not save recogniser evidence or speech text.
        internal static async Task<AudioOutcome> ListenMeasured(Stream pcm, CancellationToken token, Action<string> status,
            Action interrupt, string reply, Action<string, string> observed,
            bool stopOnly = false, CutInEvidence evidence = null, ClipJoin join = null, StopTiming timing = null)
        {
            token.ThrowIfCancellationRequested();
            const int frameBytes = 960, samplesPerFrame = frameBytes / 2;
            // Leave room for a softly spoken two-word cue and its trailing
            // silence. Never decode a truncated suffix of a longer sentence.
            const int windowFrames = 55, revisionFrames = 75, quietFrames = 4, minimumVoiceFrames = 3;
            var starting = CutInRecognizer.PendingPrimary;
            bool offline = CutInRecognizer.Ready || starting != null;
            bool useWindows = !offline && WindowsSpeech.HasRecognizer, useWhisper = !offline && LocalSpeech.HasDictation;
            if (!offline && !useWindows && !useWhisper && !CutInRecognizer.Starting) return new AudioOutcome(null, null);
            var shortCue = new CutInWindow();
            var tuning=MicrophoneTuning.Current;
            var frame = new byte[frameBytes];
            var ring = new byte[revisionFrames * frameBytes];
            int offset = 0, saved = 0, span = 0;
            int voice = 0, quiet = 0, accepted = 0;
            int classified = 0, classifiedQuiet = 0, pitched = 0;
            double ambient = 50;
            bool oi = AcceptPhrase("oi", reply);
            bool stopAvailable = (offline && evidence != null) || AcceptPhrase("Stop", reply);
            status(stopOnly ? stopAvailable ? "Speaking · mic active · say “Stop” or press F8." :
                "Speaking · mic active · press F8 to interrupt." : SpeakingStatus(reply, stopAvailable));
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var activity = offline ? null : SpeechActivity.Open())
            {
                // A comma after "Wait" can end a grammar match mid-command.
                // Keep the original onset until the next breath or a hard limit.
                // All other cues (including Stop) bypass this grace period.
                string pendingWait = null;
                Action<string,string> commit = (source, phrase) => {
                    if (!lifetime.IsCancellationRequested && Interlocked.Exchange(ref accepted, 1) == 0)
                    {
                        if (observed != null) observed(source, phrase);
                        if (interrupt != null) interrupt();
                    }
                };
                Func<string,string,bool> match = (source, phrase) => {
                    if (stopOnly && CanonicalCue(phrase) != "stop") return false;
                    if (!AcceptPhrase(phrase, reply)) return false;
                    if (phrase.Trim().TrimEnd('.', ',', '!', '?').Equals("wait", StringComparison.OrdinalIgnoreCase))
                        Interlocked.CompareExchange(ref pendingWait, source, null);
                    else commit(source, phrase);
                    return true;
                };
                Task fallback = null;
                var windows = new PhraseQueue((wave, ended) => ProbeWindows(wave, lifetime.Token, match, ended),
                    () => lifetime.IsCancellationRequested || Volatile.Read(ref accepted) != 0);
                byte[] next = null;
                bool nextVowel = false;
                long nextEndpoint = 0;
                int waitFrames = 0, inputFrames = 0;
                try
                {
                    while (!token.IsCancellationRequested && Volatile.Read(ref accepted) == 0)
                    {
                        if (next != null && (fallback == null || fallback.IsCompleted))
                        {
                            // Give the in-process grammar a head start before launching a
                            // model process. The capture loop keeps draining PCM meanwhile.
                            fallback = DecodeInterruption(next, lifetime.Token, word => match("Whisper", word), nextVowel,
                                nextEndpoint, useWindows && !windows.Idle ? 25 : 0);
                            next = null;
                        }
                        // Submit a completed cue before the next blocking microphone
                        // read. A slow or final buffer mustn't hold up recognition.
                        if (!ReadFrame(pcm, frame, token)) break;
                        inputFrames += 3;
                        double energy = 0;
                        for (int i = 0; i < frame.Length; i += 2)
                        {
                            double value = (short)(frame[i] | frame[i + 1] << 8);
                            energy += value * value;
                        }
                        Buffer.BlockCopy(frame, 0, ring, offset, frame.Length);
                        offset = (offset + frame.Length) % ring.Length;
                        saved = Math.Min(saved + frame.Length, ring.Length);
                        // RMS is relative to digital full scale, not a calibrated SPL.
                        // Start near -46 dBFS and allow the threshold to track background
                        // energy with a 9 dB margin. Never learn the user's own voice.
                        double rms = Math.Sqrt(energy / samplesPerFrame);
                        if(timing!=null && rms>=tuning.Trigger(Math.Max(165,ambient*2.82)))timing.Input();
                        // Use just one recognition route on a given utterance. Passing
                        // arbitrary speech to a second, closed grammar after a clear
                        // rejection is a common source of false "Hang on" matches.
                        var phrasePcm = shortCue.Push(rms, ring, offset, saved);
                        if (offline || CutInRecognizer.Ready)
                        {
                            if (join != null) join.Observe(shortCue.Collecting || phrasePcm != null);
                            string deferred = Volatile.Read(ref pendingWait);
                            if (deferred != null && (++waitFrames >= revisionFrames || shortCue.Quiet >= 12))
                            {
                                commit(deferred, "wait");
                                break;
                            }
                            if (phrasePcm == null) continue;
                            if (starting != null)
                            {
                                // Only a complete word can wait. Limit this to the first
                                // endpoint, honour mute immediately and keep the entire
                                // original onset if the detector genuinely fails.
                                if (!starting.IsCompleted)
                                    await Task.WhenAny(starting, Task.Delay(1150, lifetime.Token)).ConfigureAwait(false);
                                lifetime.Token.ThrowIfCancellationRequested();
                                if (starting.IsCanceled) return new AudioOutcome(null, null);
                                starting = null;
                            }
                            string recognised = CutInRecognizer.Hear(phrasePcm, lifetime.Token, shortCue);
                            if (recognised != null)
                            {
                                if (recognised == "stop" && evidence != null &&
                                    evidence.Independent(inputFrames, phrasePcm.Length/320))
                                    commit("Local CTC with independent voice", "stop");
                                else if (recognised.Length != 0) match("Local CTC", recognised);
                                if (join != null) join.Observe(false);
                                continue;
                            }
                            // The decoder was released or unavailable during this cue.
                            // The legacy endpoint detector did not see its beginning.
                            // Replay the complete, owned candidate once, never just
                            // the trailing silence. A recognised non-command above
                            // is final and must not be forced through a small grammar.
                            lifetime.Token.ThrowIfCancellationRequested();
                            if (join != null) join.Observe(false);
                            offline = false;
                            useWindows = WindowsSpeech.HasRecognizer;
                            useWhisper = LocalSpeech.HasDictation;
                            if (!useWindows && !useWhisper) return new AudioOutcome(null, null);
                            SpeechLevel.Balance(phrasePcm, 16000);
                            byte[] complete = LocalSpeech.Wave(phrasePcm,16000,true);
                            if (useWindows) windows.Submit(complete, true);
                            if (useWhisper)
                            {
                                next = complete;
                                nextVowel = oi && InterruptionVowel.RisingVowel(phrasePcm);
                                nextEndpoint = Stopwatch.GetTimestamp();
                            }
                            pitched = classified = classifiedQuiet = voice = span = quiet = 0;
                            continue;
                        }
                        bool loud = rms >= tuning.Trigger(Math.Max(165, Math.Min(600, ambient * 2.82)));
                        bool speech = activity == null ? loud : activity.IsSpeech(frame, samplesPerFrame);
                        string waiting = Volatile.Read(ref pendingWait);
                        if (waiting != null && (++waitFrames >= revisionFrames ||
                            // Once Windows has finished the phrase, a speculative
                            // Whisper replay mustn't delay a confirmed standalone Wait.
                            (quiet >= 12 && !loud && !speech && windows.Idle)))
                        {
                            commit(waiting, "wait");
                            break;
                        }
                        if (!speech && voice == 0)
                            ambient += .05 * (Math.Min(300, rms) - ambient);
                        if (loud && VoicedFrame(frame)) pitched++;
                        if (speech)
                        {
                            classified++;
                            classifiedQuiet = 0;
                        }
                        // Keep the first syllable through a brief gap in “hang on”.
                        else if (++classifiedQuiet > 11)
                        {
                            // Persistent non-speech (e.g. a fan) must not stretch the
                            // next utterance past the length of the rolling buffer.
                            classified = pitched = voice = span = 0;
                        }
                        if (voice > 0 || loud) span++;
                        if (loud)
                        {
                            voice++;
                            quiet = 0;
                        }
                        else if (++quiet > 11) pitched = voice = span = 0;
                        // Never pad a rolling fragment with silence and pass it off as
                        // a finished command. An echo of a longer sentence can sound
                        // like "wait" half-way through. Only decode at a real pause,
                        // with both voice and energy evidence BEFORE level boosting.
                        if (pitched < 2 || voice < minimumVoiceFrames || classified < minimumVoiceFrames) continue;
                        bool atPause = classifiedQuiet == quietFrames;
                        // For a definite drop in energy the local grammar can start
                        // one frame earlier. Whisper still needs the full VAD pause.
                        bool energyPause = quiet == quietFrames - 1 && classifiedQuiet < quietFrames;
                        if (!atPause && !energyPause) continue;
                        // A clipped suffix of sustained playback can be forced into a
                        // short word by a closed grammar. Only offer complete phrases.
                        if (span > (waiting == null ? windowFrames : revisionFrames)) continue;
                        int length = Math.Min(saved, Math.Min(span + 6, waiting == null ? windowFrames : revisionFrames) * frameBytes);
                        var candidate = new byte[length];
                        int first = (offset - length + ring.Length) % ring.Length;
                        int count = Math.Min(length, ring.Length - first);
                        Buffer.BlockCopy(ring, first, candidate, 0, count);
                        Buffer.BlockCopy(ring, 0, candidate, count, length - count);
                        SpeechLevel.Balance(candidate, 16000);
                        byte[] wav = LocalSpeech.Wave(candidate, 16000, true);
                        if (useWhisper && atPause)
                        {
                            // Keep the capture reader moving while the CPU model works. At most one
                            // decoder and one queued candidate are retained per playback chunk.
                            next = wav;
                            nextVowel = oi && InterruptionVowel.RisingVowel(candidate);
                            nextEndpoint = Stopwatch.GetTimestamp();
                        }
                        if (useWindows) windows.Submit(wav, atPause);
                    }
                    token.ThrowIfCancellationRequested();
                    if (Volatile.Read(ref accepted) == 0) await windows.Completion.ConfigureAwait(false);
                    if (Volatile.Read(ref accepted) == 0 && fallback != null) await fallback.ConfigureAwait(false);
                    if (Volatile.Read(ref accepted) == 0 && next != null)
                        await DecodeInterruption(next, lifetime.Token, word => match("Whisper", word), nextVowel,
                            nextEndpoint).ConfigureAwait(false);
                    if (pendingWait != null) commit(pendingWait, "wait");
                    bool woke = Volatile.Read(ref accepted) != 0;
                    return new AudioOutcome(null, woke ? "Wake detected." : null, woke: woke);
                }
                finally
                {
                    if (join != null) join.Observe(false);
                    lifetime.Cancel();
                    if (fallback != null) fallback.GetAwaiter().GetResult();
                    windows.Completion.GetAwaiter().GetResult();
                }
            }
        }

        // A short phrase can finish while Windows is still decoding its first
        // syllable. Do not drop the one frame where quiet reaches the threshold.
        // Keep one decoder and at most the most recent complete phrase.
        internal sealed class PhraseQueue
        {
            private readonly object gate = new object();
            private readonly Func<byte[], bool, Task> decode;
            private readonly Func<bool> stopped;
            private byte[] pending;
            private bool busy;
            internal Task Completion { get; private set; }
            internal bool Idle { get { lock (gate) return !busy; } }

            internal PhraseQueue(Func<byte[], bool, Task> decode, Func<bool> stopped)
            {
                this.decode = decode;
                this.stopped = stopped;
                Completion = Task.CompletedTask;
            }

            internal void Submit(byte[] wave, bool ended)
            {
                lock (gate)
                {
                    if (busy)
                    {
                        if (ended) pending = wave;
                        return;
                    }
                    busy = true;
                    Completion = Task.Run(() => Drain(wave, ended));
                }
            }

            private async Task Drain(byte[] wave, bool ended)
            {
                while (true)
                {
                    if (!stopped()) await decode(wave, ended).ConfigureAwait(false);
                    lock (gate)
                    {
                        wave = pending;
                        pending = null;
                        ended = true;
                        if (wave == null || stopped()) { busy = false; return; }
                    }
                }
            }
        }

        private static async Task ProbeWindows(byte[] wave, CancellationToken token, Func<string,string,bool> match, bool ended)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var audio = new MemoryStream(wave, false))
            {
                deadline.CancelAfter(700);
                var result = await WakeResult(WindowsSpeech.Recognize(true, deadline.Token, delegate { }, audio,
                    speaking: true, onInterrupted: word => match("Windows", word), completedPhrase: ended)).ConfigureAwait(false);
                // A quick "hang on" can merge into one syllable. Recheck only a complete
                // short utterance at a slower speed, inside the same deadline and confidence gate.
                if (!ended || result == null || result.Woke || deadline.IsCancellationRequested ||
                    wave.Length < 14000 || wave.Length > 55000) return;
                audio.Position = 0;
                using (var reader = new NAudio.Wave.WaveFileReader(audio))
                {
                    byte[] pcm = new byte[reader.Length];
                    if (reader.Read(pcm, 0, pcm.Length) != pcm.Length) return;
                    // Preserve the original onset evidence. Slowing the recording
                    // changes the duration of both the glide and any consonant.
                    bool glide = InterruptionVowel.OpenOnset(pcm);
                    int rate = glide && InterruptionVowel.RoundedGlide(pcm) ? 75 : 90;
                    int n = (pcm.Length/2 - 1) * 100 / rate;
                    var slower = new byte[2*n];
                    for (int i = 0; i < n; i++)
                    {
                        int j = 2 * (i * rate / 100), fraction = i * rate % 100;
                        int a = (short)(pcm[j] | pcm[j+1] << 8);
                        int b = (short)(pcm[j+2] | pcm[j+3] << 8);
                        int value = a + (b-a) * fraction / 100;
                        slower[2*i] = (byte)value;
                        slower[2*i+1] = (byte)(value >> 8);
                    }
                    using (var retry = new MemoryStream(LocalSpeech.Wave(slower, 16000), false))
                        await WakeResult(WindowsSpeech.Recognize(true, deadline.Token, delegate { }, retry,
                            speaking: true, onInterrupted: text => (text.Equals("hang on", StringComparison.OrdinalIgnoreCase) ||
                                (glide && text.Equals("oi", StringComparison.OrdinalIgnoreCase)) ||
                                text.Equals("stop",StringComparison.OrdinalIgnoreCase)) &&
                                match("Windows slow replay", text),
                            completedPhrase: true, replayVowel: glide)).ConfigureAwait(false);
                }
            }
        }

        internal static int RemainingCutInTime(long endpoint, long now)
        {
            double elapsed = Math.Max(0, now - endpoint) * (1000d / Stopwatch.Frequency);
            return Math.Max(0, (int)Math.Ceiling(WhisperCutInDeadlineMs - elapsed));
        }

        private static async Task DecodeInterruption(byte[] wave, CancellationToken token, Func<string,bool> match,
            bool vowel, long endpoint, int headStart = 0)
        {
            int remaining = RemainingCutInTime(endpoint, Stopwatch.GetTimestamp());
            if (remaining == 0) return;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(remaining);
                try
                {
                    if (headStart > 0) await Task.Delay(headStart, deadline.Token).ConfigureAwait(false);
                    var heard = await LocalSpeech.DecodeInterruption(wave, deadline.Token, vowel).ConfigureAwait(false);
                    if (deadline.IsCancellationRequested || RemainingCutInTime(endpoint, Stopwatch.GetTimestamp()) == 0) return;
                    if (vowel && heard != null &&
                        Regex.IsMatch(heard, @"^o[iy](?:[.?!,]*\s+o[iy]){0,2}[.?!]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    {
                        match("oi");
                        return;
                    }
                    match(heard);
                }
                catch (OperationCanceledException) { }
                catch (IOException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }

        // Keep a control that STARTED during this clip alive at a sentence
        // boundary. The next clip cannot start until the current monitor exits.
        // This object retains no samples, and never arms for a final clip.
        internal sealed class ClipJoin
        {
            internal volatile bool More;
            internal Task Playback;
            private TaskCompletionSource<bool> candidate;
            internal Task Pending
            {
                get
                {
                    var current = Volatile.Read(ref candidate);
                    return current == null ? null : current.Task;
                }
            }

            // Only the current monitor writes this state. A replacement monitor
            // follows teardown of its predecessor, including on mute/unmute.
            internal void Observe(bool active)
            {
                if (!active || !More)
                {
                    var previous = Interlocked.Exchange(ref candidate, null);
                    if (previous != null) previous.TrySetResult(true);
                }
                else if (candidate == null && Playback != null && !Playback.IsCompleted)
                    Volatile.Write(ref candidate, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
            }
        }

        // Practice only. Estimate end of cue from the last above-floor mic
        // frame. The second number starts when a cue is actually accepted.
        // Neither measurement includes a speaker's physical output latency.
        internal sealed class StopTiming
        {
            private long last,accepted,ended;
            internal void Input(){Interlocked.Exchange(ref last,Stopwatch.GetTimestamp());}
            internal void Accept(){Interlocked.Exchange(ref accepted,Stopwatch.GetTimestamp());}
            internal void End(){Interlocked.Exchange(ref ended,Stopwatch.GetTimestamp());}
            private long Delta(long at){return at<=0 || ended<at ? -1 : (long)Math.Round((ended-at)*1000d/Stopwatch.Frequency);}
            internal long CueToEnd {get{return Delta(last);}}
            internal long CancelToEnd {get{return Delta(accepted);}}
        }

        internal static async Task<AudioOutcome> Play(
            Func<CancellationToken, Action<string>, Task<AudioOutcome>> play,
            Func<CancellationToken, Action<string>, Action, Task<AudioOutcome>> listen,
            CancellationToken token, Action<string> status, ClipJoin join = null, StopTiming timing = null)
        {
            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var output = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                // The first playback status can arrive on a media thread under
                // pool pressure. Dispatch the dedicated listener from that signal
                // without another pool hop. Never run the listener itself inline.
                var started = new TaskCompletionSource<bool>();
                var matched = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AudioOutcome> playback = play(output.Token, message =>
                {
                    status(message);
                    if (message == "Speaking.") started.TrySetResult(true);
                });
                if (await Task.WhenAny(started.Task, playback).ConfigureAwait(false) == playback || playback.IsCompleted)
                    return await playback.ConfigureAwait(false);

                // The capture/recognition thread silences this clip directly. Do not
                // wait for a thread-pool continuation during an expensive model call.
                // Only the winner may cancel output. A late result from an already
                // completed player must leave the following sentence alone.
                if (join != null) join.Playback = playback;
                Action cut = () => {
                    if (lifetime.IsCancellationRequested) return;
                    if (playback.IsCompleted && (join == null || join.Pending == null)) return;
                    if (matched.TrySetResult(true))
                    {
                        if(timing!=null)timing.Accept();
                        output.Cancel();
                    }
                };
                Task<AudioOutcome> listening = Task.Factory.StartNew(() => listen(lifetime.Token, status, cut),
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
                AudioOutcome result = null;
                ExceptionDispatchInfo failure = null;
                try
                {
                    var first = await Task.WhenAny(playback, matched.Task, listening).ConfigureAwait(false);
                    if (first == listening && !matched.Task.IsCompleted && !playback.IsCompleted)
                    {
                        var heard = await WakeResult(listening).ConfigureAwait(false);
                        if (heard != null && heard.Woke) cut();
                        else if (!playback.IsCompleted) status("Speaking · F8 to interrupt.");
                    }
                    // Cancellation can finish playback inline before WhenAny runs.
                    // Use the accepted signal, not the scheduling order of the tasks.
                    try { result = await playback.ConfigureAwait(false); }
                    catch (OperationCanceledException) { if (!matched.Task.IsCompleted) throw; }
                    if(timing!=null)timing.End();
                    // A word can straddle two clips. Finish only the existing
                    // candidate, without a fixed inter-sentence delay. Silence,
                    // the final sentence, errors, mute and opt-out never wait.
                    var finishing = join == null ? null : join.Pending;
                    if (finishing != null && result != null && result.Status == "Voice ready." && !matched.Task.IsCompleted)
                        await Task.WhenAny(finishing, matched.Task, listening, Task.Delay(600,lifetime.Token)).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (matched.Task.IsCompleted) result = new AudioOutcome(null, null, interruptedReply: true);
                }
                catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
                finally { lifetime.Cancel(); }

                await WakeResult(listening).ConfigureAwait(false);
                if (failure != null) failure.Throw();
                return result;
            }
        }

        private static async Task<AudioOutcome> WakeResult(Task<AudioOutcome> listening)
        {
            try { return await listening.ConfigureAwait(false); }
            catch (OperationCanceledException) { return null; }
            // Losing the optional monitor must not truncate the spoken answer
            // or undo a cut-in already accepted before capture teardown.
            catch (IOException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (System.Runtime.InteropServices.ExternalException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (TypeLoadException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (NAudio.MmException) { return null; }
        }
    }
}
