using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private WorkshopStudy bench;
        private StudioFile benchFile;
        private Mission benchJob;
        private Action benchRefresh;
        private int exportFrames;
        private volatile int renderedFrames;
        private string lastPack,lastSpin;
        private Action findGap;
        private ToolSheet pendingGap;
        private Func<string,bool> adjustDesign;
        private static bool ModelPageKey(PersonalTool key)
        {
            return key==PersonalTool.Measure || key==PersonalTool.Pack || key==PersonalTool.Turntable || key==PersonalTool.Dimensions;
        }
        private void BenchChanged()
        {
            bench=null;benchFile=null;
            if(personal!=null && !personal.IsDisposed && !personal.Disposing && ModelPageKey(personal.Page))personal.ReloadTool();
        }
        private void StopModelTools()
        {
            if(benchJob!=null)benchJob.Cancel();
            bench=null;benchFile=null;
        }
        private void ModelRequest(string prompt,CommandSource source,ref bool handled)
        {
            string q=prompt.ToLowerInvariant();
            if(q=="cancel turntable" || q=="cancel build pack" || q=="cancel workshop export")
            {
                handled=true;
                if(benchJob!=null && benchJob.Active){benchJob.Cancel();if(benchRefresh!=null)benchRefresh();ShowState("Stopping export");}
                else ShowState("No Workshop export is running.");
                return;
            }
            if(q=="measure the gap" || q=="check clearance" || q=="measure clearance" || q=="measure the clearance")
            {
                handled=true;OpenPersonalTool(PersonalTool.Measure);
                if(findGap!=null)findGap();
                else if(bench==null && design!=null && personal!=null && personal.Page==PersonalTool.Measure)
                    pendingGap=personal.Current;
                return;
            }
            if(adjustDesign!=null && q.StartsWith("preview ",StringComparison.Ordinal) && adjustDesign(q)){handled=true;return;}
            if(Regex.IsMatch(q,@"^(?:make|create|export|save|show|open|prepare)(?: me)? (?:my |a |the |an )?(?:cad |workshop )?(?:build pack|cutting list|cut list|assembly instructions|assembly drawing|drawings and cut list)$"))
            {handled=true;OpenPersonalTool(PersonalTool.Pack);return;}
            if(Regex.IsMatch(q,@"^(?:make|create|export|save|show|open)(?: me)? (?:my |a |the |an )?(?:rotating |workshop |model |quick )?(?:turntable(?: gif| export)?|gif of (?:this|the model|my model)|spinning gif)$"))
            {handled=true;OpenPersonalTool(PersonalTool.Turntable);return;}
            if(q=="measure my model" || q=="open the measuring tool" || q=="measure distances")
            {handled=true;OpenPersonalTool(PersonalTool.Measure);return;}
        }
        private async void LoadBench(ToolSheet sheet,Func<CancellationToken,WorkshopStudy> loader,StudioFile file)
        {
            using(var job=new CancellationTokenSource())
            {
                Action stop=()=>job.Cancel();
                EventHandler closed=delegate {stop();};
                personalCancel+=stop;sheet.Disposed+=closed;
                sheet.Note("Reading local geometry…");
                try
                {
                    var model=await Task.Run(()=>loader(job.Token),job.Token);
                    if(sheet.IsDisposed || closing || job.IsCancellationRequested || personal==null || personal.Current!=sheet)return;
                    if(file!=null && file!=design)return;
                    bool measure=file!=null && pendingGap==sheet && personal.Page==PersonalTool.Measure;
                    bench=model;benchFile=file;
                    personal.ReloadTool();
                    if(measure && findGap!=null && bench==model)findGap();
                }
                catch(OperationCanceledException){sheet.Note("Stopped reading geometry.");}
                catch(Exception ex)
                {
                    if(ex is OutOfMemoryException)throw;
                    sheet.Note("I couldn’t verify that model. Choose a valid local OBJ or build another study.");
                }
                finally {personalCancel-=stop;sheet.Disposed-=closed;}
            }
        }
        private void ModelPage(PersonalTool key,ToolSheet sheet)
        {
            if(key==PersonalTool.Dimensions)
            {
                DimensionsPage(sheet,design!=null && design.Design.Editable?design:null);return;
            }
            if(benchFile!=null && benchFile!=design){benchFile=null;bench=null;}
            if(bench==null && design!=null)
            {
                var file=design;
                sheet.Disposed+=delegate {if(pendingGap==sheet)pendingGap=null;};
                sheet.Label("Checking the fingerprint and geometry for "+file.Design.Title+"…");
                sheet.HandleCreated+=delegate { sheet.BeginInvoke(new Action(()=>{if(!sheet.IsDisposed)LoadBench(sheet,file.Study,file);})); };
                if(sheet.IsHandleCreated)LoadBench(sheet,file.Study,file);
            }
            else if(bench==null)
            {
                sheet.Section("Start with a model");
                sheet.Label("Build a bracket, pulley or gearbox with CAD sliders. You can also import a STEP assembly in Workshop or inspect a local OBJ here.");
                sheet.Line(sheet.Button("Open CAD sliders",()=>OpenPersonalTool(PersonalTool.Dimensions)));
            }
            else
            {
                var model=bench;
                sheet.Section(model.Caption);
                if(model.Design!=null && model.Design.Kind=="surface")
                    sheet.Label("Reference mesh only. Dimensions describe the illustration at its imported scale.");
                var canvas=sheet.Add(new StudyCanvas());
                canvas.Model(model,true);
                if(key==PersonalTool.Measure)MeasurePage(sheet,canvas,model);
                else ExportPage(sheet,canvas,model,key==PersonalTool.Turntable);
            }
            sheet.Section("Model source");
            float[] scales={1f,10f,25.4f,1000f};
            string[] names={"millimetres","centimetres","inches","metres"};
            int imported=bench==null?-1:Array.IndexOf(scales,bench.ObjUnitMm);
            if(imported>=0)sheet.Label("Current OBJ in "+names[imported]+"    ·    1 file unit = "+WorkshopStudy.Length(bench.ObjUnitMm)+" mm. Reopen the file to change scale.");
            var units=sheet.Choice("Next OBJ import units",names.Select(name=>"Next OBJ import in "+name).ToArray());
            if(imported>=0)units.SelectedIndex=imported;
            var cad=sheet.Button("Use latest FreeCAD model",()=>{bench=null;benchFile=null;personal.ReloadTool();});
            cad.Enabled=design!=null;
            sheet.Line(sheet.Button("Choose OBJ…",()=>{
                using(var picker=new OpenFileDialog{Title="Inspect one local mesh",Filter="Wavefront mesh|*.obj",CheckFileExists=true})
                {
                    if(picker.ShowDialog(personal)!=DialogResult.OK)return;
                    string path=picker.FileName;float scale=scales[units.SelectedIndex];
                    LoadBench(sheet,token=>{
                        using(var pin=new LocalPaths(path,false))return EngineeringModel.ReadObj(pin.Pathname,token)
                            .Study(Path.GetFileNameWithoutExtension(path),scale);
                    },null);
                }
            }),cad);
        }
        private void ExportPage(ToolSheet p,StudyCanvas canvas,WorkshopStudy model,bool gif)
        {
            ComboBox size=null;
            CheckBox exploded=null;
            Button preview=null;
            int[] counts={36,60,72};
            if(!gif && model.Design!=null && model.Design.Kind=="surface")
            {
                p.Label("A mesh can be rotated and inspected. A cutting list needs a solid study with known dimensions.");
                p.Line(p.Button("Open CAD sliders",()=>OpenPersonalTool(PersonalTool.Dimensions)));
                return;
            }
            bool canSeparate=model.Parts.Length>1 && model.Parts.Any(i=>i.Shift.LengthSquared()>0);
            if(gif)
            {
                canvas.Height=219;
                size=p.Choice("Animation detail","Quick    ·    480 × 360    ·    36 frames","Smooth    ·    640 × 480    ·    60 frames","Large    ·    960 × 720    ·    72 frames");
                size.SelectedIndexChanged+=delegate {canvas.Turntable(counts[size.SelectedIndex]);};
                size.SelectedIndex=1;
                exploded=p.Check("Separate the parts for the rotation",false);
                if(!canSeparate){exploded.Visible=false;p.Label("This model has no movable parts. It will rotate as one piece.");}
                exploded.CheckedChanged+=delegate {canvas.Separate(exploded.Checked?StudyTurntable.Exploded:0);};
                preview=p.Button("Preview turn",canvas.Preview);
                canvas.PreviewChanged=()=>{
                    preview.AccessibleName=preview.Text=canvas.Playing?"Stop preview":
                        DesktopButton.SurfaceMotionEnabled?"Preview turn":"Turn 90°";
                };
                canvas.PreviewChanged();
                p.Label("One silent 4.8-second loop. Drag to inspect. The GIF uses the original angle and saves to Studio.");
            }
            else
            {
                canvas.Separate(.55f);canvas.Height=221;
                p.Label("Assembly drawing, "+model.Parts.Length+" part drawings, CSV cutting list and assembly notes. Each pack has its own Studio folder.");
                p.Label("For design review. Blank sizes exclude machining and cutting allowances. Check material and fit before use.");
            }
            Action start=delegate {
                if(benchJob!=null && benchJob.Active){p.Note("A Workshop export is already in progress.");return;}
                canvas.StopPreview();
                if(!p.Confirm(gif?"Render a new local GIF? This uses the processor briefly. The original model stays intact.":"Write a new pack with "+(model.Parts.Length+3)+" files? No existing work will be replaced."))return;
                int option=gif?size.SelectedIndex:0;
                MakeBenchExport(model,gif,new[]{480,640,960}[option],counts[option],gif && exploded.Checked);
            };
            var generate=p.Button(gif?"Create GIF":"Create build pack",start);
            var open=p.Button("Open last export",()=>{string path=gif?lastSpin:lastPack;if(path!=null)OpenStudioFolder(path);});
            var abort=p.Button("Cancel export",()=>{
                if(benchJob!=null)benchJob.Cancel();
                if(benchRefresh!=null)benchRefresh();
            });
            if(gif)p.Line(preview,generate,abort,open);else p.Line(generate,abort,open);
            // The page observes only the current job. No timer runs when idle,
            // and a slow UI never accumulates a queue of frame notifications.
            var poll=new System.Windows.Forms.Timer{Interval=48};
            float shown=0;
            Action update=()=>{
                bool active=benchJob!=null && benchJob.Active;
                bool stopping=active && benchJob.Phase==MissionPhase.Stopping;
                generate.Enabled=!active;abort.Enabled=active && !stopping;
                open.Enabled=(gif?lastSpin:lastPack)!=null;
                if(gif)
                {
                    size.Enabled=preview.Enabled=!active;
                    exploded.Enabled=canSeparate && !active;
                }
                poll.Enabled=active;
                if(!active){shown=0;canvas.ExportProgress(-1);return;}
                p.Note(benchJob.Name+"    ·    "+benchJob.Status);
                if(exportFrames==0)return;
                float done=(float)renderedFrames/exportFrames;
                shown=stopping || !DesktopButton.SurfaceMotionEnabled || done-shown<.002f ? done:shown+(done-shown)*.65f;
                canvas.ExportProgress(shown);
            };
            poll.Tick+=delegate {update();};
            p.Disposed+=delegate {poll.Dispose();if(benchRefresh==update)benchRefresh=null;};
            benchRefresh=update;update();
        }
        private async void MakeBenchExport(WorkshopStudy model,bool gif,int width,int frames,bool exploded)
        {
            if(benchJob!=null && benchJob.Active)return;
            var job=missions.Begin(gif?"Turntable":"Build pack","Workshop");
            if(job==null){ShowState("The Workshop queue is full.");return;}
            benchJob=job;exportFrames=gif?frames:0;renderedFrames=0;
            if(benchRefresh!=null)benchRefresh();
            Action cancel=job.Cancel;
            personalCancel+=cancel;
            string result;
            try
            {
                string root=assistant.DataDirectory;
                var folder=await missions.Run(job,()=>StudyPack.Make(root,model,gif,width,frames,exploded,job.Token,job.Step,
                    n=>renderedFrames=n));
                if(gif)lastSpin=folder;else lastPack=folder;
                job.End(MissionPhase.Finished,"Saved in Studio");
                result=(gif?"GIF":"Build pack")+" saved. Choose Open last export to view it.";
            }
            catch(OperationCanceledException)
            {
                job.End(MissionPhase.Cancelled,"Stopped");result="Export stopped. Your source is unchanged.";
            }
            catch(Exception ex)
            {
                if(ex is OutOfMemoryException)throw;
                job.End(MissionPhase.Failed,"Could not export");
                result="Couldn’t export the model. Check the space on your drive or try a smaller model.";
            }
            finally
            {
                personalCancel-=cancel;
                if(benchJob==job){benchJob=null;if(!closing && benchRefresh!=null)benchRefresh();}
            }
            if(closing || IsDisposed)return;
            MissionCompleted(job);ShowState(result);
            if(personal!=null && !personal.IsDisposed &&
                (personal.Page==PersonalTool.Turntable || personal.Page==PersonalTool.Pack))
                personal.Current.Note(job.Phase==MissionPhase.Finished && personal.Page!=(gif?PersonalTool.Turntable:PersonalTool.Pack)
                    ?job.Name+" saved in Studio.":result);
        }
    }
}
