using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Platform
{
    // Deliberately whole utterances. Never execute a suffix of "don't stop",
    // "my bus stop", a quote, or an unrelated command containing a control.
    internal static class CutInPhrase
    {
        private static string Command(string heard)
        {
            if (heard.Length == 0 || heard.Length > 90) return "";
            string phrase = Regex.Replace(heard,
                @"^(?:(?:hey|hay) )?(?:ronin|roin|romanin|(?:ron|ro|rome|roam|row|roan|rone) in) (?=(?:please )?(?:stop|hang on)\b)", "");
            phrase = ReplyInterruption.CanonicalCue(Regex.Replace(phrase, @"^stopp(?= (?:talking|speaking|please)$)", "stop"));
            if (phrase == "hang on a minute" || phrase == "hang on a second") return "hang on";
            if (phrase == "hald on") return "hold on";
            if (Regex.IsMatch(phrase, @"^(?:um|uh|mm|erm) stop$")) return "stop";
            if (phrase == "oy") return "oi";
            return WindowsSpeech.IsInterruptionPhrase(phrase) ? phrase : "";
        }

        private static float[] Align(float[] mono, int pad, int speed = 100, int copies = 1)
        {
            int length = mono.Length*100/speed;
            var aligned = new float[length*copies+pad*(copies+1)];
            for (int copy=0; copy<copies; copy++)
            {
                int start = pad + copy*(length+pad);
                if (speed == 100) Array.Copy(mono,0,aligned,start,length);
                else for (int i=0; i<length; i++) aligned[start+i] = mono[i*speed/100];
            }
            return aligned;
        }

        // Multiple checks can need exactly the same view of a disputed word.
        // Memoise only its text for this one detector and one invocation. No
        // transformed buffers, streams or readings survive the utterance.
        private sealed class WordReader
        {
            private readonly float[] mono;
            private readonly Func<float[],string> reader;
            private readonly CancellationToken token;
            private string original, shortPad, longPad, twice;

            internal WordReader(float[] mono, Func<float[],string> reader, CancellationToken token, string known = null)
            {
                this.mono = mono;
                this.reader = reader;
                this.token = token;
                original = known;
            }

            internal string Read(float[] sample)
            {
                token.ThrowIfCancellationRequested();
                string result = reader(sample);
                token.ThrowIfCancellationRequested();
                return result;
            }

            internal string Original { get { return original ?? (original = Read(mono)); } }
            internal string Twice { get { return twice ?? (twice = Read(Align(mono,1280,100,2))); } }
            internal string Padded(int pad)
            {
                if (pad == 960) return shortPad ?? (shortPad = Read(Align(mono,960)));
                if (pad == 1920) return longPad ?? (longPad = Read(Align(mono,1920)));
                return Read(Align(mono,pad));
            }
        }

        // Recheck a short open vowel on the same frame grid regardless of
        // how many quiet samples followed the last utterance. Don't trim a
        // sentence to a word or add text aliases. The entire speech span,
        // the onset and both shoulders must fit in this one syllable.
        private static bool OpenGlide(byte[] pcm, float[] mono, WordReader decode, WordReader verify)
        {
            float peak = 0;
            foreach (float value in mono) peak = Math.Max(peak,Math.Abs(value));
            if (peak < .005) return false;
            int first = 0, end = mono.Length;
            while (first < end && Math.Abs(mono[first]) < peak*.065) first++;
            while (end > first && Math.Abs(mono[end-1]) < peak*.065) end--;
            const int frame = 480, lead = 8*frame, before = 1600, after = 1280;
            int length = end-first;
            if (length < 1600 || length > 7200 || first < before || end+after > mono.Length) return false;
            int size = lead + ((length+frame-1)/frame + 6)*frame;
            var aligned = new byte[2*size];
            int span = before+length+after;
            Buffer.BlockCopy(pcm, 2*(first-before), aligned, 2*(lead-before), 2*span);
            if (!InterruptionVowel.IsolatedOi(aligned) || !InterruptionVowel.OpenOnset(aligned)) return false;

            // Require two readings of both copies with independent models.
            // Use a different frame boundary or rate for the second model.
            var sample = new float[size];
            Array.Copy(mono,first-before,sample,lead-before,span);
            string repeated = decode.Read(Align(sample,1280,100,2));
            float[] check;
            if (repeated == "by by")
            {
                var syllable = new float[span];
                Array.Copy(mono,first-before,syllable,0,span);
                check = Align(syllable,1280,105,2);
            }
            else if (repeated == "boy boy" || repeated == "oi oi" || repeated == "oy oy")
            {
                // Add one frame at the front without shortening the tail.
                var shifted = new float[size+frame];
                Array.Copy(sample,0,shifted,frame,size);
                check = Align(shifted,1280,100,2);
            }
            else return false;
            return Regex.IsMatch(verify.Read(check), @"^(?:boy|o[iy]) (?:boy|o[iy])$");
        }

        private static string Slower(float[] mono, WordReader decode)
        {
            return decode.Read(Align(mono,800,95));
        }

        // A clipped vowel may be reported as a lone consonant. Require
        // some actual friction at the start of the sound before retrying
        // a disagreement. A clean, explicit Stop has no extra work.
        private static bool FricativeOnset(float[] mono, bool requireSingleVowel = false)
        {
            const int size = 160;
            double peak = 0;
            for (int i=0; i+size<=mono.Length; i+=size)
            {
                double energy=0;
                for (int j=i;j<i+size;j++) energy += mono[j]*mono[j];
                if (energy > peak) peak = energy;
            }
            if (peak < .0005) return false;
            int hiss = 0, vowels = 0, voiced = 0, last = -size*8;
            for (int i=0; i+size<=mono.Length; i+=size)
            {
                double energy=0, high=0;
                for (int j=i;j<i+size;j++)
                {
                    double x=mono[j], delta=j==0 ? 0 : x-mono[j-1];
                    energy+=x*x;
                    high+=delta*delta;
                }
                if (energy > peak*.0003 && high > energy*.35 && (voiced < 4 || i-last >= size*6))
                {
                    if (!requireSingleVowel) return true;
                    if (voiced == 0) hiss++;
                }
                if (energy < peak*.075 || high > energy*.35) continue;
                if (i-last >= size*6) vowels++;
                voiced++;
                last = i;
            }
            return requireSingleVowel && hiss >= 2 && vowels == 1 && voiced >= 5 && voiced <= 35;
        }

        // A short syllable can straddle two acoustic frames. If the
        // engines disagree, require the exact whole word from BOTH on
        // a second reading. No fuzzy text match or partial command.
        private static bool BothHear(string cue, float[] sample, WordReader decode,
            WordReader verify, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (decode.Read(sample) != cue) return false;
            token.ThrowIfCancellationRequested();
            return verify.Read(sample) == cue;
        }

        // A close consonant at either end can change the whole command. Keep
        // the second decoder open-vocabulary too, so it can say "stock" or
        // "stomp" instead of being forced to choose one of our control words.
        private static bool ClearStop(float[] mono, WordReader decode, WordReader verify,
            CancellationToken token)
        {
            if (verify != null)
            {
                string independent = verify.Original;
                token.ThrowIfCancellationRequested();
                if (independent == "stop") return true;
                // A closed syllable may get the wrong final consonant. If
                // the independent engine repeats a different whole word,
                // require the same corroboration as any uncertain cue.
                if (Negated(independent)) return false;
                if (StrongNeighbour(independent) && verify.Padded(1920) == independent) return false;
                if ((independent == "sop" || independent == "soap") &&
                    Regex.IsMatch(verify.Padded(960), @"^soa?p$")) return false;
                if ((independent == "star" || independent == "start") && FricativeOnset(mono) &&
                    (decode.Padded(960) == "stop" && verify.Padded(960) == "stop" ||
                     BothHear("stop", Clarify(mono,false),decode,verify,token))) return true;
                if (Regex.IsMatch(independent,
                    @"\b(?:stopwatch|don't|never|not)\b"))
                    return false;
            }
            // With only the primary available, expose a trailing consonant
            // by repeating the entire syllable. Do not ignore a stable
            // competing reading just because it first sounded like Stop.
            if (verify == null)
            {
                string pair = decode.Twice;
                token.ThrowIfCancellationRequested();
                if (pair != "stop stop")
                {
                    string adjusted = decode.Read(LevelSyllable(mono,100));
                    if (Negated(adjusted) || StrongNeighbour(adjusted)) return false;
                    if (Negated(pair) || (adjusted != "stop" && !Regex.IsMatch(pair, @"\bstop\b"))) return false;
                }
            }
            // Re-check the last consonant on two further frame boundaries.
            foreach (int pad in new[] {1920,960})
            {
                token.ThrowIfCancellationRequested();
                string alternative = decode.Padded(pad);
                if (Regex.IsMatch(alternative, @"\b(?:stock|stopock|sto(?:po?)?mp|stopped|stuck|stopwatch|step|star)\b"))
                    return false;
                if (verify == null && Regex.IsMatch(alternative, @"\b(?:stalk|stops)\b")) return false;
            }
            return true;
        }

        // A very short, clipped /st/ can be decoded as "so" by both engines.
        // Require sustained initial frication, a short vowel and an abrupt end.
        // A drawn-out or falling vowel ("so", "sow") is not an interruption.
        private static bool ShortRelease(float[] samples)
        {
            const int size=160;
            double peak=0;
            for(int i=0; i+size<=samples.Length; i+=size)
            {
                double energy=0;
                for(int j=i;j<i+size;j++) energy+=samples[j]*samples[j];
                peak=Math.Max(peak,energy);
            }
            if (peak < size*.00005) return false;
            int hiss=0, voice=0;
            double voiced=0, slope=0;
            for(int i=0;i+size<=samples.Length;i+=size)
            {
                double energy=0, high=0;
                for(int j=i;j<i+size;j++)
                {
                    double s=samples[j], d=j==0 ? 0 : s-samples[j-1];
                    energy+=s*s;
                    high+=d*d;
                }
                if (energy > peak*.001 && high > energy*.8 && voice==0) { hiss++; continue; }
                if (energy < peak*.01) continue;
                if (high > energy*.4 || hiss<3) return false;
                voice++;
                if (voice>16) return false;
                voiced+=energy;
                slope+=high;
            }
            return voice>=8 && slope>.04*voiced && slope<.14*voiced;
        }

        // Remove steady bias, then soften the attack of "Hang" or bring out
        // weak consonants in Stop. Both variants preserve the whole phrase.
        private static float[] Clarify(float[] input, bool soften, bool lowCutOnly = false)
        {
            int pad = soften || lowCutOnly ? 800 : 960;
            double centre = 0, previous = 0, power = 0, peak = 0;
            var result = new float[input.Length + 2*pad];
            for (int i=0; i<input.Length; i++)
            {
                centre += (lowCutOnly ? .045 : soften ? .012 : .015)*(input[i]-centre);
                double x = input[i] - centre;
                double y = lowCutOnly ? x : soften ? previous + .1*(x-previous) : x - .88*previous;
                previous = soften ? y : x;
                result[i+pad] = (float)y;
                power += y*y;
                peak = Math.Max(peak,Math.Abs(y));
            }
            double level = Math.Sqrt(power/input.Length);
            if (level > 0)
                for (int i=pad; i<input.Length+pad; i++)
                    result[i] = lowCutOnly ? (float)(.8*result[i]/peak) : (float)Math.Tanh(result[i]*(soften ? .14 : .13)/level);
            return result;
        }

        // A damaged onset or release needs corroboration. Neither model is
        // given a list of expected words, and both see the complete utterance.
        private static bool RecheckStop(string heard, float[] mono, WordReader decode,
            WordReader verify, CancellationToken token)
        {
            if (verify == null || !Regex.IsMatch(heard, @"^(?:st[a-z]{0,6}|s[aeou]p|z|so|the|da|to)?$")) return false;
            string check = verify.Original;
            token.ThrowIfCancellationRequested();
            bool clipped = Regex.IsMatch(heard, @"^(?:st|ste|sto|stck|stor|stp|stopp|stop[abop]p?|z|so)$");
            if (clipped && check == "stop")
            {
                // A duplicated release can hide a missing /t/. Confirm it
                // without changing the speed of the recorded consonants.
                if (heard.StartsWith("stop",StringComparison.Ordinal) &&
                    Regex.IsMatch(verify.Padded(960), @"^soa?p$")) return false;
                return true;
            }
            // The final /p/ in "sop" or "soap" can sound similar. A
            // different alignment exposes the missing /t/ in those words.
            if (check == "so" && heard == "so" && ShortRelease(mono))
            {
                if (Regex.IsMatch(decode.Padded(1920), @"^soa?p$")) return false;
                return !Regex.IsMatch(verify.Twice, @"\bsoa?p\b");
            }
            if (check.IndexOf(' ') >= 0 || check == "stout" || check == "sop" || check == "soap") return false;
            if (clipped)
            {
                if (verify.Padded(1920) == "stop" && !Regex.IsMatch(check, @"^(?:stock|stomp|start)$")) return true;
                token.ThrowIfCancellationRequested();
                if (decode.Padded(1920) == "stop" && decode.Padded(960) == "stop") return true;
            }
            if (check == "stop")
            {
                if (heard.EndsWith("ck", StringComparison.Ordinal) && verify.Padded(960) != "stop")
                    return Slower(mono,decode) == "stop" && verify.Padded(1920) == "stop";
                foreach (int pad in new[] {1920,960})
                {
                    token.ThrowIfCancellationRequested();
                    string second = decode.Padded(pad);
                    if (second == "stop" || second == "stopp") return true;
                    if (second == "st" && heard.StartsWith("st",StringComparison.Ordinal) &&
                        !Regex.IsMatch(heard, @"^(?:stock|stomp|star|start|store|step|stuck)$") &&
                        verify.Padded(pad) == "stop") return true;
                }
                token.ThrowIfCancellationRequested();
                if (Slower(mono,decode) == "stop" || decode.Twice == "stop stop") return true;
            }
            // A weak attack may give both models a similar-sounding
            // syllable. Require a second alignment on which both actually
            // hear Stop. Never accept a neighbour by name or by itself.
            if (check != "stop" && !Regex.IsMatch(check, @"^(?:stock|stomp|start|stuck|star|step|stopped)$") &&
                Regex.IsMatch(heard, @"^(?:st[a-z]{1,5}|da|so)$") && (heard!=check || heard=="da" || heard=="so"))
            {
                token.ThrowIfCancellationRequested();
                if (decode.Padded(960) == "stop" && verify.Padded(960) == "stop" &&
                    (decode.Padded(1920) == "stop" || Slower(mono,decode) == "stop" ||
                        decode.Read(Align(mono,800,110)) == "stop")) return true;
            }
            // Only resolve residual uncertainty when both decoders can
            // independently hear a complete Stop after noise reduction.
            if (heard.Length == 0 || (heard == check && !clipped)) return false;
            token.ThrowIfCancellationRequested();
            float[] clear = Clarify(mono,false);
            if (decode.Read(clear) != "stop") return false;
            token.ThrowIfCancellationRequested();
            return verify.Read(clear) == "stop";
        }

        private static bool UncertainStop(string heard, float[] mono, WordReader decode,
            WordReader verify, CancellationToken token)
        {
            if (verify == null || !Regex.IsMatch(heard, @"^(?:[sf][a-z]{0,5}|[dtyw][a-z]{0,3}|(?:st|sh)[a-z]{0,3} [a-z]{1,4}|s stop)$") ||
                Regex.IsMatch(heard,@"^(?:stop|stops|stomp|stuck|sop|soap|so|step|stout|wait)$")) return false;
            bool voicedStart = !heard.StartsWith("s",StringComparison.Ordinal);
            bool hiss = FricativeOnset(mono);
            if (!hiss && !voicedStart) return false;
            string other = verify.Original;
            // A /k/ closure can turn into /p/ if played faster. Do not
            // recover a cue by changing its speed when the original-speed
            // verifier still hears the other consonant after alignment.
            if (heard.EndsWith("ck",StringComparison.Ordinal) &&
                (other != "stop" || verify.Padded(960) != "stop")) return false;
            // Some microphones suppress the initial hiss. A vowel alone
            // is never enough. Both recognisers must recover the complete
            // word, with the verifier agreeing before and after padding.
            if (voicedStart && other=="stop" && BothHear("stop", Align(mono,1600),decode,verify,token))
                return true;
            if (!hiss) return false;
            // An elongated initial consonant can be split off as a word.
            // Recombine only one acoustic syllable, never two commands.
            if (heard.Contains(" "))
            {
                return other == "stop" && FricativeOnset(mono,true) &&
                    (heard == "s stop" || decode.Padded(960) == "stop" && verify.Padded(960) == "stop" ||
                     BothHear("stop", Clarify(mono,false),decode,verify,token));
            }
            if (other == "stop")
            {
                if (heard.StartsWith("s",StringComparison.Ordinal))
                {
                    foreach (int rate in new[]{110,106,120})
                        if (BothHear("stop", Align(mono,800,rate),decode,verify,token)) return true;
                }
                else if (BothHear("stop", Clarify(mono,true),decode,verify,token)) return true;
            }
            if (!Regex.IsMatch(other,@"^(?:s[a-z]{0,5}|d[a-z]{0,3}|the)$") ||
                Regex.IsMatch(other,@"^(?:stock|stomp|stuck|sop|soap|step|stout)$")) return false;
            if (BothHear("stop", Clarify(mono,false),decode,verify,token) ||
                BothHear("stop", Align(mono,800,106),decode,verify,token)) return true;
            if (other=="so" && voicedStart && BothHear("stop", Align(mono,1600,120),decode,verify,token))
                return true;
            if (!FricativeOnset(mono,true)) return false;
            return BothHear("stop", Clarify(mono,false,true),decode,verify,token) ||
                BothHear("stop", Align(mono,1600,120),decode,verify,token);
        }

        // Keep only this decision during a pause, never a transcript. It
        // prevents a second onset peeling Stop off "don't ... stop" or
        // "next bus ... stop" when one word has a quiet final consonant.
        internal static bool RequiresContext(string heard)
        {
            return Regex.IsMatch(heard, @"\b(?:don't|dont|never|not|cannot|can't|next(?: [a-z]+)?|bus|train|last|first|non|wait)$");
        }

        private static float[] LevelSyllable(float[] audio, int speed)
        {
            // Retain every sample, including any negative prefix. Gentle
            // compression lifts weak consonants without excising quiet words.
            const int radius = 240;
            if (audio.Length < radius) return audio;
            var shaped = new float[audio.Length];
            double power = 0, roll = 0, previous = 0;
            for (int i=0; i<audio.Length; i++)
            {
                roll += .035*(audio[i]-roll);
                double x = audio[i]-roll;
                double y = x-.62*previous;
                previous=x;
                shaped[i]=(float)y;
                power+=y*y;
            }
            // Level over a short symmetric window. Limit boost on the tail.
            double floor = Math.Max(1e-10,power/audio.Length*.083), moving=0;
            for(int i=0; i<radius; i++) moving += shaped[i]*shaped[i];
            int n=audio.Length*100/speed;
            const int pad=1040;
            var result=new float[n+2*pad];
            for (int i=0, pos=0; i<audio.Length; i++)
            {
                if(i+radius<shaped.Length) moving += shaped[i+radius]*shaped[i+radius];
                if(i>=radius) moving -= shaped[i-radius]*shaped[i-radius];
                double gain=.1/Math.Sqrt(floor+Math.Max(0,moving)/(2*radius));
                while(pos<n && pos*speed/100==i)
                {
                    double w=(pos*speed%100)*.01;
                    double value=(1-w)*shaped[i]+w*shaped[Math.Min(i+1,shaped.Length-1)];
                    result[pad + pos++] = (float)Math.Tanh(value*gain);
                }
            }
            return result;
        }

        // A fan can mask the release of an otherwise clear primary Stop.
        // Reduce steady noise in one extra view only. Use the lower fifth
        // of 10 ms energies to avoid assuming a silent prefix. The 30 ms
        // sliding gain preserves timing and a little of even the quietest
        // samples. Never feed the result to the main dictation path.
        private static float[] ReduceFloor(float[] samples)
        {
            const int radius = 240;
            if (samples.Length < 3200) return null;
            int n=samples.Length;
            double[] energies=new double[n/160];
            for(int i=0;i<energies.Length*160;i++) energies[i/160]+=samples[i]*samples[i];
            Array.Sort(energies);
            double floor=energies[energies.Length/5]/160;
            if(floor<.00000035) return null;
            double threshold=floor*2*radius*2;
            var result=new float[n];
            double sum=0;
            for(int i=0;i<radius;i++) sum+=samples[i]*samples[i];
            for(int i=0;i<n;i++)
            {
                if(i+radius<n) sum+=samples[i+radius]*samples[i+radius];
                if(i>=radius) sum-=samples[i-radius]*samples[i-radius];
                double gain=Math.Max(.02,1-threshold/Math.Max(1e-10,sum));
                result[i]=(float)(gain*samples[i]);
            }
            return result;
        }

        // A disputed consonant needs both complete readings. They have
        // independent engines and per-utterance caches. Never run two reads
        // on the same engine, or release the recognizer lock with work pending.
        private static void ReadPair(WordReader decode, WordReader verify, bool repeat,
            CancellationToken token, out string primary, out string secondary)
        {
            token.ThrowIfCancellationRequested();
            if (Environment.ProcessorCount < 4)
            {
                secondary = repeat ? verify.Twice : verify.Padded(1920);
                primary = repeat ? decode.Twice : decode.Padded(1920);
            }
            else
            {
                var other = Task.Run(() => repeat ? verify.Twice : verify.Padded(1920), token);
                try { primary = repeat ? decode.Twice : decode.Padded(1920); }
                finally { secondary = other.GetAwaiter().GetResult(); }
            }
            token.ThrowIfCancellationRequested();
        }

        // Stop must be a complete control. The word check only considers
        // already isolated speech and can never cancel work or approve it.
        private static bool AcousticStop(string heard, float[] mono, WordReader decode,
            WordReader verify, CancellationToken token)
        {
            if (verify == null || !OneControl(heard)) return false;
            double margin = StopAcoustics.Score(mono, token);
            if (!(margin >= 0)) return false;
            string check = verify.Original;
            token.ThrowIfCancellationRequested();
            if (!OneControl(check)) return false;
            bool direct = check == "stop", explicitStop = heard == "stop";
            bool neighbour = StrongNeighbour(heard) || StrongNeighbour(check);
            bool split = heard.Contains(" ") || check.Contains(" ");
            if (!split && direct && !neighbour && margin >= 2) return true;
            if (heard == check && heard.Length > 2 && margin < 3) return false;
            bool hiss = FricativeOnset(mono);
            bool single = hiss && FricativeOnset(mono,true);

            // Compare the whole syllable on another frame boundary. Agreement
            // on an alternative ending is meaningful even at a high margin.
            string a, b;
            ReadPair(decode, verify, false, token, out a, out b);
            if (Negated(a) || Negated(b)) return false;
            if (!split && a == "stop" && b == "stop" && margin >= 1) return true;
            if (neighbour && heard == check && a == heard && b == heard) return false;
            if (!split && explicitStop && hiss && margin >= 3)
            {
                // A contrary reading alone is never a command. Require the
                // unmodified primary and both full words after noise reduction.
                var clean = ReduceFloor(mono);
                if (clean != null && BothHear("stop",clean,decode,verify,token)) return true;
            }
            if (!neighbour && !split && direct && b == "stop" && margin >= 1) return true;

            // Allow repetition to clarify the consonants, but never strip a
            // prefix, count a partial word or force either decoder's vocabulary.
            string x, y;
            ReadPair(decode, verify, true, token, out x, out y);
            bool first = x == "stop stop", second = y == "stop stop";
            if (first && second && (!split || (direct && margin >= 4))) return true;
            if (split || Negated(x) || Negated(y) || Opposes(x,y)) return false;

            // With a strong acoustic match, check an uncertain ending at the
            // original speed before rejecting it. The complete word must
            // survive the disagreement, never a substring of a sentence.
            if (margin >= 2 && (first || second) && heard != check &&
                (heard.StartsWith("st",StringComparison.Ordinal) || direct))
            {
                if (direct && b=="stop" && second && hiss && margin >= 3 &&
                    verify.Read(Align(mono,4800)) == "stop" &&
                    verify.Read(Clarify(mono,true)) == "stop") return true;
                if (BothHear("stop",Clarify(mono,false,true),decode,verify,token) ||
                    BothHear("stop",Clarify(mono,true),decode,verify,token)) return true;
            }
            bool competing = Doubled(x,heard) || Doubled(x,a) || Doubled(y,check) || Doubled(y,b);
            if (!neighbour && !competing)
            {
                if (second && (direct || b == "stop") && margin >= 1) return true;
                if (second && margin >= 3 && single) return true;
                if (margin >= 4 && single && !StrongNeighbour(a) && !StrongNeighbour(b)
                    && (first || a == "stop" || b == "stop")) return true;
            }

            // Outside the strong, original-rate agreement above, changing
            // speed alone must never defeat a competing final consonant.
            // Require a full Stop from each decoder.
            if (margin < 1 || (!hiss && !first && !second && !direct)) return false;
            bool p = explicitStop || a == "stop" || first;
            bool q = direct || b == "stop" || second;
            if (p && q && !competing && margin >= 3) return true;
            if (competing && !single && !explicitStop && !first && !second) return false;
            if (competing && (StrongNeighbour(heard) && Doubled(x,heard) ||
                              StrongNeighbour(check) && Doubled(y,check))) return false;
            foreach (int rate in new[] {100,112,87})
            {
                token.ThrowIfCancellationRequested();
                float[] sample = LevelSyllable(mono,rate);
                if (!p) p = decode.Read(sample) == "stop";
                token.ThrowIfCancellationRequested();
                if (!q) q = verify.Read(sample) == "stop";
                if (p && q) return true;
                if (margin < 2 && !single) break;
            }
            return false;
        }

        private static bool Negated(string phrase)
        {
            return Regex.IsMatch(phrase, @"\b(?:don'?t|never|not|cannot|can't|bus|train|last|next|non|without)\b");
        }

        private static bool OneControl(string phrase)
        {
            if (phrase.Length > 14 || RequiresContext(phrase) || Negated(phrase)) return false;
            if (phrase.IndexOf(' ') < 0) return true;
            return Regex.IsMatch(phrase, @"^(?:s+[a-z]* up|s+t* stop|just stop|stop stop(?: stop)?)$");
        }

        private static bool Doubled(string phrase, string word)
        {
            return word.Length != 0 && word != "stop" && phrase == word + " " + word;
        }

        private static bool Opposes(string x, string y)
        {
            return Regex.IsMatch(x, @"\b(?:[a-z]+(?:ck|mp|rk)|stopp?ed|stops)\b") &&
                Regex.IsMatch(y, @"\b(?:[a-z]+(?:ck|mp|rk)|stopp?ed|stops)\b");
        }

        private static bool StrongNeighbour(string word)
        {
            return Regex.IsMatch(word, @"^(?:st[a-z]{0,4}(?:k|mp)|start|star|stopp?ed|stops|sta[ir]+|stopwatch|stopper|top|shop|s[oau]a?p|step|stout|stoke|store|stuff|stiff|stir|stalk|stork|stay|stamp|stone|stool|stall|stew)$");
        }

        internal static string Resolve(string heard, byte[] pcm, float[] mono, Func<float[],string> primary, CancellationToken token,
            Func<float[],string> secondary = null)
        {
            token.ThrowIfCancellationRequested();
            string command = Command(heard);
            if (command != "" && heard != "stop" && heard != "wait") return command;
            if (mono.Length > 24000) return command;
            if (heard == "z" && !FricativeOnset(mono)) return "";

            var decode = new WordReader(mono,primary,token,heard);
            var verify = secondary == null ? null : new WordReader(mono,secondary,token);
            if (heard == "stop") return ClearStop(mono,decode,verify,token) ||
                AcousticStop(heard,mono,decode,verify,token) ? "stop" : "";
            if (AcousticStop(heard,mono,decode,verify,token)) return "stop";
            if (verify != null && StrongNeighbour(heard)) return "";
            if (RecheckStop(heard,mono,decode,verify,token) ||
                UncertainStop(heard,mono,decode,verify,token)) return "stop";
            if (verify != null && Regex.IsMatch(heard, @"^[bcdfgjklmnprtvwxz]{2}$"))
            {
                if (decode.Twice == "stop stop" && verify.Twice == "stop stop") return "stop";
            }
            if (verify != null && Regex.IsMatch(heard, @"^[a-z]{1,4} on$"))
            {
                if (verify.Original == "hang on" && (decode.Padded(1920) == "hang on" ||
                    BothHear("hang on", Align(mono,800,95),decode,verify,token) ||
                    BothHear("hang on", Align(mono,800,110),decode,verify,token))) return "hang on";
                if (Regex.IsMatch(heard, @"^(?:p|h)an on$") &&
                    Regex.IsMatch(decode.Read(Align(mono,800,120)), @"^hang? on$") &&
                    verify.Read(Clarify(mono,true)) == "hang on") return "hang on";
            }
            // A single rounded vowel can appear as two very short words.
            // Only an uninterrupted rising glide AND a second, open-vocabulary
            // reading of both copies as /ɔɪ/ can rescue it. No text alias.
            if (verify != null && Regex.IsMatch(heard, @"^(?:oh(?: i| in)?|boyy?)$"))
            {
                var vowel = InterruptionVowel.CleanGlide(mono);
                if (vowel != null)
                {
                    token.ThrowIfCancellationRequested();
                    if (Regex.IsMatch(verify.Read(Align(vowel,640,95,2)), @"^o[iy] o[iy]$")) return "oi";
                }
            }
            // An open diphthong may decode as "boy" or "oh". Never alias
            // either in text. Check the acoustic onset and the vowel movement.
            bool bright = heard == "i" || heard == "a";
            if (bright && verify != null && InterruptionVowel.BrightOi(pcm) && verify.Original == "i") return "oi";
            if (verify != null && Regex.IsMatch(heard, @"^(?:hi|oh|boy|but|okay|right)$") &&
                OpenGlide(pcm,mono,decode,verify)) return "oi";
            bool glide = heard.Length < 10 && heard.IndexOf(' ') < 0 && InterruptionVowel.IsolatedOi(pcm, heard == "boy" || heard == "boyy");
            bool retry = Regex.IsMatch(heard, @"^(?:st|ste|z|stuff|to stop|stop[bp]|se\w{1,5})?$");
            if (!retry && !glide && heard != "wait") return "";
            string second = decode.Twice;
            token.ThrowIfCancellationRequested();
            if (heard == "wait") return second == "wait wait" ? command : "";
            if (glide)
            {
                if (Regex.IsMatch(second, @"^(?:boyy?|oy|oi|oh) (?:boyy?|oy|oi)$") &&
                    Regex.IsMatch(heard, @"^(?:boyy?|oh|good)?$")) return "oi";
                if (heard == "oh" && Regex.IsMatch(second,@"^(?:hi|by) by$")) return "oi";
                if ((heard == "why" || heard == "boy") && Regex.IsMatch(second, @"^(?:by|hi) (?:by|why|hi)$") &&
                    verify != null && Regex.IsMatch(verify.Original, @"^(?:boy|why|by)$")) return "oi";
                if (verify != null && heard == "boy" && second == "by by" && verify.Original == "bye" &&
                    InterruptionVowel.CleanGlide(mono) != null && verify.Twice == "bye bye") return "oi";
                if (heard == "oh" && second == "oh oh" && verify != null &&
                    Regex.IsMatch(verify.Original, @"^(?:i|but)$")) return "oi";
                if (Regex.IsMatch(second, @"\b[a-z]*[iy]\b") && Slower(mono, decode) == "oh" &&
                    heard != "no" && heard != "all" && heard != "one") return "oi";
            }
            if (second == "stop stop") return "stop";
            if (!retry) return "";
            // Reduce low-frequency rumble and very quiet leading/trailing
            // noise for one last check. A partial syllable alone never fires.
            double peak = 0;
            for (int block = 0; block < mono.Length; block += 480)
            {
                double sum = 0;
                for (int i = block; i < block+480 && i < mono.Length; i++) sum += mono[i]*mono[i];
                peak = Math.Max(peak, Math.Sqrt(sum/480));
            }
            var filtered = new float[mono.Length+1600];
            double envelope = 0, high = 0;
            for (int i = 1; i < mono.Length; i++)
            {
                high = .966 * (high + mono[i] - mono[i-1]);
                envelope += .025 * (high*high - envelope);
                filtered[800+i] = (float)(high * Math.Min(1, Math.Sqrt(envelope) / (peak*.14 + 5.0/32768)));
            }
            return decode.Read(filtered) == "stop" ? "stop" : "";
        }
    }

    // The pre-roll is owned by the existing interruption reader. No new device
    // or continuous audio history. A phrase longer than the ring is never sliced.
    internal sealed class CutInWindow
    {
        private readonly MicrophoneTuning tuning=MicrophoneTuning.Current;
        private int active, span;
        private double ambient = 45, peak;
        internal int Quiet { get; private set; }
        internal bool RetainPrefix { get; set; }
        internal bool Collecting { get { return active >= 2 && span <= 40 && Quiet < Tail; } }
        private int Tail { get { return ambient > 115 ? 7 : 5; } }

        // A steady fan or room noise can sit above the initial threshold for
        // the whole reply. Bootstrap from a flat, low-energy quarter second.
        // Never let a peak or a loud changing vowel train the noise estimate.
        private readonly double[] recent = new double[8];
        private int index;

        private void ObserveFloor(double rms)
        {
            recent[index] = rms;
            index = (index+1) % recent.Length;
            if (rms < 60 || rms > 840) return;
            double min = rms, max = rms, sum = 0;
            foreach (var level in recent)
            {
                min = Math.Min(min,level);
                max = Math.Max(max,level);
                sum += level;
            }
            if (min < 60 || max > 840 || max > 1.54 * min) return;
            // A long, softly spoken vowel can fill all eight frames. Once
            // a quiet floor is established, only discard an in-progress
            // onset if its level is especially flat, as with steady noise.
            if (active > 0 && ambient < 30 && max > min*1.20) return;
            ambient = sum / recent.Length;
            if (active > 0 && span < recent.Length && peak <= max)
            {
                span = active = 0;
                peak = 0;
            }
        }

        internal byte[] Push(double rms, byte[] ring, int offset, int saved)
        {
            const int size = 960;
            // A large DC bias can make a very quiet room look louder than
            // the word. Use only its varying part to gate the microphone.
            // Keep the original PCM and its leading consonant for recognition.
            if (rms >= 60)
            {
                int start = offset == 0 ? ring.Length-size : offset-size;
                double sum = 0;
                for (int i=start; i<start+size; i+=2) sum += (short)(ring[i] | ring[i+1]<<8);
                double bias = sum / (size/2);
                if (Math.Abs(bias) > rms*.65)
                {
                    // Some input channels drift after speech. Subtracting the
                    // mean alone can leave several hundred ms of rumble. Only
                    // suppress it if almost all the energy is below speech.
                    double dc = (short)(ring[start] | ring[start+1]<<8), low = 0, power = 0;
                    for (int i=start; i<start+size; i+=2)
                    {
                        int sample = (short)(ring[i] | ring[i+1]<<8);
                        dc += .07*(sample-dc);
                        low += .07*(sample-dc-low);
                        double high = sample-dc-low;
                        power += high*high;
                    }
                    double filtered = power/(size/2);
                    rms = Math.Sqrt(filtered < rms*rms*.04
                        ? filtered : Math.Max(0,rms*rms-bias*bias));
                }
            }
            ObserveFloor(rms);
            // Once there is a clear onset, allow the quieter part of a
            // weak syllable to contribute towards the minimum duration.
            double factor = active > 0 && active < 3 && ambient > 115 ? 1.45 : 2.25;
            // Preserve the onset level in a normal room. On a very quiet
            // channel, a weak syllable after a distinct onset may still be
            // well clear of the noise. It must pass the same word checks.
            int floor = ambient < 15 && active > 0 && active < 3 ? 32 : 90;
            double threshold = tuning.Trigger(Math.Max(floor, Math.Min(1560, ambient * factor)));
            // The next syllable can start softly after a loud plosive.
            // If the last frame rises clearly out of the floor, keep that
            // onset with its prefix instead of acting on a fragment.
            bool rising = Quiet == Tail-1 && rms > threshold && rms > peak*.015 &&
                rms > 1.5*recent[(index+recent.Length-2)%recent.Length];
            if (rising || rms > Math.Max(threshold, peak*.03))
            {
                active++;
                span++;
                peak = Math.Max(peak, rms);
                Quiet = 0;
                return null;
            }
            if (active == 0) ambient += .07 * (rms - ambient);
            else span++;
            // A long unrelated utterance can exceed the ring. A new
            // command after a clear pause must still have a fresh window.
            int reset = RetainPrefix ? 17 : span > 68 ? 8 : 12;
            if (++Quiet >= reset)
            {
                RetainPrefix = false;
                active = span = 0;
                peak = 0;
            }
            // In a noisy room the last unvoiced consonant can sit just
            // below the speech threshold. Allow it to clear before decoding.
            if (Quiet != Tail || active < 3 || span > 68) return null;
            int lead = ambient > 115 && peak < ambient*8 && active < 6 ? 14 : 8;
            int length = Math.Min(saved, (span + lead) * size);
            if (length < span*size) return null;
            int first = (offset + ring.Length - length) % ring.Length;
            int count = Math.Min(length, ring.Length - first);
            byte[] candidate = new byte[length];
            Buffer.BlockCopy(ring, first, candidate, 0, count);
            Buffer.BlockCopy(ring, 0, candidate, count, length - count);
            return candidate;
        }
    }
}
