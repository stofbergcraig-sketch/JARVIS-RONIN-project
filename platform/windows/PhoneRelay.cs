using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Platform
{
    internal interface IPhoneRelay : IDisposable
    {
        string Start(int port);
    }
    // The paired browser ALWAYS lands on the existing loopback worker. The
    // owner may temporarily put a private HTTPS Serve session in front of it.
    // No external listener is bound by Ronin, even if startup fails.
    internal sealed class PhoneRelay : IPhoneRelay
    {
        private static readonly string Tool=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.ProgramFiles),"Tailscale","tailscale.exe");
        private readonly CancellationTokenSource session;
        private OwnedWorker process;
        internal static bool Available {get{return !VoicePolicy.PrivateReview && File.Exists(Tool);}}

        internal PhoneRelay(CancellationTokenSource owner){session=owner;}

        internal static bool ValidName(string value)
        {
            const string label=@"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?";
            return value!=null && value.Length<=140 &&
                Regex.IsMatch(value,@"\A"+label+@"\."+label+@"\.ts\.net:8755\z",RegexOptions.CultureInvariant);
        }
        internal static bool NoConfiguration(string status)
        {
            return status!=null && Regex.IsMatch(status,@"\A\s*(?:null|\{\s*\})\s*\z");
        }
        internal static string ReadAddress(TextReader report,string destination)
        {
            // Do not show the owner an address until the CLI reports both
            // the correct private mode and a proxy to this particular worker.
            bool available=false;
            string address=null;
            for(int i=0;i<10;i++)
            {
                string line=report.ReadLine();
                if(line==null || line.Length>512)break;
                line=line.Trim();
                if(line=="")continue;
                if(!available && line=="Available within your tailnet:"){available=true;continue;}
                if(available && address==null && line.StartsWith("https://",StringComparison.Ordinal))
                {
                    address=line.Substring(8).TrimEnd('/');
                    if(ValidName(address))continue;
                }
                else if(address!=null && Regex.Replace(line,@"\s+"," ").TrimEnd('/')=="|-- proxy "+destination)
                    return address;
                break;
            }
            throw new InvalidDataException("Private HTTPS was not confirmed.");
        }
        private static ProcessStartInfo Command(string arguments)
        {
            var run=new ProcessStartInfo(Tool,arguments) {
                WorkingDirectory=Path.GetDirectoryName(Tool),UseShellExecute=false,CreateNoWindow=true
            };
            run.EnvironmentVariables.Clear();
            run.EnvironmentVariables["SystemRoot"]=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            run.EnvironmentVariables["ProgramData"]=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return run;
        }
        public string Start(int port)
        {
            if(!Available || port<1024 || port>65535 || process!=null)throw new InvalidOperationException();
            using(var pinned=new LocalPaths(Tool,false))
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(session.Token))
            {
                limit.CancelAfter(8000);
                if(!SignedTool(Tool))throw new InvalidDataException("Tailscale signature not verified.");
                using(var status=new OwnedWorker(Command("serve status --json"),null,limit.Token))
                {
                    var config=new char[2048];
                    int length=status.Output.ReadBlock(config,0,config.Length);
                    if(length>=config.Length || !status.Succeeded(1200) || !NoConfiguration(new string(config,0,length)))
                        throw new InvalidDataException("This PC already has a Serve configuration, or Serve is unavailable.");
                }
                // A foreground CLI session is scoped to its owning Windows
                // job. Do not replace, reset or enable a persistent service.
                session.CancelAfter(9000);
                string destination="http://127.0.0.1:"+port.ToString(CultureInfo.InvariantCulture);
                process=new OwnedWorker(Command("serve --https=8755 "+destination),null,session.Token);
                string name=ReadAddress(process.Output,destination);
                session.Token.ThrowIfCancellationRequested();
                session.CancelAfter(TimeSpan.FromMinutes(18));
                var pipe=process.Output;
                Task.Run(()=>{
                    try{while(pipe.ReadLine()!=null){}}
                    catch(IOException){}
                    catch(ObjectDisposedException){}
                    finally{try{session.Cancel();}catch(ObjectDisposedException){}}
                });
                return name;
            }
        }
        public void Dispose(){if(process!=null){process.Dispose();process=null;}}

        internal static bool SignedTool(string path)
        {
            var action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var file=new FileInfoTrust {size=Marshal.SizeOf(typeof(FileInfoTrust))};
            var data=new Trust {size=Marshal.SizeOf(typeof(Trust)),ui=2,choice=1,flags=0x1000};
            file.path=Marshal.StringToCoTaskMemUni(path);
            try
            {
                data.file=Marshal.AllocCoTaskMem(file.size);
                Marshal.StructureToPtr(file,data.file,false);
                if(WinVerifyTrust(new IntPtr(-1),ref action,ref data)!=0)return false;
                using(var raw=X509Certificate.CreateFromSignedFile(path))
                using(var certificate=new X509Certificate2(raw))
                    return Regex.IsMatch(certificate.GetNameInfo(X509NameType.SimpleName,false),
                        @"\ATailscale,? Inc\.?\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            }
            finally{Marshal.FreeCoTaskMem(file.path);Marshal.FreeCoTaskMem(data.file);}
        }
        [StructLayout(LayoutKind.Sequential)] private struct FileInfoTrust
        {
            internal int size;
            internal IntPtr path,handle,subject;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Trust
        {
            internal int size;
            internal IntPtr policy,sip;
            internal int ui,revocation,choice;
            internal IntPtr file;
            internal int action;
            internal IntPtr state,url;
            internal int flags,context;
            internal IntPtr signature;
        }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("wintrust.dll",ExactSpelling=true)]
        private static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref Trust data);
    }
}
