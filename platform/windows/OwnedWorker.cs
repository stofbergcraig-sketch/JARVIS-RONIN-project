using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Hermes.Platform
{
    // One pinned, reviewed worker and its children. This is not a command skill.
    // Assign before first instruction: a Python venv launcher immediately starts
    // a child that would otherwise outlive cancellation and hold the pipes open.
    internal sealed class OwnedWorker : IDisposable
    {
        private SafeFileHandle job, process;
        private CancellationTokenRegistration abort;
        private readonly AnonymousPipeServerStream send = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        private readonly AnonymousPipeServerStream receive = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        internal StreamReader Output { get; private set; }
        internal Stream Input { get { return send; } }
        internal bool HasExited { get { return WaitForSingleObject(process, 0) == 0; } }

        internal OwnedWorker(ProcessStartInfo info, byte[] request, CancellationToken token, bool duplex = false)
        {
            try
            {
                if (info.UseShellExecute || !Path.IsPathRooted(info.FileName) || !Path.IsPathRooted(info.WorkingDirectory))
                    throw new InvalidOperationException("A local worker needs an explicit path.");
                token.ThrowIfCancellationRequested();
                MemoryBudget.PrepareWorkers();
                job = CreateJobObject(IntPtr.Zero, null);
                var limits = new JobLimits { Flags = 0x2000 };
                Check(!job.IsInvalid && SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(JobLimits))));
                Start(info);
                abort = token.Register(() => job.Dispose());
                token.ThrowIfCancellationRequested();
                send.DisposeLocalCopyOfClientHandle();
                receive.DisposeLocalCopyOfClientHandle();
                Output = new StreamReader(receive, new UTF8Encoding(false, true), false, 4096);
                if (request != null) send.Write(request, 0, request.Length);
                if (!duplex) send.Dispose();
            }
            catch { Dispose(); token.ThrowIfCancellationRequested(); throw; }
        }

        // A single worker thread writes one response for each validated request.
        internal void WriteLine(string message)
        {
            byte[] data = Encoding.UTF8.GetBytes(message + "\n");
            try { send.Write(data, 0, data.Length); }
            finally { Array.Clear(data, 0, data.Length); }
        }

        internal bool Succeeded(int timeout)
        {
            uint code;
            return WaitForSingleObject(process,(uint)timeout) == 0 && GetExitCodeProcess(process, out code) && code == 0;
        }

        private void Start(ProcessStartInfo info)
        {
            var env = info.EnvironmentVariables;
            var block = String.Join("\0", env.Keys.Cast<string>().OrderBy(k=>k, StringComparer.OrdinalIgnoreCase)
                .Select(k=>k+"="+env[k]))+"\0\0";
            var args = new StringBuilder("\""+info.FileName+"\" "+info.Arguments);
            IntPtr bytes = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref bytes);
            if (bytes == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            var attributes = Marshal.AllocHGlobal(bytes);
            bool ready = false;
            var handles = Marshal.AllocHGlobal(IntPtr.Size*3);
            var environment = Marshal.StringToHGlobalUni(block);
            var security = new Security { size = Marshal.SizeOf(typeof(Security)), inherit = true };
            try
            {
                using (var discard = CreateFile("NUL",0x40000000,3,ref security,3,0,IntPtr.Zero))
                {
                    Check(!discard.IsInvalid);
                    var start = new Startup {
                        cb=Marshal.SizeOf(typeof(Startup)), flags=0x100,
                        input=send.ClientSafePipeHandle.DangerousGetHandle(),
                        output=receive.ClientSafePipeHandle.DangerousGetHandle(),
                        error=discard.DangerousGetHandle(), attributes=attributes
                    };
                    Marshal.Copy(new[]{start.input,start.output,start.error},0,handles,3);
                    ready=InitializeProcThreadAttributeList(attributes,1,0,ref bytes);
                    Check(ready && UpdateProcThreadAttribute(attributes,0,(IntPtr)0x20002,handles,
                        (IntPtr)(IntPtr.Size*3),IntPtr.Zero,IntPtr.Zero));
                    ProcessInfo pi;
                    // Suspended, no console, Unicode environment, explicit handle allowlist.
                    Check(CreateProcess(info.FileName,args,IntPtr.Zero,IntPtr.Zero,true,0x08080404,
                        environment,info.WorkingDirectory,ref start,out pi));
                    process = new SafeFileHandle(pi.process,true);
                    using (var thread = new SafeFileHandle(pi.thread,true))
                    {
                        if (!MemoryBudget.AddWorker(process.DangerousGetHandle()) ||
                            !AssignProcessToJobObject(job, process) || ResumeThread(thread)==uint.MaxValue)
                        {
                            var error = new Win32Exception(Marshal.GetLastWin32Error());
                            TerminateProcess(process,1);
                            throw error;
                        }
                    }
                }
            }
            finally
            {
                if (ready) DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
                Marshal.FreeHGlobal(handles);
                Marshal.ZeroFreeGlobalAllocUnicode(environment);
            }
        }

        private static void Check(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }

        public void Dispose()
        {
            abort.Dispose();
            if (job!=null) job.Dispose();
            if (process!=null && !process.IsClosed)
            {
                WaitForSingleObject(process,1500);
                process.Dispose();
            }
            if (Output!=null) Output.Dispose();
            receive.Dispose();
            send.Dispose();
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Startup {
            public int cb; public string reserved,desktop,title;
            public int x,y,width,height,columns,rows,fill,flags; public short show,extra;
            public IntPtr extraPtr,input,output,error,attributes;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Security { public int size; public IntPtr descriptor; public bool inherit; }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr process,thread; public int pid,tid; }
        [StructLayout(LayoutKind.Explicit,Size=144)] private struct JobLimits { [FieldOffset(16)] public uint Flags; }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeFileHandle CreateJobObject(IntPtr attrs,string name);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool SetInformationJobObject(SafeFileHandle job,int type,ref JobLimits limits,int size);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool AssignProcessToJobObject(SafeFileHandle job,SafeFileHandle process);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern uint ResumeThread(SafeFileHandle thread);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern SafeFileHandle CreateFile(string path,uint access,int share,ref Security security,int creation,int flags,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool CreateProcess(string app,StringBuilder args,IntPtr a,IntPtr b,bool inherit,uint flags,IntPtr env,string cwd,ref Startup info,out ProcessInfo result);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool InitializeProcThreadAttributeList(IntPtr address,int count,int flags,ref IntPtr bytes);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool UpdateProcThreadAttribute(IntPtr address,int flags,IntPtr which,IntPtr value,IntPtr bytes,IntPtr previous,IntPtr length);
        [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr address);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeFileHandle process,uint ms);
        [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(SafeFileHandle process,out uint code);
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(SafeFileHandle process,uint code);
    }
}
