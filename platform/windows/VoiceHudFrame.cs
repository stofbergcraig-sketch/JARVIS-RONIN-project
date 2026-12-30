using System;
using System.Diagnostics;
using System.Threading;

namespace Hermes.Platform
{
    internal enum HudMode { Idle, Muted, Listening, Processing, Speaking, Paused, Unavailable }

    [Flags]
    internal enum HudFlags
    {
        InputMuted = 1, OutputMuted = 2, InputFailed = 4, OutputFailed = 8,
        Speaking = 16, Paused = 32, Busy = 64, Standby = 128
    }

    // Each capture owns its meter. A stale callback can only touch the retired
    // instance. No sample buffer, device handle or caption crosses into the HUD.
    internal sealed class HudCapture
    {
        private int phase, level = -1;
        private long opened, measured;
        internal void Start(long now)
        {
            if (Interlocked.CompareExchange(ref opened, now, 0) == 0)
                Interlocked.CompareExchange(ref phase, 1, 0);
        }
        internal void Measure(int percent, long now)
        {
            Volatile.Write(ref level, Math.Max(0, Math.Min(100, percent)));
            Volatile.Write(ref measured, now);
        }
        internal void End() { Volatile.Write(ref phase, 2); }

        internal HudMode Read(long now, out float signal)
        {
            signal = -1;
            if (Volatile.Read(ref phase) != 1) return HudMode.Processing;
            long last = Volatile.Read(ref measured);
            if (now - (last == 0 ? Volatile.Read(ref opened) : last) > Stopwatch.Frequency / 2)
                return HudMode.Unavailable;
            if (last != 0) signal = Volatile.Read(ref level) / 100f;
            return HudMode.Listening;
        }
    }

    internal struct VoiceHudFrame
    {
        internal HudMode Mode;
        internal int Generation;
        internal bool MicMuted, Standby, OutputFailed;
        internal float Level;

        internal static VoiceHudFrame Read(HudFlags flags, HudCapture input, float output, long now)
        {
            var frame = new VoiceHudFrame { Level = -1, MicMuted = (flags & HudFlags.InputMuted) != 0 };
            if ((flags & (HudFlags.Speaking | HudFlags.OutputMuted)) == HudFlags.Speaking)
            {
                frame.Mode = HudMode.Speaking;
                frame.Level = output;
            }
            else if (!frame.MicMuted && input != null)
                frame.Mode = input.Read(now, out frame.Level);
            else if ((flags & HudFlags.Busy) != 0) frame.Mode = HudMode.Processing;
            else if ((flags & HudFlags.OutputFailed) != 0 && (flags & HudFlags.OutputMuted) == 0)
            {
                frame.Mode = HudMode.Unavailable;
                frame.OutputFailed = true;
            }
            else if (!frame.MicMuted && (flags & HudFlags.InputFailed) != 0) frame.Mode = HudMode.Unavailable;
            else if ((flags & HudFlags.Paused) != 0) frame.Mode = HudMode.Paused;
            else if (frame.MicMuted) frame.Mode = HudMode.Muted;
            else frame.Standby = (flags & HudFlags.Standby) != 0;
            return frame;
        }
    }
}
