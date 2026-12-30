using System;

namespace Hermes.Platform
{
    // A vowel contour can select a transcription hint, never stop playback by itself.
    // "Oi" moves from a rounded vowel to a much brighter one. A hint on *all*
    // utterances makes short unrelated words and even noise look like commands.
    internal static class InterruptionVowel
    {
        private const int Step = 160, Window = 3 * Step;
        private static readonly double[] Hann = new double[Window], Coefficient = new double[75];

        static InterruptionVowel()
        {
            for (int i = 0; i < Window; i++) Hann[i] = .5 - .5 * Math.Cos(2 * Math.PI * i / (Window - 1));
            for (int k = 3; k < Coefficient.Length; k++) Coefficient[k] = 2 * Math.Cos(2 * Math.PI * k / Window);
        }

        // A darker delivery can lose the high-frequency glide. Keep this
        // contour separate: it only permits a slower Windows confirmation.
        internal static bool RoundedGlide(byte[] pcm)
        {
            return Analyse(pcm, true);
        }

        // Only complete Silero-positive candidates. 16 kHz mono, signed little-endian.
        internal static bool RisingVowel(byte[] pcm)
        {
            return Analyse(pcm, false);
        }

        // Offer the vowel-specific grammar only for an isolated, fast vowel
        // onset. A voiced closure before the glide favours words such as "boy".
        internal static bool OpenOnset(byte[] pcm)
        {
            return Analyse(pcm, false, true) || Analyse(pcm, true, true);
        }

        // An actual vowel glide plus a matching transcript is needed. Inspect
        // the quiet lead-in at 5 ms resolution before the vowel attack. In
        // particular "boy" often has a voiced closure that starts much earlier.
        internal static bool IsolatedOi(byte[] pcm, bool checkClosure = true)
        {
            int count = pcm.Length / 160;
            var energy = new double[count];
            double peak = 0;
            for (int i = 0; i < count*80; i++)
            {
                double x = (short)(pcm[2*i] | pcm[2*i+1] << 8);
                peak = Math.Max(peak, energy[i/80] += x*x);
            }
            int start = 0;
            while (start < count && energy[start] < .01*peak) start++;
            if (start < 12 || start >= count || peak <= 0) return false;
            double before = 0, floor = double.MaxValue;
            for (int i = start-12; i < start-5; i++) before += energy[i];
            // Measure the room before the closure. Averaging the entire
            // lead-in would count an initial /b/ as ordinary background.
            for (int i = 0; i <= start-18; i+=3)
            {
                double window = 0;
                for (int j = 0; j < 6; j++) window += energy[i+j];
                floor = Math.Min(floor, window/6);
            }
            if (floor == double.MaxValue) floor = 0;
            // A steady room can cross a fixed -20 dB edge before the word,
            // stretching the glide to include the fan. Require a 9 dB margin
            // above the measured lead-in while still keeping quiet end vowels.
            double edge = Math.Max(.01, Math.Min(.05, 8*floor/peak));
            bool vowel = Analyse(pcm, false, false, edge) || Analyse(pcm, true, false, edge);
            int end = count;
            while (end > start && energy[end-1] < peak*.01) end--;
            if (end - start < 20 || end - start > 90) return false;
            if (!vowel) return false;
            // A strong plosive after a completely silent lead-in favours /b/.
            if (checkClosure && energy[start-1] < peak*.0003 && energy[start] > peak*.03 &&
                TransitionPower(pcm,start*80+(end-start)*30) < .2*TransitionPower(pcm,start*80+(end-start)*44))
                return false;
            if ((checkClosure || energy[start-2] > Math.Max(peak*.0006, floor*4)) && floor > peak*.000003)
            {
                double early = TransitionPower(pcm, start*80 + (end-start)*30);
                double late = TransitionPower(pcm, start*80 + (end-start)*44);
                if (early < late*.75) return false;
            }
            // A single 5 ms bin can include a piece of the attack depending
            // on capture alignment. Measure sustained voicing over 20 ms.
            double closure = 0;
            for (int i = start-5; i < start-1; i++) closure += energy[i];
            if (closure/4 >= Math.Max(peak*.0006, floor*4)) return false;
            if (before/7 < Math.Max(peak*.00001, floor*3.5)) return true;
            // Some microphones gate to digital silence until the user starts,
            // so a soft onset can be measurably louder than that zero floor.
            if (floor > peak*.000003 || before/7 > peak*.0004) return false;
            double onset = TransitionPower(pcm, start*80 + (end-start)*30);
            return onset > 1 && onset >= TransitionPower(pcm,start*80+(end-start)*44);
        }

