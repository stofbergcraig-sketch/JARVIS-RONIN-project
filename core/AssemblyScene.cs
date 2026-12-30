using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal static float[] Coordinates(Vector3 v)
        {
            return new[]{v.X,v.Y,v.Z};
        }

        // Make the existing assembly painter use the very same triangles and
        // travel vectors as the active, validated FreeCAD study.
        internal static EngineeringModel Card(CadDocument.Part[] source, Dictionary<string,Vector3[]> points,Vector3[] travel)
        {
            int faces=source.Sum(p=>p.faces.Length/3);
            if(source.Length==0 || source.Length>24 || source.Sum(p=>points[p.id].Length)>MaxVertices || faces>MaxTriangles) return null;
            var vertices=new List<Vector3>();
            var parts=new List<Part>();
            foreach(var piece in source)
            {
                int start=vertices.Count;
                vertices.AddRange(points[piece.id]);
                var item=new Part(piece.name);
                var f=piece.faces;
                for(int k=0;k<f.Length;k+=3)
                    item.Faces.Add(new Triangle(start+f[k],start+f[k+1],start+f[k+2]));
                parts.Add(item);
            }
            var result=new EngineeringModel(vertices,parts,faces);
            for(int i=0;i<parts.Count;i++)parts[i].Offset=travel[i];
            return result;
        }

        internal ScenePlan Showcase(string title,string explanation,string source)
        {
            var records=new List<object>();
            var ids=new List<string>();
            var gold=new Regex("inner|bush|ring|ball|flange|cap|gear|coil|reflector|hub|nut",RegexOptions.IgnoreCase);
            var shell=new Regex("outer|case|barrel|body|shell|housing|surround|tyre|rim|frame|drum",RegexOptions.IgnoreCase);
            int cut=-1;
            for(int i=0;i<Parts.Length;i++)
            {
                var part=Parts[i];
                var faces=part.Faces.SelectMany(f=>new[]{f.A,f.B,f.C}).ToArray();
                var name=ScenePlan.Clean(part.Name,80);
                var id="p"+i.ToString(CultureInfo.InvariantCulture);
                bool cover=shell.IsMatch(name);
                if(cover && cut<0)cut=i;
                ids.Add(id);
                records.Add(new {id,name,faces,travel=Coordinates(part.Offset),cover,
                    finish=name=="Drawn body"?"lacquer":name=="Seam seal"?"graphite":
                        name=="Pull tab"||gold.IsMatch(name)?"brass":"titanium",detail=PartPurpose(name)});
            }
            var data=SceneAsset.Json("data",new {positions=Positions.SelectMany(Coordinates).ToArray(),parts=records,
                extent=Coordinates(Dimensions),units="mm",note="Illustrative geometry and finishes"});
            var image=new SceneAsset("elevation","image/png",Profile());
            var programme=new List<SceneBeat>{new SceneBeat("In assembly",explanation,5.6,53)};
            if(Parts.Length>1)
            {
                if(cut>=0)programme.Add(new SceneBeat("Through the casing",
                    "Only the outer parts turn transparent. The geometry inside stays in place.",5.4,36,0,true));
                programme.Add(new SceneBeat("Exploded view",
                    "Each part keeps its own shape. Drag the separation slider to check how the assembly fits together.",7,32,1));
                programme.Add(new SceneBeat(Parts[0].Name,PartPurpose(Parts[0].Name),5.8,24,.83,false,ids[0],9,1.03));
                programme.Add(new SceneBeat("Back in position","The components are back in their original positions.",5.2,61));
            }
            return new ScenePlan("assembly",title,source,"Illustration only · no load rating",ids,new[]{data,image},programme.ToArray())
                .Describe(Parts.Select((p,i)=>new StudioPart(ids[i],p.Name,PartPurpose(p.Name))));
        }

        private static string PartPurpose(string name)
        {
            switch(name.ToLowerInvariant())
            {
                case "inner race":return "The inner ring sits on the shaft. Its track guides the balls around the axis.";
                case "outer race":return "The outer ring locates the bearing in the housing and transfers load into it.";
                case "shaft":return "The shaft carries the rotating parts on a shared axis.";
                case "retaining nut":return "The nut keeps the stack from sliding off the shaft.";
                case "drawn body":return "The wall narrows at the neck. The curved base is formed from the same sheet as the wall.";
                case "seam seal":return "The thin sealing compound fills gaps where the end curls over the body. It is enlarged here for clarity.";
                case "rolled lid":return "The shaped rim holds the lid onto the body. The cutaway shows the curl at the joint.";
                case "pull tab":return "Lift the long end of the tab. The short end presses down on a scored area of the lid.";
                case "tab rivet":return "This is the pivot for the tab. It is drawn from the lid and shown separately for inspection.";
                case "tyre":return "The outer surface makes contact with the ground.";
                case "hub":return "The hub joins the wheel to its axis.";
                case "coil": case "voice coil":return "Current through the coil drives the moving assembly.";
            }
            if(Regex.IsMatch(name,@"^Ball [0-9]+$"))return "This rolling element carries load between the two rings.";
            return "Select another part to compare its position, or isolate this one for a closer look.";
        }

        // Orthographic card derived from the assembled geometry, never a stock image.
        private byte[] Profile()
        {
            using(var bitmap=new Bitmap(256,256))
            using(var output=new MemoryStream())
            using(var surface=Graphics.FromImage(bitmap))
            using(var tint=new SolidBrush(Color.FromArgb(255,222,180,105)))
            using(var rim=new Pen(tint,1))
            {
                surface.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var uv=Positions.Select(p=>new PointF(128+p.Z*220,128-p.Y*220)).ToArray();
                foreach(var part in Parts)
                {
                    foreach(var face in part.Faces)
                    {
                        var triangle=new[]{uv[face.A],uv[face.B],uv[face.C]};
                        surface.FillPolygon(tint,triangle);
                        surface.DrawPolygon(rim,triangle);
                    }
                }
                bitmap.Save(output,System.Drawing.Imaging.ImageFormat.Png);
                return output.ToArray();
            }
        }
    }
}
