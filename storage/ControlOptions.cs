using System;
using System.IO;

namespace Hermes.Storage
{
    // Additive singleton like living_options. No existing preference is rewritten.
    internal sealed class ControlOptions
    {
        internal static readonly string[] Positions = { "Top", "Bottom", "Window" };
        internal static readonly string[] GuideKeys = { "G", "J", "Y", "U", "I", "F9", "F10" };
        internal static readonly int[] Durations = { 3, 6, 10, 15, 30 };
        internal bool HudEnabled, ReducedMotion, GuideEnabled, ShortcutsEnabled;
        internal bool AllowInterruption = true;
        internal string HudPlacement = "Top", GuideKey = "G";
        internal int GuideSeconds = 6;
        internal ControlOptions Copy() { return (ControlOptions)MemberwiseClone(); }

        internal int Encode()
        {
            int position = Array.IndexOf(Positions, HudPlacement);
            int key = Array.IndexOf(GuideKeys, GuideKey);
            int duration = Array.IndexOf(Durations, GuideSeconds);
            if (position < 0 || key < 0 || duration < 0) throw new InvalidDataException("Invalid Controls preference.");
            return (HudEnabled ? 1 : 0) | (ReducedMotion ? 2 : 0) | (GuideEnabled ? 4 : 0) |
                (ShortcutsEnabled ? 8 : 0) | (AllowInterruption ? 0 : 16) | position << 5 | key << 7 | duration << 10;
        }

        internal static ControlOptions Decode(int value)
        {
            int p = (value >> 5) & 3, k = (value >> 7) & 7, d = (value >> 10) & 7;
            if (p >= Positions.Length || k >= GuideKeys.Length || d >= Durations.Length || value < 0 || value > 8191)
                return new ControlOptions();
            return new ControlOptions { HudEnabled = (value & 1) != 0, ReducedMotion = (value & 2) != 0,
                GuideEnabled = (value & 4) != 0, ShortcutsEnabled = (value & 8) != 0,
                AllowInterruption = (value & 16) == 0, HudPlacement = Positions[p], GuideKey = GuideKeys[k], GuideSeconds = Durations[d] };
        }
    }

    internal sealed partial class SettingsStore
    {
        internal ControlOptions GetControlOptions()
        {
            lock (gate) return ControlOptions.Decode((int)ReadOneInteger("SELECT flags FROM control_options WHERE id=1"));
        }
        internal void SaveControlOptions(ControlOptions options)
        {
            int flags = options.Encode();
            if (!Update("UPDATE control_options SET flags=?1 WHERE id=1", stmt => BindInt(stmt, 1, flags)))
                throw new InvalidDataException("Controls could not be saved.");
        }
    }
}