        // A rounded /ɔɪ/ can sound like "oh" to the first decoder. Measure the
        // change in the vowel after filtering low microphone rumble. The entire
        // syllable and its shoulders go to the second decoder for confirmation.
        internal static float[] CleanGlide(float[] input)
        {
            const int unit = Step / 2;
            var energy = new double[input.Length / unit];
            var clean = new float[input.Length];
            double centre = 0, peak = 0;
            for (int i = 0; i < energy.Length * unit; i++)
            {
                centre += .07 * (input[i] - centre);
                clean[i] = (float)(input[i] - centre);
                peak = Math.Max(peak, energy[i / unit] += clean[i] * clean[i]);
            }
            if (peak < unit * .000012) return null;
            int start = 0, end = energy.Length;
            // A DC step can give a single 5 ms bin an artificial peak.
            while (start + 1 < end && (energy[start] < peak * .01 || energy[start + 1] < peak * .01)) start++;
            while (end > start && energy[end - 1] < peak * .01) end--;
            if (start < 12 || end - start < 24 || end - start > 96) return null;
            // Reject a gap between vowels ("oh, I") and a sustained lead-in
            // such as the closure before "boy" or the breath before "hoy".
            for (int i = start; i < end; i++)
                if (energy[i] < peak * .002) return null;
            for (int i = start - 12; i < start - 2; i++)
                if (energy[i] > peak * .001 && energy[i + 1] > peak * .001) return null;

            int third = (end - start) / 3;
            var frame = new double[Window];
            double early = VowelCentre(clean, frame, start + 2, start + third);
            double late = VowelCentre(clean, frame, end - third, end - 2);
            if (early <= 0 || early > 1220 || late < 1450 || late - early < 460) return null;
            int first = (start - 10) * unit;
            int length = Math.Min(clean.Length - first, (end - start + 20) * unit);
            var vowel = new float[length + 2560];
            Array.Copy(clean, first, vowel, 1280, length);
            return vowel;
        }

        private static double VowelCentre(float[] samples, double[] frame, int from, int to)
        {
            double sum = 0;
            int frames = 0;
            for (int i = from; i < to; i += 2)
            {
                int offset = i * (Step / 2) - Window / 2;
                for (int j = 0; j < Window; j++) frame[j] = Hann[j] * samples[offset + j];
                double weight = 0, total = 0;
                for (int k = 23; k < Coefficient.Length; k++)
                {
                    double power = BinPower(frame, k);
                    total += power;
                    weight += k * power;
                }
                if (total <= 0) return 0;
                sum += weight / total;
                frames++;
            }
            return frames == 0 ? 0 : sum * (16000.0 / Window / frames);
        }

        private static double BinPower(double[] frame, int k)
        {
            double a = 0, b = 0, c = Coefficient[k];
            for (int j = 0; j < Window; j++)
            {
                double y = frame[j] + c * a - b;
                b = a;
                a = y;
            }
            return a*a + b*b - c*a*b;
        }

        // For a higher voice, the bright end of /ɔɪ/ can be above the
        // usual range. Require a strong rounded onset and a marked drop
        // through the middle bands, never just the transcript "I".
        internal static bool BrightOi(byte[] pcm)
        {
            const int unit = Step / 2;
            var energy = new double[pcm.Length/(2*unit)];
            double peak = 0;
            for(int i=0;i<energy.Length*unit;i++)
            {
                double sample=(short)(pcm[2*i] | pcm[2*i+1] << 8);
                peak=Math.Max(peak,energy[i/unit]+=sample*sample);
            }
            if (peak < 115*115*unit) return false;
            int start=0, end=energy.Length;
            while(energy[start]<peak*.01)start++;
            while(energy[end-1]<peak*.01)end--;
            if(start<12 || end-start<26 || end-start>90)return false;
            for(int i=start-12;i<start-2;i++)
                if(energy[i]>peak*.001)return false;
            for(int i=start;i<end;i++)
                if(energy[i]<peak*.002)return false;
            double low=TransitionPower(pcm,(start+(end-start)/4)*unit,14,26);
            double early=TransitionPower(pcm,start*unit+(end-start)*30);
            double late=TransitionPower(pcm,start*unit+(end-start)*44);
            return low > Window*.2 && early > 2*late && early>1 && late>.08;
        }

