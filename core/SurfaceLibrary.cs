using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            // Public-domain geometry is an illustration, never a measured,
            // load-rated or editable solid. Keep the source name with the mesh.
            internal readonly string SurfaceAuthor;
            internal bool IsSurface {get{return SurfaceAuthor!=null;}}
            private Demo(string title,string author,EngineeringModel mesh)
            {
                Mesh=mesh;Title=title;SurfaceAuthor=author;
                Explanation="A scale illustration of "+title.ToLowerInvariant()+". "+
                    (mesh.Parts.Length==1 ? "This is a single surface model. You can rotate it for a closer look." :
                    "The view separates "+mesh.Parts.Length+" mesh groups. These show the geometry, not a physical dismantling sequence.");
            }
            private const string SurfacePrefix="Study of ";
            private sealed class Record
            {
                internal string Title,Maker;
                internal int Start,Length,Parts;
            }
            private static readonly Lazy<Dictionary<string,Record>> surfaces=
                new Lazy<Dictionary<string,Record>>(ReadSurfaces);
            private static Stream OpenSurfacePack()
            {
                return Assembly.GetExecutingAssembly().GetManifestResourceStream("Ronin.Surfaces");
            }
            private static Dictionary<string,Record> ReadSurfaces()
            {
                var items=new Dictionary<string,Record>(StringComparer.OrdinalIgnoreCase);
                using(var input=OpenSurfacePack())
                {
                    if(input==null)return items;
                    var r=new BinaryReader(input,Encoding.ASCII);
                    if(r.ReadInt32()!=0x31465352)throw new InvalidDataException("Unknown surface pack.");
                    int bytes=r.ReadInt32();
                    if(bytes<1||bytes>1024*1024||bytes>input.Length-8)throw new InvalidDataException("Surface index length.");
                    int offset=8+bytes;
                    foreach(string row in Encoding.ASCII.GetString(r.ReadBytes(bytes)).Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries))
                    {
                        var cells=row.Split('\t');
                        int count,n;
                        if(cells.Length!=4 || cells[0].Length>55 || !int.TryParse(cells[2],out count) || count<1 ||
                            count>1024*1024 || offset>input.Length-count || !int.TryParse(cells[3],out n) || n<1||n>24)
                            throw new InvalidDataException("Invalid surface record.");
                        items.Add(cells[0],new Record{Title=cells[0],Maker=cells[1],Start=offset,Length=count,Parts=n});
                        offset+=count;
                    }
                    if(offset!=input.Length)throw new InvalidDataException("Incomplete surface library.");
                }
                return items;
            }
            internal static IEnumerable<string> SurfaceNames
            {
                get{return surfaces.Value.Keys.OrderBy(s=>s,StringComparer.Ordinal).Select(s=>SurfacePrefix+s);}
            }
            internal static bool IsNamedSurface(string input)
            {
                if(input.StartsWith(SurfacePrefix,StringComparison.OrdinalIgnoreCase))
                    return surfaces.Value.ContainsKey(input.Substring(SurfacePrefix.Length));
                return input!="open" && surfaces.Value.ContainsKey(input);
            }
            private static string SurfaceAlias(string key)
            {
                switch(key)
                {
                    case "guitar":case "six string guitar":case "steel string guitar":return "acoustic guitar";
                    case "kitchen toaster":case "bread toaster":return "toaster";
                    case "coffee maker":case "coffee machine":return "kitchen coffee machine";
                    case "microwave oven":return "microwave";
                    case "push bike":case "pushbike":case "bike":return "bicycle";
                    case "clock":return "wall clock";
                    case "headphones":case "headset":case "earphones":return "computer headphones";
                    case "bulb":case "light bulb":return "lightbulb";
                    case "wrench":return "spanner";
                    case "pair of pliers":return "pliers";
                    case "pair of headphones":return "computer headphones";
                    case "desk chair":case "swivel chair":return "office chair";
                    case "fire engine":case "fire truck":return "firetruck";
                    case "bin lorry":case "dustcart":case "rubbish truck":return "garbage truck";
                    case "lorry":return "truck";
                    case "kitchen liquidiser":case "blender":case "food blender":case "liquidiser":return "kitchen blender";
                    case "fridge freezer":case "refrigerator":return "fridge";
                    case "tap":return "kitchen tap";
                    case "faucet":return "water faucet";
                    case "ship":return "sail ship";
                    case "bin truck":case "refuse lorry":case "dustbin lorry":return "garbage truck";
                    case "train engine":case "railway train":return "train";
                    case "power socket":case "socket":return "plug socket";
                    case "potted flower":case "houseplant":return "potted plant";
                    case "police car":return "police";
                    case "bathtub":case "bath tub":case "bath":return "bathtub";
                    case "sofa":return "couch";
                    default:return key;
                }
            }
            // Keep the large body in view. Repeated details (buttons, pegs,
            // strings) should lift off together instead of being scattered.
            private static void SpaceSurface(EngineeringModel model)
            {
                if(model.Parts.Length==1){model.Parts[0].Offset=Vector3.Zero;return;}
                var centres=new List<Vector3>();
                var sizes=new List<Vector3>();
                int main=0;
                Vector3 span=Vector3.Zero;
                foreach(var part in model.Parts)
                {
                    var lo=new Vector3(float.PositiveInfinity);
                    var hi=new Vector3(float.NegativeInfinity);
                    foreach(var face in part.Faces)
                    {
                        var a=model.Positions[face.A];var b=model.Positions[face.B];var c=model.Positions[face.C];
                        lo=Vector3.Min(lo,Vector3.Min(a,Vector3.Min(b,c)));
                        hi=Vector3.Max(hi,Vector3.Max(a,Vector3.Max(b,c)));
                    }
                    centres.Add((hi+lo)*.5f);sizes.Add(hi-lo);
                    if(sizes[main].LengthSquared()<sizes.Last().LengthSquared())main=sizes.Count-1;
                    span=Vector3.Max(span,hi-lo);
                }
                var scale=Vector3.Max(span,new Vector3(.105f));
                for(int i=0;i<model.Parts.Length;i++)
                {
                    var p=model.Parts[i];
                    if(i==main){p.Offset=Vector3.Zero;continue;}
                    var at=centres[i];
                    var rel=new Vector3(at.X/scale.X,at.Y/scale.Y,at.Z/scale.Z);
                    var mag=Vector3.Abs(rel);
                    int axis=mag.X>mag.Y&&mag.X>mag.Z?0:mag.Y>mag.Z?1:2;
                    float d=Math.Max(mag.X,Math.Max(mag.Y,mag.Z));
                    var dir=axis==0?Vector3.UnitX*Math.Sign(rel.X):axis==1?Vector3.UnitY*Math.Sign(rel.Y):Vector3.UnitZ*Math.Sign(rel.Z);
                    float travel=.19f+Math.Min(.33f,sizes[i].Length()*.28f);
                    Vector3 move;
                    if(d<.13f)move=p.Offset*.64f;
                    else move=dir*travel+at*.23f;
                    var name=p.Name.ToLowerInvariant();
                    if(name.EndsWith("string"))move=new Vector3(at.X*2.6f,0,.23f);
                    if(name.StartsWith("tuning peg"))move=new Vector3(at.X<0?-.17f:.17f,0,0);
                    if(name.StartsWith("button")||name.StartsWith("dial")||name.StartsWith("lever"))
                        move=dir*.25f+at*.21f;
                    if(name.StartsWith("wheel ")&&at.Y<-.25f)move=new Vector3(at.X*.55f,-.52f,at.Z*.55f);
                    p.Offset=move;
                }
            }
            private static Demo Surface(string input)
            {
                if(String.IsNullOrWhiteSpace(input)||input.Length>70)return null;
                bool explicitStudy=input.StartsWith(SurfacePrefix,StringComparison.OrdinalIgnoreCase);
                string term=explicitStudy?input.Substring(SurfacePrefix.Length):input;
                // These short words have existing specialist explanatory maps.
                if(!explicitStudy && (term=="desktop computer"||term=="computer"||term=="pc"||term=="solar cell"||term=="internet"||term=="sun"||term=="open"))return null;
                Record record;
                var index=surfaces.Value;
                if(!index.TryGetValue(term,out record) && !index.TryGetValue(SurfaceAlias(term),out record))return null;
                using(var stream=OpenSurfacePack())
                {
                    stream.Position=record.Start;
                    var bytes=new BinaryReader(stream).ReadBytes(record.Length);
                    using(var zip=new GZipStream(new MemoryStream(bytes,false),CompressionMode.Decompress))
                    using(var read=new BinaryReader(zip,Encoding.ASCII))
                    {
                        float span=read.ReadSingle();
                        int n=read.ReadUInt16(),m=read.ReadByte();
                        if(!(span>=25 && span<=10000)||n<4||n>MaxVertices||m!=record.Parts)throw new InvalidDataException("Surface dimensions.");
                        var points=new List<Vector3>(n);
                        for(int i=0;i<n;i++)points.Add(new Vector3(read.ReadInt16(),read.ReadInt16(),read.ReadInt16())*(span/63000f));
                        int total=0;
                        var pieces=new List<Part>();
                        for(int i=0;i<m;i++)
                        {
                            int length=read.ReadByte();
                            if(length<1||length>48)throw new InvalidDataException("Surface label.");
                            var p=new Part(Encoding.ASCII.GetString(read.ReadBytes(length)));
                            pieces.Add(p);
                            int count=read.ReadUInt16();
                            if(count<3||count%3!=0||(total+=count/3)>MaxTriangles)throw new InvalidDataException("Surface triangle budget.");
                            for(int j=0;j<count;j+=3)
                            {
                                int x=read.ReadUInt16(),y=read.ReadUInt16(),z=read.ReadUInt16();
                                if(x>=n||y>=n||z>=n||x==y||y==z||x==z)throw new InvalidDataException("Surface index.");
                                p.Faces.Add(new Triangle(x,y,z));
                            }
                        }
                        if(zip.ReadByte()!=-1)throw new InvalidDataException("Unexpected model data.");
                        var model=new EngineeringModel(points,pieces,total);
                        SpaceSurface(model);
                        return new Demo(record.Title,record.Maker,model);
                    }
                }
            }
        }
    }
}
