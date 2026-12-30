namespace Hermes.Core
{
    internal sealed class OutputState
    {
        internal readonly int Level;
        internal readonly bool Muted;
        internal readonly string Device;

        internal OutputState(int level, bool muted, string device)
        {
            Level = level;
            Muted = muted;
            Device = device;
        }

        internal string Describe()
        {
            return Muted ? "Windows output is muted at " + Level + "%."
                : "Windows output volume is " + Level + "%.";
        }
    }
}
