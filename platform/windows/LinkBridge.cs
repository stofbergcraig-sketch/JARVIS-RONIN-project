using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Hermes.Core;

namespace Hermes.Platform
{
    // Only this exact loopback worker gets the temporary link. It has a
    // dedicated environment, no API keys, no agent, no shell and no profile.
    internal static class LinkBridge
    {
        private static readonly string Script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ronin-link.cjs");
        internal static bool Installed {get{return PortableNode.Find()!=null && File.Exists(Script);}}

        private static void CheckScript()
        {
            using(var script=typeof(LinkBridge).Assembly.GetManifestResourceStream("Ronin.Link.cjs"))
            using(var sha=SHA256.Create())
                if(script==null || EngineeringWorker.Digest(EngineeringWorker.CheckFile(Script,192*1024))!=
                    BitConverter.ToString(sha.ComputeHash(script)).Replace("-",""))
                    throw new InvalidDataException("Link files do not match.");
        }

        internal static void Run(Func<string,string,int,object> exchange,CancellationToken token,Func<int,string> relay=null)
        {
            string file=PortableNode.Find();
            if(file==null)throw new InvalidDataException("The offline companion is unavailable.");
            token.ThrowIfCancellationRequested();
            using(var check=new LocalPaths(file,false))
            using(var script=new LocalPaths(Script,false))
            {
                if(EngineeringWorker.Digest(EngineeringWorker.CheckFile(file,192L<<20))!=PortableNode.TrustedHash)
                    throw new InvalidDataException("Local link runtime changed.");
                CheckScript();
                var start=new ProcessStartInfo(file,"--permission --no-addons --disable-proto=throw --max-old-space-size=48 \""+Script+"\"") {
                    UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file),CreateNoWindow=true
                };
                start.EnvironmentVariables.Clear();
                start.EnvironmentVariables["SystemRoot"]=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if(relay!=null)start.EnvironmentVariables["RONIN_PHONE"]="1";
                var serializer=new JavaScriptSerializer {MaxJsonLength=48000,RecursionLimit=8};
                using(var worker=new OwnedWorker(start,null,token,true))
                {
                    bool started=false;
                    while(!token.IsCancellationRequested)
                    {
                        string line=worker.Output.ReadLine();
                        if(line==null)break;
                        token.ThrowIfCancellationRequested();
                        if(line.Length>3200)throw new InvalidDataException("Invalid link packet.");
                        // The worker sends only three primitive fields. No
                        // browser JSON or object graph enters the desktop.
                        var packet=serializer.DeserializeObject(line) as System.Collections.Generic.Dictionary<string,object>;
                        if(packet==null || !packet.ContainsKey("op") || !packet.ContainsKey("value"))
                            throw new InvalidDataException("Invalid link fields.");
                        string op=packet["op"] as string,value=packet["value"] as string;
                        if(op==null || value==null || value.Length>440 || started==(op=="ready"))
                            throw new InvalidDataException("Unexpected link request.");
                        int port=started?0:(int)packet["port"];
                        if(!started && relay!=null)
                        {
                            if(port<=1023 || port>65535)throw new InvalidDataException("Invalid local address.");
                            string authority=relay(port);
                            if(!PhoneRelay.ValidName(authority))throw new InvalidDataException("Private address unavailable.");
                            token.ThrowIfCancellationRequested();
                            worker.WriteLine(serializer.Serialize(new {authority}));
                        }
                        var answer=exchange(op,value,port);
                        if(answer==null)break;
                        if(started)worker.WriteLine(serializer.Serialize(answer));
                        started=true;
                    }
                }
            }
        }
    }
}
