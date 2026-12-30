using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Hermes.Core;

namespace Hermes.Platform
{
    // No device enumeration or external process. This sampler runs only while
    // the user has the System pane in view. Each call owns a single snapshot.
    internal sealed class MachineSample
    {
        internal double? Cpu,Gpu;
        internal ulong VideoUsed,VideoTotal;
        internal long Space,Capacity;
        internal MemoryReading Ram;
        internal string Adapter,Drive,OtherGraphics;
        internal int? Temperature;
        internal DateTime At;
        internal bool MayReadRam;
        internal static MachineSample Capture(bool allowRam,CancellationToken token)
        {
            var sample=new MachineSample{MayReadRam=allowRam};
            token.ThrowIfCancellationRequested();
            sample.Cpu=WindowsLocalTools.ProcessorUsage(token);
            if(allowRam)sample.Ram=new WindowsMemory().Read();
            try
            {
                var disk=new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                if(disk.DriveType==DriveType.Fixed && disk.IsReady)
                {
                    sample.Drive=disk.Name;
                    sample.Capacity=disk.TotalSize;
                    sample.Space=disk.AvailableFreeSpace;
                }
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            token.ThrowIfCancellationRequested();
            bool ok;
            var nv=NvidiaMetrics.Read(token,out ok,sample);
            if(nv==null)sample.OtherGraphics=GpuCounters.Read(token);
            token.ThrowIfCancellationRequested();
            sample.At=DateTime.Now;
            return sample;
        }
        private static string GiB(ulong bytes) {return (bytes/1073741824d).ToString("0.0",CultureInfo.CurrentCulture);}
        internal string[] Labels {get{return new[]{"Processor","Memory","Graphics","Video memory","System drive"};}}
        internal string[] Values
        {
            get
            {
                return new[]{
                    Cpu.HasValue?Cpu.Value.ToString("0.0")+"%":"Unavailable",
                    !MayReadRam?"Permission off":Ram==null?"Unavailable":GiB(Ram.UsedBytes)+" / "+GiB(Ram.TotalBytes)+" GiB",
                    (Gpu.HasValue?Gpu.Value.ToString("0")+"%":"Unavailable")+
                        (Temperature.HasValue?"    "+Temperature.Value+" °C":""),
                    VideoTotal>0?GiB(VideoUsed)+" / "+GiB(VideoTotal)+" GiB":"Unavailable",
                    Capacity>0?GiB((ulong)Space)+" GiB free":"Unavailable"
                };
            }
        }
        internal double?[] Fractions
        {
            get{return new double?[]{Cpu/100,!MayReadRam||Ram==null?(double?)null:Ram.UsedBytes/(double)Ram.TotalBytes,
                Gpu/100,VideoTotal>0?VideoUsed/(double)VideoTotal:(double?)null,
                Capacity>0?1-Space/(double)Capacity:(double?)null};}
        }
        internal string Detail
        {
            get
            {
                return "CPU temperature unavailable. "+(Temperature.HasValue?"":"GPU temperature unavailable. ")+
                    (Capacity>0?Drive+"  "+GiB((ulong)Capacity)+" GiB total. ":"")+
                    (Adapter??OtherGraphics??"Graphics unavailable.")+
                    (!MayReadRam?"    Allow RAM readings in Settings to include memory.":"");
            }
        }
    }
}
