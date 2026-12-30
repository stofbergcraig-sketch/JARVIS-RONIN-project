using System;

namespace Hermes.Platform
{
    // A stable speaker path can be removed without the nonlinear suppression
    // that sometimes removes the user's first syllable during double talk.
    // Keep WebRTC running in parallel for unknown, moving and nonlinear paths.
    internal sealed class SpeakerPath
    {
        private const int Frame = EchoProcessor.FrameSamples;
        private const int Lag = 32 * Frame;
        private const int Fit = 16 * Frame;
        private const int Check = 6 * Frame;
        private const int Taps = 5;
        private const int History = Lag + Fit + Check + Taps * Frame;
        private readonly short[] reference = new short[History];
        private readonly short[] capture = new short[History];
        private readonly double[] residual = new double[Fit];
        private readonly short[] difference = new short[Frame];
        private readonly int[] delay = new int[Taps];
        private readonly double[] gain = new double[Taps];
        private int frames, next = Fit / Frame, taps, age, mismatches;
        private bool locked;
        private double trainingPower;
        private int referenceFrames;

        // Each capture callback fits at most one reflection. Work over a fixed
        // snapshot and reserve later audio for independent validation.
        private void Learn()
        {
            int start = History - Fit - taps * Frame;
            if (taps == 0)
            {
                double power = 0;
                for (int i = 0; i < Fit; i++)
                {
                    double sample = capture[start + i];
                    residual[i] = sample;
                    power += sample * sample;
                }
                trainingPower = power;
                if (power < Fit * 250.0 * 250) { next = frames + 10; return; }
            }

            // Match against the residual at full lag resolution. Sparse time
            // samples are sufficient for the search. Fit gains at full rate.
            int best = 0;
            double score = 0;
            for (int lag = 0; lag <= Lag; lag++)
            {
                double xy = 0, xx = 1;
                for (int i = 0; i < Fit; i += 19)
                {
                    double x = reference[start + i - lag];
                    xy += x * residual[i];
                    xx += x * x;
                }
                if (xy * xy > score * xx) { score = xy * xy / xx; best = lag; }
            }
            delay[taps] = best;
            gain[taps++] = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int t = taps - 1; t >= 0; t--)
                {
                    int index = start - delay[t];
                    double xy = 0, xx = 1;
                    for (int i = 0; i < Fit; i++)
                    {
                        double x = reference[index + i];
                        xy += x * residual[i];
                        xx += x * x;
                    }
                    double step = xy / xx;
                    gain[t] += step;
                    for (int i = 0; i < Fit; i++) residual[i] -= step * reference[index + i];
                }
            if (taps == Taps)
            {
                // Never learn the caller's voice from a mixed interval simply
                // because the next few frames happened to be quiet.
                double error = 0;
                for (int i = 0; i < Fit; ++i) error += residual[i] * residual[i];
                if (error > .05 * trainingPower)
                {
                    taps = 0;
                    next = frames + 8;
                }
                else next = frames + Check / Frame;
            }
        }

        private double Predict(int sample)
        {
            double predicted = 0;
            for (int t = 0; t < taps; t++) predicted += reference[sample - delay[t]] * gain[t];
            return predicted;
        }

        private bool Valid()
        {
            double total = 0, error = 0;
            for (int i = History - Check; i < History; i++)
            {
                double sample = capture[i], diff = sample - Predict(i);
                total += sample * sample;
                error += diff * diff;
            }
            // Only adopt a path that removes at least 98% of the energy in
            // unseen audio and leaves less than the speech gate's noise floor.
            return total > Check * 250.0 * 250 && error < .02 * total && error < Check * 145.0 * 145;
        }

        // Volume keys change the strength of all reflections together.
        // Reuse only a measured proportional gain with the same delays.
        // A second voice, a moved speaker or a distorted sample falls back
        // to WebRTC. Never estimate taps on a mixed syllable here.
        private int consistent;
        private double ratio;
        private bool AcceptGain(double power, double expected, double dot)
        {
            if (expected < Frame * 180.0 * 180 || power < Frame * 85.0 * 85 ||
                dot <= 0 || dot*dot < .91*power*expected)
            {
                consistent = 0;
                return false;
            }
            double proposed = dot / expected;
            if (proposed < .12 || proposed > 5 || Math.Abs(proposed-1)<.06)
            {
                consistent = 0;
                return false;
            }
            if (consistent == 0 || Math.Abs(proposed - ratio) > .08 * ratio)
            {
                ratio = proposed;
                consistent = 1;
                return false;
            }
            ratio = (consistent*ratio + proposed) / (consistent+1);
            if (++consistent < 3 || dot*dot < .96*power*expected) return false;
            consistent = age = mismatches = 0;
            for (int t=0;t<taps;t++) gain[t] *= ratio;
            return true;
        }

        internal void Process(short[] render, short[] input, short[] clean)
        {
            Array.Copy(reference, Frame, reference, 0, History - Frame);
            Array.Copy(capture, Frame, capture, 0, History - Frame);
            Array.Copy(render, 0, reference, History - Frame, Frame);
            Array.Copy(input, 0, capture, History - Frame, Frame);
            frames++;
            bool present = false;
            for (int i = 0; i < Frame; i++)
                if (render[i] != 0) { present = true; break; }
            referenceFrames = present ? History / Frame : Math.Max(0, referenceFrames - 1);
            if (referenceFrames == 0)
            {
                locked = false;
                taps = 0;
                next = frames + Fit / Frame;
                return;
            }
            if (!locked)
            {
                if (frames < next) return;
                if (taps < Taps) { Learn(); return; }
                if (!Valid()) { taps = 0; next = frames + 4; return; }
                locked = true;
                age = mismatches = consistent = 0;
            }

            // Freeze the fit while someone is speaking. If the reference no
            // longer predicts the microphone, fall back to the native output.
            double power = 0, error = 0, expected = 0, dot = 0;
            for (int i = 0; i < Frame; i++)
            {
                double x = Predict(History - Frame + i), y = input[i], d = y - x;
                expected += x * x;
                power += y * y;
                error += d * d;
                dot += x * y;
                difference[i] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, d));
            }
            // A single vowel need not correlate with the reference over a
            // 10 ms window. Never replace it with unrelated delayed samples.
            if (AcceptGain(power, expected, dot)) return;
            bool active = expected > Frame * 200.0 * 200;
            bool lost = active && expected > 10 * power;
            bool scaled = active && error > Frame * 130.0 * 130 &&
                (expected - dot) * (expected - dot) > .70 * error * expected;
            bool changed = active && (lost || scaled || (power < 4 * expected && dot < .40 * expected));
            mismatches = changed ? mismatches + 1 : 0;
            age = power > Frame * 250.0 * 250 && error < .02 * power ? 0 : age + 1;
            if (mismatches >= 4 || age > 140)
            {
                locked = false;
                taps = 0;
                next = frames + 4;
                return;
            }
            // A gain change leaves a scaled copy of the speaker in the
            // residual. Hand that frame back to WebRTC immediately.
            if (!lost && !(scaled && dot * dot > .96 * expected * power))
                Array.Copy(difference, clean, Frame);
        }
    }
}
