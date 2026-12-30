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
        private void MeasurePage(ToolSheet p,StudyCanvas canvas,WorkshopStudy model)
        {
            canvas.Height=236;
            var units=p.Choice("Measurement units","Millimetres","Inches");
            const string keys="Shift + arrows move the crosshair. Add Ctrl for fine steps. Enter picks a point.";
            canvas.AccessibleDescription+=" "+keys;
            canvas.PickHint=p.Note;
            p.Label("Click two surfaces. Drag or use arrows to orbit. Scroll to zoom. "+keys);
            var first=p.Choice("First part",model.Parts.Select((s,i)=>WorkshopSchedule.PartKey(i)+"    "+s.Name).ToArray());
            var second=p.Choice("Second part",model.Parts.Select((s,i)=>WorkshopSchedule.PartKey(i)+"    "+s.Name).ToArray());
            if(model.Parts.Length>1)second.SelectedIndex=1;
            var result=p.Readout("Distance result",65);
            Vector3? a=null,b=null;
            bool surfaces=false,selecting=false;
            CancellationTokenSource current=null;
            Action cancel=()=>{
                if(current==null)return;
                var running=current;current=null;running.Cancel();
                if(!p.IsDisposed)p.Note("Gap check stopped.");
            };
            Action report=delegate {
                if(!b.HasValue)canvas.Mark(a,b,null);
                if(!a.HasValue)
                {
                    result.Text=model.Parts.Length==1?"Select two points on this solid.":"Select two surface points or check the gap between two parts.";
                    if(current==null)p.Note("Measurements use the assembled mesh. Curved surfaces are approximate.");
                    return;
                }
                bool inches=units.SelectedIndex==1;
                if(!b.HasValue)
                {
                    result.Text="First point    ·    "+WorkshopStudy.Extent(a.Value,inches)+"   (X, Y, Z)";
                    p.Note("Select a second surface point. You can rotate the model first.");
                    return;
                }
                var delta=b.Value-a.Value;
                string value=WorkshopStudy.Length(delta.Length(),inches);
                if(value=="0" && delta.LengthSquared()>0)value=inches?"<0.0001":"<0.001";
                value+=inches?" in":" mm";
                canvas.Mark(a,b,value);
                result.Text=(surfaces?"Closest mesh surfaces":"Point to point")+"    ·    "+value+Environment.NewLine+
                    "Δ X, Y, Z    ·    "+WorkshopStudy.Extent(delta,inches);
                p.Note(surfaces && delta.Length()<.001f?"The mesh surfaces are very close or intersect. Check the source geometry for interference.":
                    "Approximate mesh measurement. Confirm against the source before manufacturing.");
            };
            units.SelectedIndexChanged+=delegate {report();};
            Action clear=()=>{cancel();a=b=null;surfaces=false;report();};
            Action selection=()=>{
                canvas.SelectParts(first.SelectedIndex,second.SelectedIndex);
                if(!selecting)clear();
            };
            first.SelectedIndexChanged+=delegate {selection();};second.SelectedIndexChanged+=delegate {selection();};
            canvas.Pick=(v,index)=>{
                cancel();surfaces=false;selecting=true;
                if(!a.HasValue || b.HasValue){a=v;b=null;first.SelectedIndex=index;}
                else {b=v;second.SelectedIndex=index;}
                selecting=false;report();
            };
            findGap=async ()=>{
                if(first.SelectedIndex<0 || second.SelectedIndex<0 || first.SelectedIndex==second.SelectedIndex)
                {p.Note("Choose two different parts. On one solid, pick two surface points with Enter or a click.");return;}
                clear();
                var token=new CancellationTokenSource();current=token;
                var left=model.Parts[first.SelectedIndex];var right=model.Parts[second.SelectedIndex];
                p.Note("Comparing the assembled surfaces…");
                try
                {
                    var gap=await Task.Run(()=>new MeshClearance(left,right,token.Token),token.Token);
                    if(current==token && !token.IsCancellationRequested && !p.IsDisposed)
                    {a=gap.First;b=gap.Second;surfaces=true;report();}
                }
                catch(OperationCanceledException){if(current==token)p.Note("Gap check stopped.");}
                catch(Exception){if(current==token)p.Note("Couldn’t compare these surfaces.");}
                finally {if(current==token)current=null;token.Dispose();}
            };
            personalCancel+=cancel;
            p.Disposed+=delegate {cancel();personalCancel-=cancel;findGap=null;};
            p.Line(p.Button("Measure gap",findGap),p.Button("Clear points",clear),p.Button("Front",()=>canvas.Aim(0,0)),
                p.Button("Top",()=>canvas.Aim(0,(float)Math.PI/2)),p.Button("Side",()=>canvas.Aim((float)Math.PI/2,0)),
                p.Button("Reset view",canvas.ResetView));
            selection();
        }

        private void DimensionsPage(ToolSheet p,StudioFile active)
        {
            bool updating=false;
            var kind=p.Choice("Design template",WorkshopPack.Kinds.Select(k=>CadDesign.Make(k).Title).ToArray());
            if(active!=null)kind.SelectedIndex=Array.IndexOf(WorkshopPack.Kinds,active.Design.Kind);
            var canvas=p.Add(new StudyCanvas());canvas.Height=208;
            var parameter=p.Choice("Parameter");
            var display=p.Section("Dimension");
            var slide=p.Add(new TrackBar{Dock=DockStyle.Top,AutoSize=false,Height=38,TickStyle=TickStyle.None,
                AccessibleName="Live dimension",Minimum=0,Maximum=1000,SmallChange=1,LargeChange=20});
            var edit=p.Field("Exact value","",10);
            var note=p.Label("");
            var detail=p.Label("");
            CadDesign pending=null;
            string field="";
            Func<decimal[]> limits=()=>StudySketch.Limits(field,pending);
            Button build=null;
            Action<bool> preview=resetView=>{
                try
                {
                    var sketch=StudySketch.Make(pending);
                    canvas.Model(sketch,resetView);
                    build.Enabled=true;detail.Text=pending.Details;
                    note.Text=pending.Kind=="gearbox"?"Cutaway sketch. Tooth profiles and housing details are simplified.":
                        "Shape preview. Hole and edge details are checked in the FreeCAD build.";
                    p.Note("Preview only. Build to create a separate, verified design.");
                }
                catch(InvalidDataException e){build.Enabled=false;detail.Text="Showing the last valid shape.";p.Note(e.Message);}
            };
            Action sync=()=>{
                updating=true;
                decimal n=pending.Dimensions[field];var range=limits();
                slide.Maximum=field=="Bolts"?1:(int)((range[1]-range[0])*10);
                slide.LargeChange=Math.Max(1,slide.Maximum/12);
                slide.Value=field=="Bolts"?(n==2?0:1):(int)Decimal.Round((n-range[0])*10);
                edit.Text=n.ToString("0.###",CultureInfo.InvariantCulture);
                display.Text=CadDesign.Display(field)+"    ·    "+edit.Text+(field=="Bolts"?" bolts":" mm")+"    /    "+range[0]+" to "+range[1];
                updating=false;
            };
            Action reset=()=>{
                updating=true;
                string template=WorkshopPack.Kinds[kind.SelectedIndex];
                pending=active!=null && active.Design.Kind==template?active.Design:CadDesign.Make(template);
                parameter.Items.Clear();parameter.Items.AddRange(pending.Dimensions.Keys.Select(k=>CadDesign.Display(k)).Cast<object>().ToArray());
                parameter.SelectedIndex=0;field=pending.Dimensions.Keys.First();
                sync();preview(true);
            };
            Action<decimal> set=n=>{
                var range=limits();
                if(n<range[0] || n>range[1] || n!=decimal.Round(n,3) || field=="Bolts" && n!=2 && n!=4)
                {build.Enabled=false;p.Note("Enter a value inside the range. Use 2 or 4 bolts and up to three decimals for lengths.");return;}
                pending=pending.With(field,n);sync();preview(false);
            };
            Action apply=()=>{
                decimal value;
                if(!decimal.TryParse(edit.Text.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value))
                {build.Enabled=false;p.Note(field=="Bolts"?"Enter 2 or 4 bolts.":"Enter a dimension in millimetres.");return;}
                set(value);
            };
            kind.SelectedIndexChanged+=delegate {if(!updating)reset();};
            parameter.SelectedIndexChanged+=delegate {
                if(updating || parameter.SelectedIndex<0)return;
                field=pending.Dimensions.Keys.ElementAt(parameter.SelectedIndex);sync();preview(false);
            };
            slide.ValueChanged+=delegate {
                if(!updating)set(field=="Bolts"?2m+2*slide.Value:limits()[0]+slide.Value/10m);
            };
            edit.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;apply();}};
            edit.TextChanged+=delegate {
                if(updating)return;
                build.Enabled=false;
                p.Note("Press Enter or choose Apply value to update the preview before building.");
            };
            adjustDesign=text=>{
                var m=Regex.Match(text,@"^preview (?:the )?([a-z ]+?) (?:at |to )?(\d+(?:\.\d+)?)\s*([a-z]*)$");
                if(!m.Success)return false;
                var key=pending.Dimensions.Keys.FirstOrDefault(k=>CadDesign.Display(k)==m.Groups[1].Value || k.ToLowerInvariant()==m.Groups[1].Value);
                decimal value;
                if(key==null || !Decimal.TryParse(m.Groups[2].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value))
                {build.Enabled=false;p.Note("Choose a parameter from this design.");return true;}
                string unit=m.Groups[3].Value;
                if(unit!="" && !Regex.IsMatch(unit,key=="Bolts"?"^bolts?$":"^(mm|millimetres?|millimeters?)$"))
                {build.Enabled=false;p.Note(key=="Bolts"?"Use 2 or 4 bolts.":"Use millimetres for this dimension.");return true;}
                parameter.SelectedIndex=pending.Dimensions.Keys.ToList().IndexOf(key);set(value);return true;
            };
            p.Disposed+=delegate {adjustDesign=null;};
            build=p.Button("Build in FreeCAD",()=>{
                if(!build.Enabled)return;
                if(cadWork!=null && cadWork.Active){p.Note("A FreeCAD job is in progress.");return;}
                if(active!=null && active.Design.Json==pending.Json){p.Note("Already built. Adjust a parameter or choose another template.");return;}
                if(!p.Confirm("Build "+pending.Title+" in a fresh Studio folder? This briefly uses CPU and memory. The previous files stay intact."))return;
                p.Note("Building a new model. Track it in Mission control.");
                BuildDesign(pending,null,design!=null,false,CommandSource.Desktop,false);
            });
            p.Line(p.Button("Apply value",apply),p.Button("Reset preview",reset),build);
            reset();
        }
    }
}
