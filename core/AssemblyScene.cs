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

        private static readonly Regex Casing=new Regex(@"(?i)\b(?:outer|case|barrel|body|shell|housing|cover|surround|tyre|rim|frame|drum|skin|roof|glazing|bonnet|door|cowling|casing|nacelle|shroud|windows|liner|fairing|grille|wheel arches|bumper|sill|boot lid|bypass duct|exhaust nozzle|manifold)\b");
        private static readonly Regex DarkParts=new Regex(@"(?i)\b(?:skin seal|seam seal|left button|right button|glide pads|switches|centre spine|sensor chip|function keys|modifier keys|base plate|home row|switch plate|lower shell|tyre|rubber|pleat|belt|brush|insulator|windscreen|window|windows|glazing|cockpit glass|grille|bezel|screen|pillar|guard|baffle|crankcase|mount|contact pad|panel gap|exhaust nozzle|fan disk|cam cover|rocker covers|terminal block|fan shroud|battery pack|exhaust pipe)\b");
        private static readonly Regex AccentParts=new Regex(@"(?i)\b(?:circuit board|logic board|sensor board|scroll wheel|pull tab|hub|inner race|bush|ball|flange|cap|gear|coil|reflector|nut|spark plug|winglet|core|rotor|guide vanes|stator|drive|nozzle|main shaft|charging module|shaft|pinion|injector|spokes|fuel nozzles|fuel manifold|splitter|inlet lip|spark plugs|sprocket bolts|pulley bolts|escape key|enter key|space bar|arrow keys|switch plunger|wheel spindle|cover ribs|cam sprocket|contacts|hinge|conductor|flywheel|gearbox|heat sink)\b");
        private static readonly Regex WarmParts=new Regex(@"(?i)\b(?:connecting rods?|rod|winding|combustor|burner|brake disc|tail lamp|wire|timing pulley|fuel rail|turbine|exhaust runners|exhaust collector|terminals?)\b");
        private static string FinishFor(string name)
        {
            if(DarkParts.IsMatch(name))return "graphite";
            if(WarmParts.IsMatch(name))return "copper";
            if(AccentParts.IsMatch(name))return "brass";
            return Casing.IsMatch(name)?"aluminium":"titanium";
        }

        internal ScenePlan Showcase(string title,string explanation,string source,bool surfaceModel=false)
        {
            var records=new List<object>();
            var descriptions=new string[Parts.Length];
            var ids=new List<string>();
            int cut=-1;
            for(int i=0;i<Parts.Length;i++)
            {
                var part=Parts[i];
                var faces=part.Faces.SelectMany(f=>new[]{f.A,f.B,f.C}).ToArray();
                var name=ScenePlan.Clean(part.Name,80);
                var id="p"+i.ToString(CultureInfo.InvariantCulture);
                bool cover=Casing.IsMatch(name);
                if(cover && cut<0)cut=i;
                ids.Add(id);
                descriptions[i]=DescribePiece(i,title,surfaceModel);
                records.Add(new {id,name,faces,travel=Coordinates(part.Offset),cover,
                    finish=name=="Drawn body"?"lacquer":FinishFor(name),detail=descriptions[i]});
            }
            // Show the nose, grille or fan face first. Keep the authored
            // orientation of imported files and all other demonstrations.
            bool noseFirst=!surfaceModel && Parts.Any(p=>p.Name=="Inlet lip"||p.Name=="Bonnet"||p.Name=="Port cockpit glass"||p.Name=="Fan shroud");
            bool flatKeys=!surfaceModel && Parts.Any(p=>p.Name=="Function keys");
            var data=SceneAsset.Json("data",new {noseFirst,flatKeys,positions=Positions.SelectMany(Coordinates).ToArray(),parts=records,
                extent=Coordinates(Dimensions),units="mm",reference=surfaceModel,note="Illustrative geometry and finishes"});
            var image=new SceneAsset("elevation","image/png",Profile());
            var programme=new List<SceneBeat>{new SceneBeat(surfaceModel?"Shape study":"In assembly",explanation,5.6,flatKeys?16:noseFirst?-46:53,pitch:flatKeys?38:18)};
            if(surfaceModel && Parts.Length==1)
            {
                programme.Add(new SceneBeat("Profile","Rotate the view to inspect the outline and proportions.",5.6,133));
                programme.Add(new SceneBeat("Detail","This is an illustrative surface at reference scale.",5.4,212));
            }
            if(Parts.Length>1)
            {
                if(cut>=0)programme.Add(new SceneBeat("Through the casing",
                    "Only the outer parts turn transparent. The geometry inside stays in place.",5.4,noseFirst?-27:36,0,true));
                programme.Add(new SceneBeat(surfaceModel?"Separate mesh groups":"Exploded view",
                    surfaceModel?"The original surface groups move apart. Their spacing is illustrative.":
                    "Each part keeps its own shape. Drag the separation slider to check how the assembly fits together.",7,flatKeys?17:noseFirst?-23:32,1,pitch:flatKeys?22:18));
                programme.Add(new SceneBeat(Parts[0].Name,descriptions[0],5.8,24,.83,false,ids[0],9,1.03));
                programme.Add(new SceneBeat("Back in position","The components are back in their original positions.",5.2,flatKeys?-17:noseFirst?-62:61,pitch:flatKeys?44:18));
            }
            return new ScenePlan("assembly",title,source,surfaceModel?"CC0 surface illustration · reference scale":"Illustration only · no load rating",ids,new[]{data,image},programme.ToArray())
                .Describe(Parts.Select((p,i)=>new StudioPart(ids[i],p.Name,descriptions[i])));
        }

        private static string PartPurpose(string name)
        {
            switch(name.ToLowerInvariant())
            {
                case "palm shell":return "The upper shell carries the palm load into the base, leaving the front buttons free to move.";
                case "scroll wheel":return "Turning the wheel drives an encoder. Its pulses tell the computer how far to scroll.";
                case "switch plate":return "The plate holds the switches in position as fingers press the keys.";
                case "printed circuit board":return "Conductive tracks connect the components. On a keyboard, the controller reads the key switches through this board.";
                case "optical sensor board":return "The sensor compares successive views of the surface to measure motion.";
                case "crankshaft":return "Offset crankpins turn the motion of the pistons into rotation.";
                case "cylinder head":return "The head closes the tops of the cylinders and carries passages for gas flow.";
                case "bonnet":return "The hinged front panel provides access to the compartment below.";
                case "battery pack":return "The pack stores energy in connected cells and supplies the electrical load.";
                case "cabin skin":return "The fuselage shell surrounds the cabin and carries part of the pressure load.";
                case "vertical fin":return "The fixed tail fin helps the aircraft align with the airflow.";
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
            if(name=="ball")return "This rolling element carries load between the two rings.";
            return null;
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
