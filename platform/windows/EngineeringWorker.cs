using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Hermes.Core;

namespace Hermes.Platform
{
    internal sealed class StudioFile
    {
        internal readonly string Folder;
        internal readonly CadDesign Design;
        internal readonly ScenePlan Scene;
        internal readonly string Fingerprint, NativeFingerprint;
        internal StudioFile(string folder,CadDesign design,ScenePlan scene,string nativeFingerprint=null)
        {
            Folder=folder;Design=design;Scene=scene;
            NativeFingerprint=nativeFingerprint;
            Fingerprint=EngineeringWorker.Digest(Path.Combine(Folder,"assembly.json"));
        }
        internal WorkshopStudy Study(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string file=Export("assembly.json");
            string proof=EngineeringWorker.CheckFile(Path.Combine(Folder,"verified.json"),2048);
            using(var pin=new LocalPaths(file,false))
            using(var report=new LocalPaths(proof,false))
            {
                if(EngineeringWorker.Digest(file)!=Fingerprint)throw new InvalidDataException("Model changed after verification.");
                var utf8=new UTF8Encoding(false,true);
                var doc=CadDocument.Parse(File.ReadAllText(file,utf8),File.ReadAllText(proof,utf8),Design);
                return WorkshopStudy.FromCad(doc,Design,Fingerprint,token);
            }
        }
        internal string Export(string name)
        {
            switch(name)
            {
                case "RONIN.step":case "RONIN.FCStd":case "RONIN.obj":case "assembly.json":break;
                default:throw new InvalidDataException("Choose a generated assembly export.");
            }
            return EngineeringWorker.CheckFile(Path.Combine(Folder,name),32*1024*1024);
        }
    }

    // The app resolves pinned portable tools, never shell associations, plugins,
    // a command from chat or an executable found in the model's folder.
    internal static class EngineeringWorker
    {
        internal const string FreeCad="FreeCAD_26.3-Windows-x86_64";
        internal const string Blender="blender-5.3.1-windows-x64";
        private static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        private static readonly string[] Slots={"HOME","LOCALAPPDATA","APPDATA","USERPROFILE","TEMP","TMP",
            "FREECAD_USER_HOME","FREECAD_USER_TEMP","FREECAD_USER_DATA","FREECAD_USER_CACHE",
            "BLENDER_USER_RESOURCES","BLENDER_USER_CONFIG"};

