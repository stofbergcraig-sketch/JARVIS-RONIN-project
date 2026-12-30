using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal static class StudyPack
    {
        private static void Sheet(string file,WorkshopStudy assembly,int item,CancellationToken stop)
        {
            var model=item<0?assembly:new WorkshopStudy(assembly.Parts[item].Name,assembly.Stamp,null,new[]{assembly.Parts[item]});
            var size=WorkshopSchedule.Envelope(assembly,item);
            bool gear=item>=0 && assembly.Parametric && assembly.Design.Kind=="gearbox" &&
                (size.X==40 || size.X==76);
            using(var drawing=new Bitmap(1960,1440,PixelFormat.Format24bppRgb))
            using(var g=Graphics.FromImage(drawing))
            using(var ink=new SolidBrush(Color.FromArgb(27,39,52)))
            using(var teal=new SolidBrush(Color.FromArgb(20,107,117)))
            using(var outline=new Pen(Color.FromArgb(159,181,193),2))
            using(var title=new Font("Segoe UI",34,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var sub=new Font("Segoe UI",25,FontStyle.Regular,GraphicsUnit.Pixel))
            using(var caption=new Font("Segoe UI",22,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var rule=new Pen(teal,2))
            using(var centre=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
            using(var end=new StringFormat{Alignment=StringAlignment.Far,LineAlignment=StringAlignment.Center})
            {
                g.Clear(Color.White);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                g.DrawString(item<0?"ASSEMBLY    /    "+model.Name:WorkshopSchedule.PartKey(item)+"    /    "+model.Name,title,ink,new RectangleF(60,29,1450,62));
                g.DrawString("R O N I N    /    WORKSHOP",caption,teal,new RectangleF(1440,24,454,54),end);
                string label=item<0?"ASSEMBLED   ·   "+model.Parts.Length+" PARTS":model.Parts[0].Finish.ToUpperInvariant()+" APPEARANCE";
                string basis=gear?"ROUND BLANK":assembly.Parametric?"NOMINAL ENVELOPE":"APPROXIMATE MESH BOUNDS";
                g.DrawString(label+"    /    "+basis+"    /    "+WorkshopStudy.Extent(size)+"    /    X × Y × Z",sub,teal,62,90);
                g.DrawLine(outline,60,149,1900,149);
                var view=new StudyFrame(740,396);
                for(int j=0;j<4;j++)
                {
                    stop.ThrowIfCancellationRequested();
                    float x=68+(j%2)*930,y=180+(j/2)*563;
                    bool front=j==0,side=j==1,plan=j==2;
                    string name=front?"FRONT    /    X Z":side?"RIGHT    /    Y Z":plan?"PLAN    /    X Y":item<0 && model.Parts.Length>1?"SEPARATED    /    REFERENCE":"ISOMETRIC    /    REFERENCE";
                    g.DrawString(name,caption,ink,x,y);
                    view.Render(model,j==3 ? (model.Design!=null&&model.Design.Kind=="bracket"?2.48f:.68f):side?(float)Math.PI/2:0,
                        j==3?.51f:plan?(float)Math.PI/2:0,1,j==3 && item<0?.55f:0,-1,-1,false,stop);
                    using(var image=view.Image(true))g.DrawImageUnscaled(image,(int)x+40,(int)y+47);
                    if(j==3)continue;
                    float across=side?size.Y:size.X,vertical=plan?size.Y:size.Z;
                    float cx=x+410,cy=y+245;
                    float l=cx-across*view.Scale/2,r=cx+across*view.Scale/2,t=cy-vertical*view.Scale/2,b=cy+vertical*view.Scale/2;
                    if(gear && plan)
                    {
                        outline.DashStyle=DashStyle.Dash;
                        g.DrawEllipse(outline,l,t,r-l,b-t);
                        outline.DashStyle=DashStyle.Solid;
                    }
                    g.DrawLine(rule,l,y+459,r,y+459);
                    g.DrawLine(rule,l,y+448,l,y+470);g.DrawLine(rule,r,y+448,r,y+470);
                    g.DrawString(WorkshopStudy.Length(across)+" mm",sub,teal,new RectangleF(cx-170,y+472,340,35),centre);
                    g.DrawLine(rule,x+792,t,x+792,b);
                    g.DrawLine(rule,x+780,t,x+804,t);g.DrawLine(rule,x+780,b,x+804,b);
                    var state=g.Save();g.TranslateTransform(x+831,cy);g.RotateTransform(-90);
                    g.DrawString(WorkshopStudy.Length(vertical)+" mm",sub,teal,new RectangleF(-170,-21,340,42),centre);g.Restore(state);
                }
                g.DrawLine(outline,60,1301,1900,1301);
                g.DrawString("REFERENCE DIMENSIONS ONLY    /    mm    /    VIEWS AT INDEPENDENT SCALES    /    DO NOT SCALE FROM IMAGE",caption,ink,60,1321);
                string details=item>=0?WorkshopSchedule.Method(assembly,model.Parts[0]):
                    assembly.Parametric?model.Design.Details:"Mesh estimates only. Check orientation, scale and dimensions against the source.";
                g.DrawString(details,sub,teal,new RectangleF(60,1364,1840,45));
                drawing.SetResolution(170,170);
                using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))drawing.Save(stream,ImageFormat.Png);
            }
        }
        private static void Text(string file,string text)
        {
            using(var s=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None),new UTF8Encoding(true)))s.Write(text);
        }
        internal static string Make(string profile,WorkshopStudy model,bool gif,int width,int count,bool exploded,CancellationToken token,Action<string> status,Action<int> rendered=null)
        {
            token.ThrowIfCancellationRequested();
            if(!gif && model.Design!=null && model.Design.Kind=="surface")
                throw new InvalidDataException("Reference meshes cannot supply cutting lists.");
            if(model.Sketch || model.Parts.Length>64 || model.Triangles>150000)
                throw new InvalidDataException("Use a built design with up to 64 parts and 150,000 triangles.");
            string output=EngineeringWorker.Workspace(profile,gif?"spin":"pack");
            using(var access=new LocalPaths(output,true))
            {
                if(gif)
                {
                    string pending=Path.Combine(output,"turntable.part");
                    try
                    {
                        using(var stream=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            StudyTurntable.Write(stream,model,width,count,exploded,token,x=>{
                                if(rendered!=null)rendered(x);
                                status("Frame "+x+" of "+count);
                            });
                        token.ThrowIfCancellationRequested();
                        using(var check=Image.FromFile(pending))
                            if(check.GetFrameCount(FrameDimension.Time)!=count || check.Width!=width || check.Height!=width*3/4)
                                throw new InvalidDataException("Incomplete turntable.");
                        token.ThrowIfCancellationRequested();
                        File.Move(pending,Path.Combine(output,"Turntable.gif"));
                    }
                    finally {if(File.Exists(pending))File.Delete(pending);}
                }
                else
                {
                    string marker=Path.Combine(output,"INCOMPLETE.txt");
                    Text(marker,"This build pack is incomplete. Do not use the drawings or cutting list. Export a new pack if the job stopped.");
                    status("Drawing the assembly");
                    Sheet(Path.Combine(output,"Assembly.png"),model,-1,token);
                    for(int i=0;i<model.Parts.Length;i++)
                    {
                        token.ThrowIfCancellationRequested();
                        status("Drawing "+(i+1)+" of "+model.Parts.Length);
                        Sheet(Path.Combine(output,WorkshopSchedule.PartKey(i)+".png"),model,i,token);
                    }
                    token.ThrowIfCancellationRequested();
                    Text(Path.Combine(output,"Cut list.csv"),WorkshopSchedule.Cuts(model));
                    token.ThrowIfCancellationRequested();
                    Text(Path.Combine(output,"Assembly.txt"),WorkshopSchedule.Instructions(model));
                    token.ThrowIfCancellationRequested();
                    File.Delete(marker);
                }
            }
            return output;
        }
    }
}
