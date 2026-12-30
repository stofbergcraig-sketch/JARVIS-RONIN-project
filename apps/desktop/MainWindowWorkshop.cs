using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly MissionLane missions=new MissionLane();
        private readonly List<StudioFile> cadRevisions=new List<StudioFile>();
        private StudioFile design;
        private bool transmission;
        private void PresentDesign(CommandSource source,bool separate=false)
        {
            string subject=design.Design.Kind=="step" ? null : transmission ? "Porsche transmission" : design.Design.Title;
            ShowStudio(design.Scene,source,subject,separate && design.Scene.Parts.Count>1);
        }
        private Mission cadWork;
        private StudioFile VisibleDesign
        {
            get{return design!=null && studio!=null && !studio.IsDisposed && studio.Plan==design.Scene?design:null;}
        }
        private static string PhaseName(string code)
        {
            switch(code)
            {
                case "construct":return "Building the parts";
                case "reopen":return "Reopening the document";
                case "validate":return "Checking the solids";
                case "exchange":return "Checking the STEP export";
                case "mesh":return "Preparing the interactive view";
                case "animate":return "Animating the parts";
                case "render":return "Rendering the preview";
                case "check":return "Checking the assembled pose";
                default:return "Preparing the workshop";
            }
        }
        private void ShowJob(Mission job,int generation,string code)
        {
            var name=PhaseName(code);
            job.Step(name);
            if(closing || !IsHandleCreated)return;
            try
            {
                BeginInvoke(new Action(()=>{
                    if(!closing&&!hasTurn && job.Phase==MissionPhase.Working && generation==studioGeneration)
                        ShowState(job.Tool+" · "+name);
                }));
            }
            catch(InvalidOperationException){}
        }

        private static string JobFailure(Exception error)
        {
            if(error is FileNotFoundException)return "The verified local tool is missing. No new model was confirmed.";
            if(error is TimeoutException)return "The engineering job reached its time limit.";
            if(error is InvalidOperationException && error.Message.Contains("memory"))return "The workshop needs more free memory. Close another large application first.";
            if(error is UnauthorizedAccessException)return "The workshop couldn't open that local folder.";
            return "I couldn't verify this study. I've kept your previous model.";
        }
        private async void BuildDesign(CadDesign request,string file,bool edit,bool branded,CommandSource source,bool separate,bool animate=false)
        {
            if(cadWork!=null&&cadWork.Active){ShowState("A design is still building. Say “Cancel CAD” to stop it.");return;}
            var job=missions.Begin(request.Title,"FreeCAD");
            if(job==null){ShowState("The workshop queue is full.");return;}
            cadWork=job;
            int generation=++studioGeneration;
            var root=assistant.DataDirectory;
            if(studio!=null&&!studio.IsDisposed)studio.Action("stop");
            string label=branded?"I'm building a generic two-stage transmission. I don't have licensed Porsche geometry.":
                request.Kind=="surface"?"I'm preparing "+request.Title+" as a reference mesh in FreeCAD.":
                request.Catalogue!=null?"Building a faceted "+request.Title+" study in FreeCAD.":
                request.Kind=="step"?"I'll check the solids in your local STEP file.":"Preparing "+(edit?"a new revision of the ":"an editable study of the ")+request.Title.ToLowerInvariant()+".";
            if(!edit)ReportLocalReply(label,source,branded ? OpeningAudio.WorkshopLine : null,saveFullText:true);
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,request.Editable?"FreeCAD · local editable geometry":"FreeCAD · local geometry"));
            UpdateActions();
            try
            {
                var result=await missions.Run(job,()=>EngineeringWorker.Make(root,request,file,phase=>ShowJob(job,generation,phase),job.Token));
                job.Token.ThrowIfCancellationRequested();
                job.End(MissionPhase.Finished,"Verified · "+result.Scene.Parts.Count+" components");
                if(closing||IsDisposed)return;
                MissionCompleted(job);
                if(edit && design!=null){
                    cadRevisions.Add(design);
                    if(cadRevisions.Count>8)cadRevisions.RemoveAt(0);
                }
                else cadRevisions.Clear();
                design=result;
                BenchChanged();
                transmission=branded;
                var summary=(edit?"New revision":"Saved")+" · "+request.Title+" · "+result.Scene.Parts.Count+
                    (request.Kind=="surface" ? (result.Scene.Parts.Count==1?" mesh. This rotates as one piece.":" mesh groups.")+" FreeCAD and OBJ checked. "+request.Details+".":
                    " components. FreeCAD, STEP and OBJ checked. "+(request.Kind=="step"?"Original file unchanged.":"Illustrative dimensions. " + request.Details+"."))+
                    (animate?" Preparing the Blender animation.":" Say “Show the CAD files”, “Open this model in FreeCAD” or “Save the animation”.");
                Append(HermesTheme.AssistantName,summary,ink);
                if(studioGeneration==generation)
                {
                    PresentDesign(source,separate);
                    if(animate && VisibleDesign==result && !closing)SaveFilm(result,false);
                }
            }
            catch(OperationCanceledException)
            {
                job.End(MissionPhase.Cancelled,"Cancelled");
                if(!closing && !IsDisposed && generation==studioGeneration)ShowState("CAD stopped. No change to the previous model.");
            }
            catch(Exception error)
            {
                if(error is OutOfMemoryException)throw;
                string message=JobFailure(error);
                job.End(MissionPhase.Failed,message);
                if(!closing && !IsDisposed)Append(HermesTheme.AssistantName,message,ink);
            }
            finally
            {
                if(cadWork==job)cadWork=null;
                if(!closing&&!IsDisposed)UpdateActions();
            }
        }
        private bool ShowWorkshopOutput(string q)
        {
            // Only known job directories. A qualifier such as "in projects"
            // still belongs to the folder-scoped document browser.
            if(q=="open the cad folder" || Regex.IsMatch(q,@"^show (?:me )?(?:the |my )?(?:free[ .-]*)?c[ .-]*a[ .-]*d files$"))
            {
                if(design==null)ShowState("Make a design first.");
                else OpenStudioFolder(design.Folder);
                return true;
            }
            if(q=="open the animation folder" || q=="show the render folder" || q=="show my blender project" ||
                Regex.IsMatch(q,@"^show (?:me )?(?:the |my )?(?:blender|animation) files$"))
            {
                if(lastFilm==null)ShowState("Save a Blender project first.");
                else OpenStudioFolder(lastFilm.Folder);
                return true;
            }
            return false;
        }
        private bool WorkshopCommand(string text,string q,CommandSource source)
        {
            if(q=="open this model in freecad" || q=="open the model in freecad" || q=="edit this in freecad" ||
                q=="open this model in free cad" || q=="open this in freecad")
            {
                OpenEditor(text,source,false);
                return true;
            }
            if(q=="open this animation in blender" || q=="open the animation in blender" ||
                q=="edit this in blender" || q=="open this in blender")
            {
                OpenEditor(text,source,true);
                return true;
            }
            // “Make it in Blender” applies only to the catalogue model that
            // is still on screen. Never use an earlier project or attachment.
            if(exampleGeneration==studioGeneration && ShowingStudio && studio.Plan!=null &&
                studio.Plan.Kind=="assembly" && studio.Plan.Title==studioProduct &&
                (source==CommandSource.Desktop || source==CommandSource.Voice))
            {
                bool toBlender;
                if(WorkshopRequest.ExportExample(q,out toBlender))
                {
                    if(cadWork!=null && cadWork.Active || filmWork!=null && filmWork.Active)
                    {ShowState("Finish or cancel the current workshop job first.");return true;}
                    var demo=EngineeringModel.Demo.Make((exampleIsSurface?"Study of ":"")+studioProduct);
                    if(demo==null || demo.Title!=studioProduct || demo.IsSurface!=exampleIsSurface)return false;
                    Append("You",text,ink);
                    BuildDesign(CadDesign.Study(demo),null,false,false,source,WorkshopRequest.Separates(q),toBlender);
                    return true;
                }
            }
            if(FilmCommand(q,source))return true;
            if(q=="stop cad"||q=="cancel cad"||q=="cancel the cad job"||q=="cancel the model")
            {
                if(cadWork!=null && cadWork.Active){cadWork.Cancel();ShowState("Stopping FreeCAD");}
                else ShowState("No CAD job is running.");
                return true;
            }
            if(Regex.IsMatch(q,@"^(?:(?:go |take me )?back to|return to|reopen|bring back) (?:my |the )?(?:previous |last )?(?:workshop|model|design|cad model|assembly)$")||
                q=="show my last design" || q=="reopen the workshop" || q=="show the last cad model")
            {
                if(design==null)ShowState("No design in this session.");
                else {studioGeneration++;PresentDesign(source);}
                return true;
            }
            if(q=="undo cad" || q=="undo the edit" || q=="undo that change" || q=="undo the last cad change" ||
                q=="undo the last edit" || q=="undo that edit" || q=="undo that dimension")
            {
                if(VisibleDesign==null && q!="undo cad")return false;
                if(cadWork!=null && cadWork.Active) {ShowState("Finish or cancel the current edit first.");return true;}
                if(cadRevisions.Count==0){ShowState("No earlier CAD revision in this session.");return true;}
                design=cadRevisions[cadRevisions.Count-1];cadRevisions.RemoveAt(cadRevisions.Count-1);
                BenchChanged();
                studioGeneration++;PresentDesign(source);
                Append(HermesTheme.AssistantName,"Restored "+design.Design.Title+" · "+design.Design.Details+". Both files are intact.",ink);
                return true;
            }
            if(VisibleDesign!=null && Regex.IsMatch(q,@"^(?:what(?:'s| is| are)|show|read)(?: me)? (?:the |its )?(?:dimensions|parameters|measurements|sizes)$"))
            {
                ReportLocalReply(design.Design.Kind=="step"?"The STEP file contains solids, without the original parameters.":design.Design.Details+".",source);
                return true;
            }
            try
            {
                string suggestion=CadLanguage.CapturedSuggestion(text,source);
                if(suggestion!=null)
                {
                    Append("You",text,ink);
                    if(command.TextLength==0 && command.Enabled && command.Visible && suggestion.Length<=command.MaxLength)
                    {
                        command.Text=suggestion;
                        command.SelectionStart=suggestion.Length;
                        ReportLocalReply("I’m unsure of the CAD wording, sir. Check the draft and press Send to build it.",source);
                    }
                    else ReportLocalReply("Did you mean “"+suggestion+"”? I’ve left your draft alone. Nothing has been built.",source);
                    return true;
                }
                bool branded=transmission;
                var request=VisibleDesign==null ? null : CadLanguage.Edit(text,design.Design);
                bool edit=request!=null;
                bool animate=false;
                if(!edit)
                {
                    request=WorkshopRequest.Native(text,out branded,out animate);
                    if(request==null){animate=false;request=CadLanguage.Create(text,out branded);}
                }
                if(request==null)return false;
                if(edit && request.Json==design.Design.Json){ReportLocalReply("That value is already set.",source);return true;}
                string input=null;
                if(request.Kind=="step")
                {
                    var file=ActiveOrbFile;
                    if(file==null || string.IsNullOrEmpty(file.Path) || !Regex.IsMatch(file.Path,@"\.(?:step|stp)\z",RegexOptions.IgnoreCase))
                    {
                        ReportLocalReply("Attach a local STEP file and select it first.",source);return true;
                    }
                    input=file.Path;
                }
                Append("You",text,ink);
                bool separate=WorkshopRequest.Separates(q);
                if(animate && filmWork!=null && filmWork.Active){ShowState("A Blender export is already active.");return true;}
                BuildDesign(request,input,edit,branded,source,separate,animate);
                return true;
            }
            catch(InvalidDataException e){ReportLocalReply(e.Message,source);return true;}
        }
    }
}
