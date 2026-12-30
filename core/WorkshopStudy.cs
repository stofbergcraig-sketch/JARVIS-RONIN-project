using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace Hermes.Core
{
    // All geometry below is in the original, assembled, Z-up millimetre
    // coordinate system. Rendering, exploded views and units cannot change it.
    internal sealed class StudyPart
    {
        internal readonly string Id,Name,Finish;
        internal readonly Vector3[] Points;
        internal readonly int[] Indices;
        internal readonly Vector3 Shift,Low,High;
        internal Vector3 Size {get{return High-Low;}}
        internal Vector3 Mid {get{return (High+Low)*.5f;}}
        internal StudyPart(string id,string name,string finish,Vector3[] points,int[] indices,Vector3 shift)
        {
            Id=id; Name=name; Finish=finish; Points=points;Indices=indices;Shift=shift;
            Low=new Vector3(float.PositiveInfinity);High=new Vector3(float.NegativeInfinity);
            foreach(var i in indices){Low=Vector3.Min(Low,points[i]);High=Vector3.Max(High,points[i]);}
            if(!(Size.Length()>0) || Size.Length()>60000)throw new InvalidDataException("This model has no usable extent.");
        }
        public override string ToString(){return Name;}
    }

    internal sealed class WorkshopStudy
    {
        internal readonly StudyPart[] Parts;
        internal readonly CadDesign Design;
        internal readonly Vector3 Low,High;
        internal Vector3 Size {get{return High-Low;}}
        internal Vector3 Mid {get{return (High+Low)*.5f;}}
        internal readonly string Name,Stamp;
        internal readonly float ObjUnitMm;
        internal readonly bool Sketch;
        internal bool Parametric {get{return !Sketch && Design!=null && Design.Editable;}}
        internal readonly int Triangles;
        internal WorkshopStudy(string name,string stamp,CadDesign design,StudyPart[] parts,bool sketch=false,float objUnitMm=0)
        {
            Name=name;Stamp=stamp;Design=design;Parts=parts;Sketch=sketch;ObjUnitMm=objUnitMm;
            Low=new Vector3(float.PositiveInfinity);High=new Vector3(float.NegativeInfinity);
            foreach(var part in parts)
            {
                Low=Vector3.Min(Low,part.Low);High=Vector3.Max(High,part.High);
                Triangles+=part.Indices.Length/3;
            }
            if(parts.Length==0 || Triangles>300000 || !(Size.Length()>=.01f && Size.Length()<=60000))
                throw new InvalidDataException("Choose a smaller workshop model.");
        }
        internal static WorkshopStudy FromCad(CadDocument cad,CadDesign design,string fingerprint,CancellationToken stop)
        {
            var parts=new List<StudyPart>();
            foreach(var p in cad.parts)
            {
                stop.ThrowIfCancellationRequested();
                var points=new Vector3[p.vertices.Length/3];
                for(int i=0;i<points.Length;i++)
                {
                    Vector3 q=new Vector3((float)(p.origin[0]+p.vertices[i*3]),(float)(p.origin[1]+p.vertices[i*3+1]),(float)(p.origin[2]+p.vertices[i*3+2]));
                    if(!(q.LengthSquared()<=4e12f))throw new InvalidDataException("Unsupported coordinates.");
                    points[i]=q;
                }
                parts.Add(new StudyPart(p.id,p.name,p.finish,points,p.faces,
                    new Vector3((float)p.travel[0],(float)p.travel[1],(float)p.travel[2])));
            }
            return new WorkshopStudy(design.Title,fingerprint,design,parts.ToArray());
        }
        internal static string Length(float length,bool inches=false)
        {
            return (inches?length/25.4f:length).ToString(inches?"0.####":"0.###",CultureInfo.InvariantCulture);
        }
        internal static string Extent(Vector3 d,bool inches=false)
        {
            return Length(d.X,inches)+" × "+Length(d.Y,inches)+" × "+Length(d.Z,inches)+(inches?" in":" mm");
        }
        internal string Caption {get{return Name+"    ·    "+Parts.Length+" part"+(Parts.Length==1?"":"s")+"    ·    "+
            (Parametric?"Nominal ":"Mesh ≈ ")+Extent(WorkshopSchedule.Envelope(this));}}
    }

    internal sealed partial class EngineeringModel
    {
        internal WorkshopStudy Study(string name,float unitScale,bool preview=false)
        {
            // Preview the same Y-up normalised display coordinates as the full 3D scene.
            // Rotate to the study renderer’s Z-up axes without assigning physical units.
            Func<Vector3,Vector3> view=v=>new Vector3(v.X,-v.Z,v.Y);
            var pieces=new List<StudyPart>();
            foreach(var p in Parts)
            {
                var indices=new List<int>();var points=new List<Vector3>();var map=new Dictionary<int,int>();
                foreach(var f in p.Faces)foreach(int index in new[]{f.A,f.B,f.C})
                {
                    int local;
                    if(!map.TryGetValue(index,out local))
                    {
                        local=points.Count;map[index]=local;
                        points.Add(preview?view(Positions[index]):Original[index]*unitScale);
                    }
                    indices.Add(local);
                }
                pieces.Add(new StudyPart("obj"+(pieces.Count+1),p.Name,preview?FinishFor(p.Name):"aluminium",
                    points.ToArray(),indices.ToArray(),preview?view(p.Offset):p.Offset*Dimensions.Length()*unitScale));
            }
            if(preview)return new WorkshopStudy(name,"Catalogue preview",null,pieces.ToArray());
            return new WorkshopStudy(name,"Local OBJ · 1 file unit = "+WorkshopStudy.Length(unitScale)+" mm (selected at import) · Z up assumed",null,pieces.ToArray(),objUnitMm:unitScale);
        }
    }
}
