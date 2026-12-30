using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private StudioFilm lastFilm;
        private Mission filmWork;
        private bool preparingEditor;

        private async void OpenEditor(string text,CommandSource source,bool blender)
        {
            string name=blender?"Blender":"FreeCAD";
            var request=new CommandRequest(Guid.NewGuid(),source,CommandScope.LocalSystem,text,System.Globalization.CultureInfo.CurrentCulture);
            var proposal=new ToolProposal(request.Id,LocalTools.Id(Capability.App),
                new System.Collections.Generic.Dictionary<string,object>{{"alias",name.ToLowerInvariant()}});
            if(!LocalPolicy.Evaluate(request,proposal,LocalTools.Find(proposal.ToolId),false).Allowed)return;
            var model=VisibleDesign;
            var animation=blender?lastFilm:null;
            if(model==null)
            {
                ReportLocalReply("First open a verified CAD study. Try “Show off a wall bracket”.",source);
                return;
            }
            if(blender && (animation==null || animation.Source!=model))
            {
                ReportLocalReply("Say “Save the animation” for this revision first.",source);
                return;
            }
            if(preparingEditor || cadWork!=null && cadWork.Active || filmWork!=null && filmWork.Active)
            {ShowState("Wait for the current workshop job to finish.");return;}
            if(!SanityCheck.Confirm(this,"Open copy","Launch the verified "+name+" editor with a separate local copy of "+
                model.Design.Title+". Edits in "+name+" stay in that copy. The editor uses additional memory and remains open until you close it.",
                "Cancel to continue in the interactive preview.") || closing || VisibleDesign!=model)
            {if(!closing)ShowState("No editor opened.");return;}
            if(VoicePolicy.Isolated){ShowState("Editor launch disabled in isolated review.");return;}
            preparingEditor=true;
            try
            {
                var root=assistant.DataDirectory;
                ShowState("Checking "+name+" and the saved project…");
                var info=await System.Threading.Tasks.Task.Run(()=>EngineeringWorker.EditorCopy(root,model,animation));
                if(closing || IsDisposed || VisibleDesign!=model || blender && animation!=lastFilm)return;
                string copy=Path.Combine(info.WorkingDirectory,blender?"RONIN.blend":"RONIN.FCStd");
                using(var editor=new LocalPaths(info.FileName,false))
                using(var document=new LocalPaths(copy,false))
                {
                    if(EngineeringWorker.Digest(copy)!=(blender?animation.NativeFingerprint:model.NativeFingerprint))
                        throw new InvalidDataException();
                    using(var process=Process.Start(info))
                        ShowState(process==null ? "Windows could not open "+name+"." : "Opening a copy in "+name+"…");
                }
            }
            catch(Exception e)
            {
                if(e is OutOfMemoryException)throw;
                if(!closing && !IsDisposed)ShowState("I couldn’t verify or open the "+name+" copy. The original is unchanged.");
            }
            finally{preparingEditor=false;}
        }

        private void OpenStudioFolder(string path)
        {
            try
            {
                EngineeringWorker.CheckRoot(path);
                if(!Directory.Exists(path))throw new DirectoryNotFoundException();
                if(!VoicePolicy.Isolated)
                    Process.Start(new ProcessStartInfo{
                        FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                        Arguments="\""+path+"\"",UseShellExecute=false});
            }
            catch(Exception e){if(e is OutOfMemoryException)throw;ShowState("The local studio folder isn't available.");}
        }

        private bool FilmCommand(string q,CommandSource source)
        {
            if(q=="stop blender" || q=="stop the render" || q=="cancel the render" ||
                q=="cancel the animation export" || q=="cancel blender")
            {
                if(filmWork!=null && filmWork.Active){filmWork.Cancel();ShowState("Stopping Blender");}
                else ShowState("No animation export is running.");
                return true;
            }
            bool save=Regex.IsMatch(q,@"^(?:export|save|make|create) (?:as |to |in )?(?:(?:my|the|this|a|an) )?(?:blender (?:animation|project|file)|animation|(?:it |this |(?:the |this )?(?:model|assembly) )?(?:to |in |as )?blender)$");
            bool still=Regex.IsMatch(q,@"^(?:render|create|make|save) (?:my |the |this |a |an )?(?:blender )?(?:hero (?:shot|image|frame)|high quality still|high resolution still|studio still|blender still)$");
            if(!save && !still)return false;
            if(VisibleDesign==null || (design.Scene.Parts.Count<2 && design.Design.Kind!="surface"))
            {
                ReportLocalReply("First open an editable assembly with more than one part. Try “Show off a wall bracket”.",source);
                return true;
            }
            if(filmWork!=null && filmWork.Active){ShowState("An export is active. Say “Cancel Blender” to stop it.");return true;}
            if(cadWork!=null && cadWork.Active){ShowState("Wait for the current revision or cancel the edit first.");return true;}
            var snapshot=design;
            if(still && (!SanityCheck.Confirm(this,"Render still",
                "Blender will use two processor threads for up to three minutes. This saves a new 1080p PNG and project for the "+design.Design.Title.ToLowerInvariant()+".",
                "Cancel to keep the interactive preview. You can also export just the animation.") || VisibleDesign!=snapshot))
            {ShowState("No render started.");return true;}
            SaveFilm(snapshot,still);
            return true;
        }

        private async void SaveFilm(StudioFile model,bool render)
        {
            if(closing || IsDisposed)return;
            var job=missions.Begin(model.Design.Title+(render?" · still":" · animation"),"Blender");
            if(job==null){ShowState("The workshop queue is full.");return;}
            filmWork=job;
            var root=assistant.DataDirectory;
            var generation=studioGeneration;
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Blender · local animation"));
            ShowState(render?"Rendering a still · preview remains available":"Saving the animation");
            UpdateActions();
            try
            {
                var result=await missions.Run(job,()=>StudioFilm.Save(root,model,render?"frame":"author",
                    phase=>ShowJob(job,generation,phase),job.Token));
                job.Token.ThrowIfCancellationRequested();
                job.End(MissionPhase.Finished,"Verified · 288 frames");
                if(closing||IsDisposed)return;
                MissionCompleted(job);
                lastFilm=result;
                string message=model.Design.Title+" · 12 seconds at 24 fps · verified in Blender."+
                    (render?" Saved the full-size still.":"")+" Say “Show the Blender files” or “Open this animation in Blender”.";
                Append(HermesTheme.AssistantName,message,ink);
                if(!hasTurn && generation==studioGeneration)ShowState("Saved · "+model.Design.Title);
            }
            catch(OperationCanceledException)
            {
                job.End(MissionPhase.Cancelled,"Cancelled");
                if(!closing&&!IsDisposed && generation==studioGeneration)ShowState("Blender stopped. The CAD files are intact.");
            }
            catch(Exception ex)
            {
                if(ex is OutOfMemoryException)throw;
                string message=ex is InvalidDataException ? "I couldn't verify the Blender export. The original design is intact." : JobFailure(ex);
                job.End(MissionPhase.Failed,message);
                if(!closing&&!IsDisposed)Append(HermesTheme.AssistantName,message,ink);
            }
            finally
            {
                if(filmWork==job)filmWork=null;
                if(!closing&&!IsDisposed)UpdateActions();
            }
        }
    }
}