        // The /b/ in "boy" can be buried in steady room noise. When the
        // transcription is ambiguous, check that the rounded vowel has
        // already started to brighten before its midpoint. Use relative time
        // and band energy so pitch, gain and speaking rate can differ.
        private static double TransitionPower(byte[] pcm, int centre, int first = 34, int last = 60)
        {
            int offset = centre - Window / 2;
            if (offset < 0 || offset + Window > pcm.Length / 2) return 0;
            double total = 1, band = 0;
            var frame = new double[Window];
            for (int j = 0; j < Window; j++)
            {
                int p = 2 * (offset + j);
                frame[j] = Hann[j] * (short)(pcm[p] | pcm[p+1] << 8);
                total += frame[j] * frame[j];
            }
            for (int k = first; k <= last; k++)
            {
                band += BinPower(frame, k);
            }
            return band / total;
        }

        private static bool Analyse(byte[] pcm, bool rounded, bool isolated = false, double edge = .01)
        {
            int count = pcm.Length / (2 * Step);
            if (count < 15 || count > 126) return false;
            var energy = new double[count];
            double peak = 0;
            for (int i = 0; i < count * Step; i++)
            {
                double value = (short)(pcm[2*i] | pcm[2*i+1] << 8);
                energy[i/Step] += value * value;
                peak = Math.Max(peak, energy[i/Step]);
            }
            if (peak < 115 * 115 * Step) return false;
            int start = 0, end = count;
            while (energy[start] < peak * edge) start++;
            while (energy[end-1] < peak * edge) end--;
            int length = end - start;
            if (length < 13 || length > 46 || start < 1 || end >= count) return false;
            if (isolated)
            {
                // Inspect 40 ms of pre-roll, omitting the 10 ms attack. Use a
                // relative energy floor (-37 dB), independent of microphone gain.
                if (start < 5) return false;
                for (int i = start - 5; i < start - 1; i++)
                    if (energy[i] > peak * .0002) return false;
            }
            for (int i = start; i < end; i++)
                if (energy[i] < peak * .0025) return false;

            // Compare the first and last thirds, ignoring the transition.
            var frame = new double[Window];
            double lowDrop = 0, initial = 0, final = 0, earlyTreble = 0, strongest = 0;
            int third = (int)Math.Round(length / 3d);
            for (int i = 0; i < 2 * third; i++)
            {
                bool early = i < third;
                int index = ((early ? start : end - 2 * third) + i - 1) * Step;
                for (int j = 0; j < Window; j++)
                {
                    int p = 2 * (index + j);
                    frame[j] = Hann[j] * (short)(pcm[p] | pcm[p+1] << 8);
                }
                double low = 0, high = 0, lowWeight = 0, highWeight = 0, treble = 0, bass = 0;
                // Goertzel bins from 100 Hz through 2.5 kHz.
                for (int k = 3; k < Coefficient.Length; k++)
                {
                    double power = BinPower(frame, k);
                    if (k < 35) { low += power; lowWeight += power*k; }
                    if (k >= 23) { high += power; highWeight += power*k; }
                    if (k >= 41) treble += power; else bass += power;
                }
                if (low <= 0 || high <= 0 || bass <= 0) return false;
                double scale = 16000.0 / Window / third;
                lowDrop += (early ? 1 : -1) * scale * lowWeight / low;
                if (early)
                {
                    initial += scale * highWeight / high;
                    earlyTreble += Math.Sqrt(treble / bass) / third;
                }
                else
                {
                    final += scale * highWeight / high;
                    strongest = Math.Max(strongest, Math.Sqrt(treble / bass));
                }
            }
            if (rounded)
                return length >= 22 && lowDrop > 320 && initial < 1000 && final - initial > 170 &&
                    earlyTreble < .06 && strongest < .1;
            return lowDrop > 45 && initial < 1250 && final > 1300 && final - initial > 390 &&
                earlyTreble < .09 && strongest > .04 && strongest > 1.5 * earlyTreble;
        }
    }
}
