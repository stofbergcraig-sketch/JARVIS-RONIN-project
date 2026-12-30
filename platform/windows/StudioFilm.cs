using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using Hermes.Core;

namespace Hermes.Platform
{
    internal sealed class StudioFilm
    {
        internal readonly StudioFile Source;
        internal readonly string Folder, Native, Hero, NativeFingerprint;
        internal readonly Receipt Motion;
        internal sealed class Receipt
        {
            public string source {get;set;}
            public string version {get;set;}
            public string units {get;set;}
            public string mode {get;set;}
            public string callout {get;set;}
            public int count {get;set;}
            public string[] sections {get;set;}
            public int frames {get;set;}
            public int fps {get;set;}
            public double maxErrorMm {get;set;}
            public double minMargin {get;set;}
            public double calloutError {get;set;}
            public Dictionary<string,int> renders {get;set;}
        }
        private StudioFilm(string folder,StudioFile model,string mode)
        {
            Folder=folder;
            Source=model;
            Native=EngineeringWorker.CheckFile(Path.Combine(folder,"RONIN.blend"),64*1024*1024);
            var path=EngineeringWorker.CheckFile(Path.Combine(folder,"motion.json"),4096);
            Motion=new JavaScriptSerializer().Deserialize<Receipt>(File.ReadAllText(path));
            if(Motion==null || Motion.source!=model.Fingerprint || Motion.version!="5.3.1" ||
                Motion.units!="mm" || Motion.mode!=mode || Motion.count!=model.Scene.Parts.Count ||
                Motion.frames!=288 || Motion.fps!=24 || !model.Scene.Parts.Contains(Motion.callout) ||
                Motion.sections==null || (model.Design.Kind=="gearbox" ?
                    Motion.sections.Length!=2 || Motion.sections[0]!="front" || Motion.sections[1]!="lid" : Motion.sections.Length!=0) ||
                Motion.renders==null || Motion.renders.Count!=(mode=="author"?0:mode=="frame"?1:4))
                throw new InvalidDataException("Animation receipt mismatch.");
            ScenePlan.Finite(Motion.maxErrorMm,0,.001);
            ScenePlan.Finite(Motion.minMargin,.026,.5);
            ScenePlan.Finite(Motion.calloutError,0,.0001);
            foreach(var name in Motion.renders.Keys)
            {
                if(name!="hero" && name!="exploded" && name!="return" && name!="establish")throw new InvalidDataException("Unexpected still.");
                var image=EngineeringWorker.CheckFile(Path.Combine(folder,name+".png"),16*1024*1024);
                if(name=="hero")Hero=image;
            }
            if(mode!="author" && Hero==null)throw new InvalidDataException("No final frame.");
            NativeFingerprint=EngineeringWorker.Digest(Native);
        }

        internal static StudioFilm Save(string root,StudioFile model,string mode,Action<string> step,CancellationToken cancel)
        {
            if(mode!="author" && mode!="frame" && mode!="review")throw new InvalidDataException("Choose a project or a still.");
            if(model==null || (model.Scene.Parts.Count<=1 && model.Design.Kind!="surface"))throw new InvalidDataException("A separate part is needed.");
            cancel.ThrowIfCancellationRequested();
            string exe=EngineeringWorker.FindTool(EngineeringWorker.Blender);
            string folder=EngineeringWorker.Workspace(root,"film");
            string copy=Path.Combine(folder,"assembly.json");
            try
            {
                // No links to the original job. In particular never open supplied .blend files.
                using(var read=File.OpenRead(model.Export("assembly.json")))
                using(var output=new FileStream(copy,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    if(read.Length>12*1024*1024)throw new InvalidDataException("Oversized assembly.");
                    read.CopyTo(output);
                }
                if(EngineeringWorker.Digest(copy)!=model.Fingerprint)throw new InvalidDataException("Design changed on disk.");
                EngineeringWorker.RunTool(folder,exe,true,mode,step,cancel);
                cancel.ThrowIfCancellationRequested();
                return new StudioFilm(folder,model,mode);
            }
            finally {if(File.Exists(copy))File.Delete(copy);}
        }
    }
}
