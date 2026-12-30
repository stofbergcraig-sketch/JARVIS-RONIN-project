using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        // Revolve closed axial cross sections about X. All dimensions are in mm.
        // Animation uses offsets in preview space only. The output stays assembled.
        internal sealed partial class Demo
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Part> parts = new List<Part>();
            private readonly List<Vector3> travel = new List<Vector3>();
            private int faces;
            internal readonly string Title, Explanation;
            internal readonly EngineeringModel Mesh;

            internal const string Products = "mechanical pen, jet engine, drinks can or a complete workshop assembly";
            private static readonly Regex Command = new Regex(
                @"\A(?:(?:show off|show me|demonstrate) your (?:engineering|cad|mechanical engineering) (?:skills?|abilities|capabilities)" +
                @"(?:[,.]? (?:and |by |on |with |using |for |to )?)?|(?:show me |give me |do )?(?:an? )?(?:engineering|cad) demo(?: (?:of|for|with) )?|(?=(?:make|create|design|build|model|draw) .+ in (?:3d )?cad))" +
                @"(?:(?:make|making|create|creating|design|designing|build|building|model|modelling|draw|drawing) (?:me )?)?" +
                @"(?:an? |the )?(?:3d (?!printer\b))?(?<part>[a-z0-9× -]{1,58}?)?(?: in (?:3d )?cad)?(?:[, ]+and (?:then )?explode (?:it|the assembly))?\z",
                RegexOptions.CultureInvariant);
            internal static bool Request(string text, out string product)
            {
                product = null;
                if (string.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength) return false;
                string q = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant().TrimEnd(' ','.','!','?'));
                string tool;
                if(WorkshopRequest.Parse(q,out product,out tool))return true;
                var match = Command.Match(q);
                if (!match.Success) return false;
                product = match.Groups["part"].Value.Trim();
                return true;
            }

            internal static Demo Make(string product)
            {
                if(product==null)return null;
                product=product.ToLowerInvariant().Trim();
                if(product.StartsWith(SurfacePrefix,StringComparison.OrdinalIgnoreCase))
                {
                    var study=Surface(product);
                    if(study!=null)return study;
                    product=Regex.Replace(product.Substring(SurfacePrefix.Length),@"^(?:the |a |an )?","");
                    if(product.Length==0)return null;
                }
                switch (product)
                {
                    case "": case "product": case "part": case "model": case "something": case "assembly":
                    case "gear": case "gear assembly": case "cog": case "spur gear": return new Demo("Spur gear");
                    case "bearing": case "ball bearing": case "roller skate bearing": return new Demo("Ball bearing");
                    case "belt pulley": case "pulley": case "pulley wheel": return new Demo("Belt pulley");
                    case "wheel": case "skate wheel": case "skateboard wheel": return new Demo("Skate wheel");
                    case "spool": case "cable reel": case "reel": return new Demo("Cable reel");
                    case "yo-yo": case "yoyo": case "yo yo": return new Demo("Yo-yo");
                    case "torch": case "flashlight": case "led torch": return new Demo("LED torch");
                    case "lens": case "camera lens": case "lens assembly": return new Demo("Camera lens");
                    case "electric motor": case "motor": case "dc motor": return new Demo("Electric motor");
                    case "loudspeaker": case "speaker": case "woofer": case "speaker driver": return new Demo("Speaker driver");
                    case "can of coke": case "coke can": case "cola can": case "can of cola": case "soda can":
                    case "drinks can": case "drink can": case "aluminium can": case "aluminum can":
                    case "aluminium drinks can": case "aluminum drinks can": case "beverage can": return new Demo("Drinks can");
                    default: return CatalogueModel(product)??Surface(product);
                }
            }

            private Demo(string title)
            {
                Title = title;
                switch(title)
                {
                    case "Drinks can":
                        // Generic teaching model. The base is drawn into the
                        // shell. Separate only the end, seal, tab and fastener.
                        Explanation="The base and wall are one piece. The lid curls over the neck to form a sealed seam. This is a generic can.";
                        Profile("Drawn body",-22, -52,0,-51,0,-52,18,-55,23,-55,25,-48,32,41,32,
                            46,31,50,27,52,26,53,26,53,27,51,27,47,31.8f,41,33,-48,33,-57,25,-57,23,-54,18);
                        Ring("Seam seal",12,53,53.6f,25,27.4f,64);
                        Revolve("Rolled lid",new Vector3(43,0,0),Vector3.Zero,64,0,
                            52.5f,0,53.1f,0,53.1f,21,51.7f,23,52,24,54.6f,25.5f,54.6f,27.5f,
                            54,28.5f,52.6f,28.5f,52.6f,27.6f,53.6f,27.6f,53.6f,25.8f,51,24,50.9f,23,52.5f,21);
                        int start=vertices.Count;
                        Ring("Pull tab",66,53.15f,54.1f,4.8f,7.8f);
                        for(int i=start;i<vertices.Count;i++)
                        {
                            Vector3 v=vertices[i];
                            vertices[i]=new Vector3(v.X,v.Y*1.5f+7.8f,v.Z);
                        }
                        Profile("Tab rivet",79, 53.1f,0,55,0,55,2,54.6f,2.5f,54.1f,2.5f,54.1f,1,53.1f,1);
                        break;
                    case "Ball bearing":
                        Explanation = "The rolling elements transfer load between the inner and outer races.";
                        Ring("Inner race", -50, -7,7,10,15);
                        Ring("Outer race", 54, -7,7,25,30);
                        for (int i=0; i<10; ++i)
                        {
                            var a = i*Math.PI/5;
                            var centre = new Vector3(0, (float)Math.Cos(a), (float)Math.Sin(a));
                            var profile = new List<float>();
                            for (int j=0; j<=10; ++j)
                            {
                                profile.Add((float)Math.Cos(j*Math.PI/10)*5);
                                profile.Add(j==0 || j==10 ? 0 : (float)Math.Sin(j*Math.PI/10)*5);
                            }
                            Revolve("Ball " + (i+1), centre*8, centre*20, 24, 0, profile.ToArray());
                        }
                        break;
                    case "Belt pulley":
                        Explanation = "The angled groove centres the belt. The bronze bush supports the shaft.";
                        Ring("Shaft", -74, -28,28,0,6);
                        Ring("Bush", -36, -14,14,6,11);
                        Profile("Grooved rim",0, -12,11, 12,11, 12,31, 8,31, 4,22, -4,22, -8,31, -12,31);
                        Ring("Thrust washer", 27, 14,16,6,17);
                        Ring("Lock collar", 40, 16,24,6,11);
                        break;
                    case "Cable reel":
                        Explanation = "The flanges keep the cable on the drum. The axle turns inside the core.";
                        Ring("Axle",-75,-34,34,0,5);
                        Ring("Left flange",-13,-27,-22,5,32);
                        Ring("Drum",10,-22,22,5,16);
                        Ring("Right flange",32,22,27,5,32);
                        Ring("Knob",51,27,34,5,11);
                        break;
                    case "Yo-yo":
                        Explanation = "The two shells carry most of their mass at the rim, increasing rotational inertia.";
                        Profile("Left shell",-44, -23,3,-3,3,-3,12,-15,29,-23,29,-23,23,-11,12,-11,7,-23,7);
                        Ring("Axle",-4,-21,21,0,3);
                        Ring("String sleeve",27,-3,3,3,8);
                        Profile("Right shell",49, 3,3,23,3,23,7,11,7,11,12,23,23,23,29,15,29,3,12);
                        break;
                    case "LED torch":
                        Explanation = "The reflector directs light through the lens. The bezel retains the lens.";
                        Ring("Tail cap",-88,-60,-53,0,17);
                        Ring("Power cell",-70,-53,12,0,12);
                        Ring("Body",15,-53,12,12,16);
                        Ring("LED carrier",36,12,18,0,16);
                        Profile("Reflector",57,18,4,45,24,45,26,18,16);
                        Ring("Lens",81,45,49,0,25);
                        Ring("Bezel",106,49,56,21,26);
                        break;
                    case "Camera lens":
                        Explanation = "The aperture limits the light cone between the two optical elements.";
                        Ring("Mount",-89,-36,-30,18,29);
                        Profile("Rear optic",-69, -29,0,-25,0,-22,12,-22,20,-28,20);
                        Ring("Barrel",-41,-30,30,20,24);
                        Ring("Aperture",15,-2,2,9,20);
                        Ring("Focus collar",32,8,25,24,32);
                        Profile("Front optic",63, 18,0,30,0,29,11,25,20,19,20);
                        Ring("Retainer",86,30,34,18,25);
                        break;
                    case "Electric motor":
                        Explanation = "The stator surrounds the rotor. The rotor turns the output shaft.";
                        Ring("Rear bearing",-155,-37,-29,6,16);
                        Ring("Housing",-133,-29,29,25,31);
                        Ring("Stator",-51,-28,28,18,25);
                        Ring("Rotor",24,-26,26,6,17);
                        Ring("Output shaft",98,-37,54,0,6);
                        Ring("Front bearing",145,29,37,6,16);
                        break;
                    case "Speaker driver":
                        Explanation = "The voice coil drives the cone. The surround lets the cone travel axially.";
                        Ring("Magnet",-36,-27,-12,9,19);
                        Ring("Voice coil",-15,-21,-6,6,8);
                        Profile("Cone",0,-6,6,15,32,13,32,-8,6);
                        Ring("Surround",17,12,16,32,37);
                        Profile("Dust cap",36, -6,0,7,0,4,7,0,13,-2,13,-6,7);
                        break;
                    default:
                        bool gear = title == "Spur gear";
                        Explanation = gear ? "The 18 teeth transmit motion. Two flanges locate the gear along its shaft." :
                            "Two bushes support the hub whilst the tyre isolates the rim from the ground.";
                        Ring("Axle",-96,-25,25,0,5);
                        Ring(gear ? "Rear flange" : "Left bush",-43,-15,0,5,11);
                        if (gear)
                            Revolve("18 tooth gear",Vector3.Zero,Vector3.Zero,72,4,-8,11,8,11,8,27,-8,27);
                        else
                        {
                            Ring("Hub",0,-12,12,11,21);
                            Profile("Tyre",32,-12,21,12,21,12,27,9,31,-9,31,-12,27);
                        }
                        Ring(gear ? "Front flange" : "Right bush",gear ? 40 : 67,0,15,5,11);
                        Ring("Retaining nut",gear ? 61 : 88,15,22,5,10,6);
                        break;
                }
                Mesh = Assembled();
            }

            private EngineeringModel Assembled()
            {
                var mesh = new EngineeringModel(vertices,parts,faces);
                float span = Math.Max(mesh.Dimensions.X,Math.Max(mesh.Dimensions.Y,mesh.Dimensions.Z));
                for (int i=0;i<parts.Count;i++) parts[i].Offset = travel[i] / span;
                return mesh;
            }

            private void Ring(string name,float dx,float left,float right,float bore,float radius,int segments=40)
            {
                float bevel = Math.Min(.8f, Math.Min(right-left, radius-bore)*.25f);
                Revolve(name,new Vector3(dx,0,0),Vector3.Zero,segments,0,
                    left,bore,right,bore,right,radius-bevel,right-bevel,radius,left+bevel,radius,left,radius-bevel);
            }
            private void Profile(string name,float dx,params float[] outline)
            {
                Revolve(name,new Vector3(dx,0,0),Vector3.Zero,40,0,outline);
            }

            private void Revolve(string name, Vector3 offset, Vector3 centre, int segments, float tooth, params float[] outline)
            {
                var part = new Part(name);
                parts.Add(part);
                travel.Add(offset);
                int rows = outline.Length / 2;
                int[,] indices = new int[rows,segments];
                for (int row=0;row<rows;row++)
                {
                    float radius = outline[row*2+1];
                    for (int i=0;i<segments;i++)
                    {
                        if (radius==0 && i>0) { indices[row,i]=indices[row,0]; continue; }
                        double angle = i*2*Math.PI/segments;
                        float r = radius + (row>=2 && (i%4==1 || i%4==2) ? tooth : 0);
                        indices[row,i]=vertices.Count;
                        vertices.Add(centre+new Vector3(outline[row*2],r*(float)Math.Cos(angle),r*(float)Math.Sin(angle)));
                    }
                }
                for (int row=0;row<rows;row++)
                    for(int i=0;i<segments;i++)
                    {
                        int next=(row+1)%rows, j=(i+1)%segments;
                        int a=indices[row,i], b=indices[next,i], c=indices[next,j], d=indices[row,j];
                        if (b!=c) part.Faces.Add(new Triangle(a,b,c));
                        if (a!=d) part.Faces.Add(new Triangle(a,c,d));
                    }
                faces+=part.Faces.Count;
            }
        }
    }
}
