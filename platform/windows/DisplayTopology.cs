using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Platform
{
    internal sealed class DisplayTopology
    {
        internal readonly int[] Numbers;
        internal readonly string Id,Label;
        internal readonly bool Identified;
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Display
        {
            internal int Size;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string Caption;
            internal int State;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string Id;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]internal string Key;
        }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern bool EnumDisplayDevicesW(string name,int index,ref Display device,int flags);
        private static string Monitor(string name)
        {
            var found=new List<string>();
            for(int i=0;i<16;i++)
            {
                var d=new Display{Size=Marshal.SizeOf(typeof(Display))};
                if(!EnumDisplayDevicesW(name,i,ref d,1))break;
                if((d.State&1)!=0 && !String.IsNullOrWhiteSpace(d.Id))found.Add(d.Id);
            }
            return found.Count==1?found[0]:"";
        }
        internal DisplayTopology(int[] numbers,string[] devices,Rectangle[] bounds,int primary)
        {
            Numbers=numbers;
            Identified=numbers.Length>0 && devices.All(s=>!string.IsNullOrEmpty(s)) && devices.Distinct().Count()==devices.Length &&
                numbers.Distinct().Count()==numbers.Length && numbers.All(n=>WorkspaceSlot.Allowed(n,true));
            Id=DisplayProfiles.Stamp(numbers.Select((n,i)=>string.Format(CultureInfo.InvariantCulture,
                "{0}:{1}:{2}:{3}:{4}:{5}:{6}",n,n==primary,bounds[i].X,bounds[i].Y,bounds[i].Width,bounds[i].Height,devices[i])));
            Label=String.Join("  ·  ",numbers.Select((n,i)=>n+"    "+bounds[i].Width+"×"+bounds[i].Height+(primary==n?" primary":"")).Take(4))+(numbers.Length>4?" …":"");
        }
        internal static DisplayTopology Read()
        {
            var screens=Screen.AllScreens.OrderBy(s=>s.DeviceName,StringComparer.OrdinalIgnoreCase).ToArray();
            return new DisplayTopology(screens.Select(s=>WorkspaceSlot.ScreenNumber(s.DeviceName)).ToArray(),
                screens.Select(s=>Monitor(s.DeviceName)).ToArray(),screens.Select(s=>s.Bounds).ToArray(),
                screens.Where(s=>s.Primary).Select(s=>WorkspaceSlot.ScreenNumber(s.DeviceName)).FirstOrDefault());
        }
    }
}
