using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Hermes.Core
{
    internal sealed class CadDesign
    {
        internal readonly string Kind, Finish;
        internal readonly Dictionary<string,decimal> Dimensions;
        internal bool Editable { get {return Kind=="bracket"||Kind=="gearbox"||Kind=="pulley";} }
        internal EngineeringModel.Demo Catalogue {get;private set;}
        internal static CadDesign Study(EngineeringModel.Demo demo)
        {
            return new CadDesign(demo.IsSurface?"surface":"catalogue","aluminium",new Dictionary<string,decimal>()){Catalogue=demo};
        }
        internal string Title
        {
            get {return Catalogue!=null?Catalogue.Title:Kind=="bracket"?"Wall bracket":Kind=="pulley"?"Flanged pulley":Kind=="step"?"STEP assembly":"Two-stage gearbox";}
        }
        internal string Details
        {
            get {return Kind=="surface"?"Reference mesh at illustrative scale, without a solid volume or STEP file":Catalogue!=null?"Faceted solids from the built-in study":string.Join(", ",Dimensions.Select(p=>
                (p.Key=="Bolts"?p.Value+" bolts":Display(p.Key)+" "+p.Value.ToString("0.###",CultureInfo.InvariantCulture)+" mm")));}
        }
        internal string Json
        {
            get {if(Catalogue!=null)return ScenePlan.Encode(new {kind=Kind,finish=Finish,dimensions=Dimensions,study=Catalogue.Mesh.StudyData(Catalogue.Title,Catalogue.IsSurface)});
                return ScenePlan.Encode(new {kind=Kind,finish=Finish,dimensions=Dimensions});}
        }
        internal static string Display(string key)
        {
            switch(key){case "Hole":return "hole diameter";case "FaceWidth":return "gear face width";
                case "Bore":return "bore diameter";case "Bolts":return "bolt count";default:return key.ToLowerInvariant();}
        }
        private CadDesign(string kind,string finish,Dictionary<string,decimal> dimensions)
        {
            Kind=kind;Finish=finish;Dimensions=dimensions;
        }
        internal static CadDesign Make(string kind)
        {
            var d=new Dictionary<string,decimal>();
            switch(kind)
            {
                case "bracket": d["Width"]=110;d["Height"]=85;d["Length"]=65;d["Thickness"]=6;
                    d["Hole"]=6.5m;d["Spacing"]=68;d["Bolts"]=2;break;
                case "gearbox": d["FaceWidth"]=10;d["Bore"]=10;d["Thickness"]=6;break;
                case "pulley":d["Width"]=24;d["Bore"]=12;d["Diameter"]=80;d["Thickness"]=4;break;
                case "step":break;
                default:throw new InvalidDataException("Choose a bracket, gearbox, pulley or an attached STEP file.");
            }
            return new CadDesign(kind,kind=="gearbox"?"graphite":"aluminium",d);
        }
        internal CadDesign Material(string value)
        {
            if(value=="aluminum")value="aluminium";
            if(!KnownFinish(value))throw new InvalidDataException("Choose aluminium, brass, titanium, graphite or copper.");
            return new CadDesign(Kind,value,new Dictionary<string,decimal>(Dimensions));
        }
        internal static bool KnownFinish(string value)
        {
            return value=="aluminium"||value=="brass"||value=="titanium"||value=="graphite"||value=="copper";
        }
        internal CadDesign With(string field,decimal value)
        {
            if(!Dimensions.ContainsKey(field))throw new InvalidDataException("That parameter isn't available on this model.");
            var next=new CadDesign(Kind,Finish,new Dictionary<string,decimal>(Dimensions));
            next.Dimensions[field]=value;
            return next;
        }
        private void Limit(string name,decimal min,decimal max)
        {
            var value=Dimensions[name];
            if(value<min || value>max || decimal.Round(value,3)!=value)
                throw new InvalidDataException("Choose a "+Display(name)+" from "+min+" to "+max+" mm, with up to three decimal places.");
        }
        internal void Check()
        {
            var d=Dimensions;
            if(Kind=="bracket")
            {
                Limit("Width",50,360);Limit("Height",45,350);Limit("Length",25,300);Limit("Thickness",3,30);
                Limit("Hole",4,16);Limit("Spacing",15,320);
                if(d["Bolts"]!=2 && d["Bolts"]!=4)throw new InvalidDataException("Choose two or four bolts.");
                var gap=d["Hole"]*2.30m;
                if(d["Spacing"]<gap || d["Spacing"]>d["Width"]-gap)
                    throw new InvalidDataException("The fasteners would overlap or reach the edge. Increase the width or change the spacing.");
                if(d["Height"]-d["Thickness"]<gap*(d["Bolts"]/2)+4 || d["Length"]<=d["Thickness"]+10)
                    throw new InvalidDataException("There isn't enough clearance. Adjust the height, length or thickness.");
            }
            if(Kind=="gearbox"){Limit("FaceWidth",5,18);Limit("Bore",5,14);Limit("Thickness",3,16);}
            if(Kind=="pulley"){Limit("Diameter",48,220);Limit("Bore",5,20);Limit("Width",8,60);Limit("Thickness",2,12);}
        }
    }

    internal sealed class CadDocument
    {
        internal sealed class Part
        {
            public string name {get;set;}
            public string id {get;set;}
            public string detail {get;set;}
            public string finish {get;set;}
            public string parent {get;set;}
            public bool cover {get;set;}
            public int teeth {get;set;}
            public double[] travel {get;set;}
            public double[] interval {get;set;}
            public double[] origin {get;set;}
            public double[] vertices {get;set;}
            public int[] faces {get;set;}
            public double volume {get;set;}
        }
        internal sealed class Proof
        {
            public int parts {get;set;}
            public int stepSolids {get;set;}
            public double volume {get;set;}
            public double delta {get;set;}
            public string version {get;set;}
        }
        public int schema {get;set;}
        public string kind {get;set;}
        public string units {get;set;}
        public string axes {get;set;}
        public Part[] parts {get;set;}
        public Dictionary<string,decimal> dimensions {get;set;}

        private static void Must(bool ok,[System.Runtime.CompilerServices.CallerLineNumber] int line=0)
        {
            if(!ok)throw new InvalidDataException("CAD consistency check failed at check "+line+".");
        }
        private static Vector3 AsStudio(double[] values,int offset=0)
        {
            // Z-up to Y-up is a rotation, not a reflection. Winding stays intact.
            return new Vector3((float)ScenePlan.Finite(values[offset],-1e6,1e6),
                (float)ScenePlan.Finite(values[offset+2],-1e6,1e6),-(float)ScenePlan.Finite(values[offset+1],-1e6,1e6));
        }
        internal static CadDocument Parse(string json,string verified,CadDesign requested)
        {
            var parser=new JavaScriptSerializer {MaxJsonLength=12*1024*1024,RecursionLimit=12};
            var cad=parser.Deserialize<CadDocument>(json);
            var proof=parser.Deserialize<Proof>(verified);
            Must(cad!=null && proof!=null && proof.version=="26.3.0" && cad.schema==1 && cad.kind==requested.Kind &&
                cad.units=="mm" && cad.axes=="Z-up" && cad.dimensions!=null && cad.dimensions.Count==requested.Dimensions.Count &&
                cad.dimensions.All(x=>requested.Dimensions.ContainsKey(x.Key)&&requested.Dimensions[x.Key]==x.Value));
            bool surface=cad.kind=="surface";
            Must(cad.parts!=null && cad.parts.Length>=1 && cad.parts.Length<=48 && cad.parts.Length==proof.parts &&
                (surface ? requested.Catalogue!=null && requested.Catalogue.IsSurface &&
                    proof.stepSolids==0 && proof.delta==0 && proof.volume==0 && cad.parts.Length==requested.Catalogue.Mesh.Parts.Length :
                 cad.kind=="catalogue" ? requested.Catalogue!=null && !requested.Catalogue.IsSurface && proof.stepSolids>=proof.parts && proof.stepSolids<=512 && cad.parts.Length==requested.Catalogue.Mesh.Parts.Length :
                    proof.stepSolids==proof.parts && (cad.kind=="step" || Math.Abs(proof.delta)>.1)));
            var keys=new HashSet<string>();double volume=0;
            int vertices=0;
            foreach(var p in cad.parts)
            {
                Must(p!=null && keys.Add(ScenePlan.Key(p.id)) && CadDesign.KnownFinish(p.finish));
                ScenePlan.Clean(p.name,80);ScenePlan.Clean(p.detail,220);
                Must(p.parent=="assembly" || keys.Contains(p.parent) && p.parent!=p.id);
                if(p.teeth!=0)Must(cad.kind=="gearbox" && (p.teeth==18 && (p.id=="inpinion"||p.id=="outpinion") ||
                    p.teeth==36 && (p.id=="counter"||p.id=="driven")));
                Must(p.origin!=null&&p.origin.Length==3&&p.travel!=null&&p.travel.Length==3);
                Must(p.interval!=null && p.interval.Length==2 && p.interval[0]>=0 && p.interval[0]<p.interval[1] && p.interval[1]<=1);
                AsStudio(p.origin);AsStudio(p.travel);
                Must(p.vertices!=null && p.vertices.Length>=(surface?9:12) && p.vertices.Length%3==0);
                vertices+=p.vertices.Length/3;
                Must(vertices<=125000 && p.faces!=null && p.faces.Length>=(surface?3:12) && p.faces.Length%3==0 &&
                    p.faces.Length<=180000 && p.faces.All(i=>i>=0&&i<p.vertices.Length/3));
                if(surface || cad.kind=="catalogue")
                {
                    int index=keys.Count-1;
                    var expected=requested.Catalogue.Mesh.Parts[index];
                    Must(p.name==expected.Name);
                    p.detail=ScenePlan.Clean(requested.Catalogue.Mesh.DescribePiece(index,requested.Title,surface),220);
                }
                if(surface)
                {
                    var expected=requested.Catalogue.Mesh.Parts[keys.Count-1];
                    Must(p.name==expected.Name && p.faces.Length==expected.Faces.Count*3 && p.volume==0);
                }
                else volume+=ScenePlan.Finite(p.volume,0.000001,1e16);
            }
            // Summing dozens of large parts measured in cubic millimetres loses
            // a few low bits. Allow only the roundoff bound for large studies.
            var tolerance=cad.kind=="catalogue"?Math.Max(.001,volume*(cad.parts.Length+2)*2.23e-16):.001;
            Must(Math.Abs(volume-proof.volume)<tolerance);
            return cad;
        }

        internal ScenePlan Show(CadDesign design)
        {
            var points=new Dictionary<string,Vector3[]>();
            var low=new Vector3(float.PositiveInfinity);var high=new Vector3(float.NegativeInfinity);
            foreach(var p in parts)
            {
                var origin=AsStudio(p.origin);
                var coords=new Vector3[p.vertices.Length/3];points.Add(p.id,coords);
                for(int i=0;i<coords.Length;i++){
                    var point=coords[i]=origin+AsStudio(p.vertices,i*3);
                    low=Vector3.Min(low,point);high=Vector3.Max(high,point);
                }
            }
            var size=high-low;var center=low+size*.5f;
            var span=Math.Max(size.X,Math.Max(size.Y,size.Z));
            Must(span>=.01f && span<=30000f);
            var payload=SceneAsset.Json("data",new {
                extent=new[]{size.X,size.Z,size.Y},units="mm",reference=kind=="surface",design=dimensions,
                note=kind=="surface"?design.Details+".":kind=="step"?"Imported solid geometry. Function and finishes unverified.":
                    kind=="gearbox"?"FreeCAD 26.3 · "+design.Finish+" housing · illustrative, not rated.":
                    "FreeCAD 26.3 · "+design.Finish+" appearance · illustrative, not rated.",
                parts=parts.Select(p=>new {p.id,p.name,p.detail,p.finish,p.cover,p.parent,p.volume,p.interval,p.teeth,
                    axle=kind=="gearbox" && (p.id=="input"||p.id=="transfer"||p.id=="output")
                        ?EngineeringModel.Coordinates((AsStudio(p.origin)-center)/span):null,
                    vertices=points[p.id].SelectMany(v=>EngineeringModel.Coordinates((v-center)/span)).ToArray(),
                    travel=EngineeringModel.Coordinates(AsStudio(p.travel)/span),p.faces}).ToArray()});
            string intro=design.Catalogue!=null?design.Catalogue.Explanation:kind=="bracket"?"The wall bracket has "+(dimensions["Bolts"]==2?"two":"four")+" mounting holes and a right-angled foot.":
                kind=="gearbox"?"Two eighteen-tooth pinions each drive a thirty-six-tooth gear. The ideal reduction is four to one.":
                kind=="pulley"?"The two rims keep the belt on the drum. The bush fits through the centre.":
                "The STEP file contains "+parts.Length+(parts.Length==1?" solid.":" separate solids.")+" Its design history isn't included.";
            var steps=new List<SceneBeat>{new SceneBeat(kind=="surface"?"Shape study":"Assembled",intro,6,kind=="bracket"?147:38,0,false,"",28)};
            if(kind=="surface" && parts.Length==1)
            {
                steps.Add(new SceneBeat("Profile","Inspect the outline from the side.",5.6,133));
                steps.Add(new SceneBeat("Detail","The mesh is shown at reference scale.",5.4,212));
            }
            if(parts.Length>1)
            {
                if(parts.Any(p=>p.cover))steps.Add(new SceneBeat("Through the shell",kind=="gearbox"?
                    "The intermediate shaft connects the two gear pairs. The casing is transparent here.":"The outer material fades to reveal the fitted parts.",5.6,kind=="bracket"?53:27,0,true,"",46));
                steps.Add(new SceneBeat("Separation",kind=="surface"?"The mesh groups move apart to reveal the shape. Their spacing is illustrative.":kind=="step"?"This separation is illustrative. The file supplies no disassembly order.":
                    "The parts separate from their assembled positions. Select one for a closer look.",6.6,kind=="bracket"?130:34,1,false,"",32));
                var focus=parts.FirstOrDefault(p=>p.id=="bolt1"||p.id=="counter"||p.id=="bush")??parts[0];
                steps.Add(new SceneBeat(focus.name,focus.detail,6,kind=="bracket"?140:46,.84,false,focus.id,22));
                steps.Add(new SceneBeat("Reassembled","The parts are back at their original coordinates.",5,kind=="bracket"?151:32,0,false,"",29));
            }
            // Keep the full Workshop mesh. A reference inset on a product
            // card needs the actual drive, not the housing that conceals it.
            var study = kind=="gearbox"
                ? parts.Where(p=>p.teeth>0 || p.id=="input" || p.id=="transfer" || p.id=="output").ToArray()
                : parts;
            return new ScenePlan("assembly",design.Title,"FreeCAD 26.3 · "+(kind=="surface"?"CC0 mesh · "+design.Catalogue.SurfaceAuthor:kind=="step"?"Imported STEP":kind=="catalogue"?"Faceted study":"Editable study"),
                kind=="surface"?"Reference scale · no solid volume":kind=="step"?"Inferred separation":"Illustrative geometry · not rated",parts.Select(p=>p.id),new[]{payload},steps.ToArray())
                .Describe(parts.Select(p=>new StudioPart(p.id,p.name,p.detail)),kind=="step" ? null :
                    EngineeringModel.Card(study,points,study.Select(p=>AsStudio(p.travel)/span).ToArray()));
        }
    }
}