        internal static string CheckFile(string path,long cap)
        {
            var file=new FileInfo(path);
            if(!file.Exists||file.Length<=0||file.Length>cap)throw new InvalidDataException("Missing or oversized engineering file.");
            if(file.FullName.Length<4 || file.FullName[1]!=':' || file.FullName.IndexOf(':',2)>=0 ||
                new DriveInfo(Path.GetPathRoot(file.FullName)).DriveType!=DriveType.Fixed ||
                (file.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Choose an ordinary local file.");
            CheckRoot(file.DirectoryName);
            return file.FullName;
        }
        internal static void CheckRoot(string path)
        {
            for(var folder=new DirectoryInfo(path);folder!=null;folder=folder.Parent)
                if(folder.Exists && (folder.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Linked directories are outside the studio.");
        }
        internal static string Digest(string path)
        {
            using(var stream=File.OpenRead(path))
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
        }
        private static string Verify(string path,string hash)
        {
            string checkedPath=CheckFile(path,512L*1024*1024);
            if(Digest(checkedPath)!=hash) throw new InvalidDataException("The portable tool differs from the verified build.");
            return checkedPath;
        }
        internal static IEnumerable<string> ToolRoots()
        {
            var executable=AppDomain.CurrentDomain.BaseDirectory;
            var candidates=new List<string> {Path.Combine(executable,"Tools"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RONIN","Tools")};
            // A development or local review build can share the same private
            // installation. Never search arbitrary parents of an opened file.
            var check=new DirectoryInfo(executable);
            for(int i=0;i<5 && check!=null;i++,check=check.Parent)
            {
                if(!File.Exists(Path.Combine(check.FullName,"docs","RONIN_MASTER_GOAL.md")) ||
                    !File.Exists(Path.Combine(check.FullName,"scripts","build.ps1")))continue;
                candidates.Add(Path.Combine(check.FullName,"local","ronin-tools"));break;
            }
            return candidates;
        }
        internal static string FindTool(string kind)
        {
            if(kind!=FreeCad && kind!=Blender)throw new InvalidDataException("Unknown workshop tool.");
            foreach(string root in ToolRoots())
            {
                string path=Path.Combine(root,kind);
                if(!Directory.Exists(path))continue;
                if(kind==FreeCad)
                {
                    Verify(Path.Combine(path,"bin","FreeCAD.pyd"),"C6DE1529580F5377149E189999CDDC1283C0DDAE0F84008C53791B6A944F3DF1");
                    Verify(Path.Combine(path,"bin","FreeCADApp.dll"),"D3AEB38C481292372F1DCF2534A79EF8BBDD7A2D83061448258304D2FE1D5427");
                    Verify(Path.Combine(path,"lib","Part.pyd"),"9EFE27BEE26D592A501A4B372EEF17A8FDBFB4D40A96A7F929C8026E9A494C09");
                    return Verify(Path.Combine(path,"bin","python.exe"),"53D23BCD8BF93F6AAF6AAC2590D2D601FB7AB41541D786271FFE022B6D669AE5");
                }
                return Verify(Path.Combine(path,"blender.exe"),"EC3F3C8B219A91DE7BD6AFE48D2E5DD46CE2B4E39D057B9CE6A39BA6A2DF6820");
            }
            throw new FileNotFoundException("This local tool isn't installed.");
        }
        internal static string Workspace(string root,string label)
        {
            if(label!="cad" && label!="film" && label!="pack" && label!="spin" && label!="editor")throw new InvalidDataException("Unknown workspace.");
            string path=Path.Combine(root,"Studio",label+"-"+Guid.NewGuid().ToString("N"));
            CheckRoot(path);
            var drive=new DriveInfo(Path.GetPathRoot(path));
            if(drive.DriveType!=DriveType.Fixed || drive.AvailableFreeSpace<1024L*1024*1024)
                throw new InvalidDataException("Choose a local workspace with at least a gigabyte free.");
            if(Directory.Exists(path))throw new IOException("That job already exists.");
            Directory.CreateDirectory(path);
            CheckRoot(path);
            return path;
        }
        private static void WriteResource(string file,string resource)
        {
            using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                if(input==null)throw new InvalidDataException("Missing workshop resource.");
                input.CopyTo(output);
            }
        }

        private static void IsolateEnvironment(ProcessStartInfo info)
        {
            var env=info.EnvironmentVariables;
            env.Clear();
            env["SYSTEMROOT"]=env["WINDIR"]=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            env["PATH"]=Path.GetDirectoryName(info.FileName)+";"+Environment.SystemDirectory+";"+env["WINDIR"];
            foreach(var key in Slots)env[key]=info.WorkingDirectory;
            env["OMP_NUM_THREADS"]=env["OPENBLAS_NUM_THREADS"]="2";
            env["PYTHONNOUSERSITE"]="1";
        }

        // A native handoff can only use a worker result from this session.
        // Work on a fresh copy so editor saves cannot alter a verified revision.
        internal static ProcessStartInfo EditorCopy(string root,StudioFile model,StudioFilm animation)
        {
            bool film=animation!=null;
            if(model==null || model.NativeFingerprint==null || (film && animation.Source!=model))
                throw new InvalidDataException("Select the matching verified model.");
            string fingerprint=film?animation.NativeFingerprint:model.NativeFingerprint;
            string original=film?CheckFile(animation.Native,64*1024*1024):model.Export("RONIN.FCStd");
            string exe=film?FindTool(Blender):Verify(Path.Combine(Path.GetDirectoryName(FindTool(FreeCad)),"FreeCAD.exe"),
                "63D734322B13CB24F96C2E3578F7E5ED9BF619D6CAA92B22A45000AD838B458D");
            string job;
            using(var document=new LocalPaths(original,false))
            {
                if(Digest(original)!=fingerprint)throw new InvalidDataException("The native file changed.");
                job=Workspace(root,"editor");
                string copy=Path.Combine(job,film?"RONIN.blend":"RONIN.FCStd");
                using(var destination=new LocalPaths(job,true))
                {
                    File.Copy(original,copy,false);
                    if(Digest(copy)!=fingerprint)throw new InvalidDataException("The editor copy changed.");
                }
            }
            var info=new ProcessStartInfo {
                FileName=exe,WorkingDirectory=job,UseShellExecute=false,
                Arguments=film?"--factory-startup --disable-autoexec --offline-mode -noaudio --threads 2 RONIN.blend":
                    "--log-file session.log -u user.cfg -s system.cfg RONIN.FCStd"
            };
            IsolateEnvironment(info);
            return info;
        }

        internal static void RunTool(string job,string exe,bool blender,string mode,Action<string> progress,CancellationToken cancel)
        {
            if(!Regex.IsMatch(mode,@"\A(?:model|author|frame|review)\z"))throw new InvalidDataException("Unknown request.");
            var mem=new WindowsMemory();
            if((mem.Read()??new MemoryReading(1,0)).AvailableBytes<2100UL*1048576)
                throw new InvalidOperationException("Leave more free memory for the workshop.");
            var script=Path.Combine(job,"worker.py");
            WriteResource(script,blender?"Ronin.Film.py":"Ronin.Cad.py");
            try
            {
                var info=new ProcessStartInfo{
                    FileName=exe,WorkingDirectory=job,UseShellExecute=false,CreateNoWindow=true,
                    Arguments=blender?"--background --factory-startup --disable-autoexec --offline-mode --threads 2 --python-exit-code 4 --python worker.py -- "+mode:
                        "-I -B worker.py"
                };
                IsolateEnvironment(info);
                info.EnvironmentVariables["QT_QPA_PLATFORM"]="offscreen";
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    int pressure=0;
                    deadline.CancelAfter(TimeSpan.FromSeconds(blender?180:100));
                    using(var guard=new Timer(unused=>{
                        var reading=mem.Read();
                        if(reading==null || reading.AvailableBytes>=1250UL*1048576)return;
                        Interlocked.Exchange(ref pressure,1);
                        try{deadline.Cancel();}catch(ObjectDisposedException){}
                    },null,900,700))
                    try
                    {
                        using(var child=new OwnedWorker(info,null,deadline.Token))
                        {
                            string line;
                            while((line=child.Output.ReadLine())!=null)
                            {
                                if(!line.StartsWith("stage ",StringComparison.Ordinal))continue;
                                var phase=line.Split(' ');
                                if(phase.Length!=3||!Regex.IsMatch(phase[1],@"\A(?:construct|reopen|validate|exchange|mesh|animate|render|check)\z"))continue;
                                if(progress!=null)progress(phase[1]);
                            }
                            deadline.Token.ThrowIfCancellationRequested();
                            if(!child.Succeeded(4000))throw new InvalidDataException("The geometry worker did not finish its validation.");
                        }
                    }
                    catch(Exception)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if(pressure!=0)throw new InvalidOperationException("Stopped to keep enough memory for Windows.");
                        if(deadline.IsCancellationRequested)throw new TimeoutException("The local engineering job reached its limit.");
                        throw;
                    }
                }
                cancel.ThrowIfCancellationRequested();
            }
            finally
            {
                // Only the embedded script just created in this new job.
                if(File.Exists(script))File.Delete(script);
            }
        }
        internal static StudioFile Make(string root,CadDesign design,string selectedStep,Action<string> progress,CancellationToken cancel)
        {
            design.Check();
            cancel.ThrowIfCancellationRequested();
            string exe=FindTool(FreeCad);
            string job=Workspace(root,"cad");
            string temporary=null;
            try
            {
                if(design.Kind=="step")
                {
                    if(string.IsNullOrEmpty(selectedStep)||!Regex.IsMatch(Path.GetExtension(selectedStep),@"\A\.(?:step|stp)\z",RegexOptions.IgnoreCase))
                        throw new InvalidDataException("Select a local STEP file.");
                    var original=CheckFile(selectedStep,8*1024*1024);
                    temporary=Path.Combine(job,"input.step");
                    using(var read=new FileStream(original,FileMode.Open,FileAccess.Read,FileShare.Read))
                    using(var copy=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        if(read.Length>8*1024*1024)throw new InvalidDataException("Oversized STEP.");
                        read.CopyTo(copy);
                    }
                }
                else if(selectedStep!=null)throw new InvalidDataException("Unexpected import.");
                var file=Path.Combine(job,"request.json");
                using(var stream=new StreamWriter(new FileStream(file,FileMode.CreateNew),Utf8))
                    stream.Write(design.Json);
                RunTool(job,exe,false,"model",progress,cancel);
                var proof=File.ReadAllText(CheckFile(Path.Combine(job,"verified.json"),2048),Utf8);
                var data=File.ReadAllText(CheckFile(Path.Combine(job,"assembly.json"),12*1024*1024),Utf8);
                var model=CadDocument.Parse(data,proof,design);
                var result=new StudioFile(job,design,model.Show(design),
                    Digest(CheckFile(Path.Combine(job,"RONIN.FCStd"),32*1024*1024)));
                result.Export("RONIN.FCStd");
                result.Export("RONIN.obj");
                if(design.Kind!="surface")result.Export("RONIN.step");
                cancel.ThrowIfCancellationRequested();
                return result;
            }
            finally
            {
                if(temporary!=null && File.Exists(temporary))File.Delete(temporary);
            }
        }
    }
}
