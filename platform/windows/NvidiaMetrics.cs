using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Hermes.Platform
{
    internal static class NvidiaMetrics
    {
        internal static string Read(CancellationToken cancellation, out bool complete, MachineSample dashboard=null)
        {
            complete = false;
            try
            {
                if (Init() != 0)
                    return null;
                try
                {
                    uint count;
                    if (Count(out count) != 0)
                        return null;
                    var lines = new List<string>();
                    bool allAvailable = count > 0;
                    for (uint index = 0; index < Math.Min(count, 8U); index++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        IntPtr device;
                        if (Handle(index, out device) != 0)
                            continue;
                        var name = new StringBuilder(128);
                        string label = Name(device, name, (uint)name.Capacity) == 0 ? name.ToString() : "NVIDIA adapter " + (index + 1);
                        Utilization utilization;
                        Memory memory;
                        bool hasUsage = Usage(device, out utilization) == 0 && utilization.Gpu <= 100;
                        bool hasMemory = Bytes(device, out memory) == 0 && memory.Total > 0 && memory.Used <= memory.Total;
                        if(dashboard!=null && dashboard.Adapter==null)
                        {
                            dashboard.Adapter=label;
                            if(hasUsage)dashboard.Gpu=utilization.Gpu;
                            if(hasMemory){dashboard.VideoTotal=memory.Total;dashboard.VideoUsed=memory.Used;}
                            dashboard.Temperature=TemperatureOf(device);
                        }
                        allAvailable &= hasUsage && hasMemory;
                        string gpu = hasUsage ? utilization.Gpu + "%" : "unavailable";
                        string vram = hasMemory
                            ? string.Format("{0:0} of {1:0} MiB dedicated", memory.Used / 1048576.0, memory.Total / 1048576.0)
                            : "unavailable";
                        lines.Add(label + " · GPU " + gpu + " · VRAM " + vram);
                    }
                    complete = allAvailable && lines.Count == count;
                    return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
                }
                finally { Shutdown(); }
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { complete = false; return null; }
            catch (BadImageFormatException) { return null; }
        }

        // Reuse the existing read-only provider. Don't launch a console,
        // inspect other processes or query the adapter for direct commands.
        private static readonly object Meter = new object();
        private static DateTime nextCheck;
        private static int freeMiB = -1;
        internal static int GpuLoad { get; private set; }
        internal static int FreeMiB(bool refresh=false)
        {
            lock (Meter)
            {
                if (!refresh && DateTime.UtcNow<nextCheck) return freeMiB;
                nextCheck=DateTime.UtcNow.AddSeconds(2);
                freeMiB=-1;
                GpuLoad=-1;
                try
                {
                    if (Init()!=0) return -1;
                    try
                    {
                        IntPtr device; Memory bytes;
                        if (Handle(0,out device)==0 && Bytes(device,out bytes)==0 &&
                            bytes.Total>0 && bytes.Free<=bytes.Total)
                        {
                            freeMiB=(int)(bytes.Free>>20);
                            Utilization current;
                            if (Usage(device,out current)==0 && current.Gpu<=100)
                                GpuLoad=(int)current.Gpu;
                        }
                    }
                    finally { Shutdown(); }
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                catch (BadImageFormatException) { }
                return freeMiB;
            }
        }

        private const string Library = "nvml.dll";
        [StructLayout(LayoutKind.Sequential)] private struct TemperatureV1 {internal uint Version,Sensor;internal int Degrees;}
        private static int? TemperatureOf(IntPtr device)
        {
            // NVML_TEMPERATURE_GPU = 0. Use the versioned read when exported.
            var t=new TemperatureV1{Version=(1U<<24)|(uint)Marshal.SizeOf(typeof(TemperatureV1))};
            try{if(Temperature(device,ref t)==0 && t.Degrees>=-40 && t.Degrees<=150)return t.Degrees;}
            catch(EntryPointNotFoundException){}
            try{uint value;if(LegacyTemperature(device,0,out value)==0&&value<=150)return (int)value;}
            catch(EntryPointNotFoundException){}
            return null;
        }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint="nvmlDeviceGetTemperatureV",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        private static extern int Temperature(IntPtr device,ref TemperatureV1 temperature);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint="nvmlDeviceGetTemperature",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        private static extern int LegacyTemperature(IntPtr device,uint type,out uint degrees);

        [StructLayout(LayoutKind.Sequential)] private struct Memory { internal ulong Total, Free, Used; }
        [StructLayout(LayoutKind.Sequential)] private struct Utilization { internal uint Gpu, Memory; }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint = "nvmlInit_v2", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int Init();

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint = "nvmlShutdown", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int Shutdown();

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint = "nvmlDeviceGetCount_v2", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int Count(out uint count);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint = "nvmlDeviceGetHandleByIndex_v2", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int Handle(uint index, out IntPtr device);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint = "nvmlDeviceGetName", CharSet = CharSet.Ansi, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int Name(IntPtr device, StringBuilder name, uint length);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint = "nvmlDeviceGetUtilizationRates", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int Usage(IntPtr device, out Utilization value);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, EntryPoint = "nvmlDeviceGetMemoryInfo", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int Bytes(IntPtr device, out Memory memory);
    }
}
