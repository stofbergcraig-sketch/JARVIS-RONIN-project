using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            // The catalogue contains dimensions and recipes, never cached meshes.
            // Named sizes are distinct assembled teaching models, not certified
            // fasteners or manufacturing specifications. Distances are mm.
            private static readonly Lazy<Dictionary<string,Func<Demo>>> Catalogue =
                new Lazy<Dictionary<string,Func<Demo>>>(BuildCatalogue);
            internal static IEnumerable<string> CatalogueNames { get { return Catalogue.Value.Keys.Concat(Families.SelectMany(m=>m.Sizes())); } }
            internal static IEnumerable<string> RecommendedNames { get { return Catalogue.Value.Keys.Concat(Families.Select(m=>m.Usual)); } }
            internal static string[] PickerNames()
            {
                return new[]{"Mechanical pen","Aeroplane engine","Drinks can","Camera lens","Ball bearing",
                    "Spur gear","Belt pulley","Skate wheel","Cable reel","Yo-yo","LED torch","Electric motor","Speaker driver"}
                    .Concat(RecommendedNames).Concat(SurfaceNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
            internal static string SectionOf(string title)
            {
                if(title.StartsWith(SurfacePrefix,StringComparison.OrdinalIgnoreCase))return "3D studies";
                int x,z;
                var family=LookupSize(title,out x,out z);
                if(family!=null)return family.Section;
                return Regex.IsMatch(title,@"^(?:Aeroplane engine|Turbojet|Turboprop|Ducted fan|Axial compressor)$")?"Aircraft":"Components";
            }
            private Demo(string title,string detail,Action<Demo> draw)
            {
                Title=title; Explanation=detail; draw(this); Mesh=Assembled();
            }
            private static Dictionary<string,Func<Demo>> BuildCatalogue()
            {
                var items=new Dictionary<string,Func<Demo>>(StringComparer.OrdinalIgnoreCase);
                Action<string,string,Action<Demo>> add=(title,why,draw)=>items.Add(title,()=>new Demo(title,why,draw));
                add("Mechanical pen","The clicker extends the refill through the nose. The spring returns it when released.",d=>d.Pen(0));
                add("Mechanical pencil","The push button advances the lead through a collet and the fine steel guide.",d=>d.Pen(1));
                add("Fountain pen","The nib and feed draw ink from the cartridge. The cap prevents the tip drying out.",d=>d.Pen(2));
                add("Rollerball pen","A tiny ball transfers liquid ink to the paper. The inner cap protects the tip.",d=>d.Pen(3));
                add("Precision screwdriver","The collet supports a removable hex bit. A free-turning end cap steadies the handle.",d=>d.Pen(4));
                add("Pin vice","The tapered chuck grips a small drill. The knurled sleeve gives control by hand.",d=>d.Pen(5));
                add("Aeroplane engine","A turbofan splits the incoming air. Some bypasses the core, where compressors feed the combustor and turbines power the fan.",d=>d.Turbine(0));
                add("Turbojet","The compressor feeds the combustion chamber. Hot gas turns the turbine before expanding through the exhaust.",d=>d.Turbine(1));
                add("Turboprop","A reduction gear connects the turbine shaft to a propeller. Most thrust comes from the blades.",d=>d.Turbine(2));
                add("Axial compressor","Successive rotors add energy. Between rotor rows, stators redirect the air into the following stage.",d=>d.Turbine(3));
                add("Ducted fan","The shroud surrounds a short rotor and the stator straightens its wake.",d=>d.Turbine(4));
                // Product name, nominal diameter and under-head length.
                foreach(var kind in new[]{"Hex bolt","Cap screw","Thumb screw","Flange bolt","Button screw","Shoulder bolt","Square head bolt","Stud","Eye bolt"})
                    foreach(int size in new[]{3,4,5,6,8,10})
                        foreach(int length in new[]{25,30,40,50,60})
                            add(kind+" M"+size+" x "+length,
                                "The M"+size+" shank has a nominal diameter of "+size+" mm. This "+length+" mm fastener uses a washer and a locking nut. Threads are simplified.",
                                d=>d.Fastener(kind,size,length));
                // 120 distinct gearsets. Bore controls the shaft, tooth count
                // sets the pitch radius. Idlers and compounds have extra parts.
                foreach(var kind in new[]{"Drive gear","Idler gear","Compound gear","Timing pulley"})
                    foreach(int teeth in new[]{16,18,20,22,24,26,28,30,32,36})
                        foreach(int bore in new[]{6,8,10})
                            add(kind+" "+teeth+" teeth "+bore+" mm bore",
                                "The "+teeth+" tooth "+kind.ToLowerInvariant()+" fits a "+bore+" mm shaft. "+
                                (kind=="Idler gear"?"A sleeve lets the gear spin independently.":kind=="Timing pulley"?"The side flanges keep the belt centred.":kind=="Compound gear"?"Both wheels turn together on the same hub.":"A collar holds the hub axially."),
                                d=>d.Toothed(kind,teeth,bore));
                foreach(var kind in new[]{"Conveyor roller","Flanged roller","Rubber roller","Guide wheel"})
                    foreach(int width in new[]{20,30,40,60,80})
                        foreach(int diameter in new[]{32,48,60})
                            add(kind+" "+diameter+" x "+width+" mm",
                                "The "+diameter+" mm roller turns around a fixed axle. The two bushes support a "+width+" mm running surface.",
                                d=>d.Roller(kind,diameter,width));
                foreach(var kind in new[]{"Pipe union","Hose reducer","Flanged joint","Compression fitting"})
                    foreach(int inlet in new[]{24,28,32,36})
                        foreach(int outlet in new[]{8,12,16,20})
                            add(kind+" "+inlet+" to "+outlet+" mm",
                                "The fitting joins "+inlet+" and "+outlet+" mm bores. Follow the tapered bore through the reducer to see the change in flow area.",
                                d=>d.Coupling(kind,inlet,outlet));
                return items;
            }
            private static string ModelKey(string value)
            {
                var q=Regex.Replace(value.Trim().ToLowerInvariant().Replace('×','x'),@"(?<=\d) ?(?:by|x) ?(?=\d)"," x ");
                q=Regex.Replace(q,@"\bmillimet(?:res|ers)\b","mm");
                switch(q)
                {
                    case "pen":case "click pen":case "biro":case "ballpoint pen":case "retractable pen":case "ball point pen":return "mechanical pen";
                    case "propelling pencil":case "clutch pencil":return "mechanical pencil";
                    case "aeroplane jet engine":case "turbo fan":case "jet engine":case "airplane engine":case "aeroplane turbine":
                    case "aircraft engine":case "plane engine":case "airliner engine":case "turbofan":case "turbofan engine":case "jet turbine":
                    case "air plane engine":case "aero plane engine":case "aircraft jet engine":case "jet engines":case "airplane jet engine":
                    case "turbofan jet engine":case "turbo fan engine":case "jet motor":case "jet turbine engine":return "aeroplane engine";
                    case "turbojet engine":case "turbo jet engine":return "turbojet";
                    case "turboprop engine":case "turbo prop engine":return "turboprop";
                    case "screwdriver":return "precision screwdriver";
                    case "nut and bolt":case "bolt":case "bolt assembly":return "hex bolt";
                }
                return q;
            }
            internal static string[] Browse(string filter,IEnumerable<string> catalogue)
            {
                string q=ModelKey(filter);
                if(q.Length==0)return catalogue.ToArray();
                string section=Regex.IsMatch(q,@"^(?:aviation|planes|aircraft|airplanes|aeroplanes|(?:aircraft|air ?plane|aero ?plane|plane|jet) (?:components|parts|systems))$")?"Aircraft":
                    Regex.IsMatch(q,@"^(?:automotive|cars|vehicles|(?:automobile|vehicle|auto|car) (?:components|parts|systems))$")?"Cars":
                    q=="everyday" || q=="everyday objects"?"Everyday":q=="components"?"Components":q=="3d studies"?"3D studies":null;
                if(section!=null)return catalogue.Where(name=>SectionOf(name)==section).ToArray();
                int x,z;
                var sized=LookupSize(q,out x,out z);
                if(sized!=null)return new[]{sized.Title(x,z)};
                StudyGrid direct;
                string preferred=MatchStudy(q,out direct)?direct.Usual:null;
                string[] words=q.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                Func<string,bool> contains=name=>{
                    foreach(var word in words)
                        if(name.IndexOf(word,StringComparison.OrdinalIgnoreCase)<0)return false;
                    return true;
                };
                var order=StringComparer.OrdinalIgnoreCase;
                var choices=new List<string>();
                if(preferred!=null)choices.Add(preferred);
                var results=catalogue.Where(contains).ToArray();
                choices.AddRange(results.Where(name=>order.Equals(name,q)));
                if(preferred==null && surfaces.Value.ContainsKey(SurfaceAlias(q)))
                    choices.Add(SurfacePrefix+surfaces.Value[SurfaceAlias(q)].Title);
                choices.AddRange(Studies.Value.Where(p=>contains(p.Key)).Select(p=>p.Value).Distinct().OrderBy(m=>m.Name.Length).Select(m=>m.Usual));
                choices.AddRange(results);
                if(q=="aeroplane engine")
                {
                    choices.AddRange(catalogue.Where(name=>SectionOf(name)=="Aircraft" &&
                        Regex.IsMatch(name,@"(?i)\b(?:turbojet|turboprop|turboshaft|compressor|ducted fan|jet fan|turbine|combustion|afterburner|engine|stator|combustor|bypass duct|thrust reverser)\b")));
                }
                // A partial dimension such as "mouse 115" is meaningful even
                // when it doesn't match the single size on the first page.
                var partial=Regex.Match(q,@"^(.+?) ([0-9]{1,5})(?: x(?: [0-9]{0,5})?)?$");
                if(partial.Success && MatchStudy(partial.Groups[1].Value,out direct))
                {
                    var tail=q.Substring(partial.Groups[1].Length);
                    choices.AddRange(direct.Sizes().Where(n=>n.Substring(direct.Name.Length).StartsWith(tail,StringComparison.OrdinalIgnoreCase)));
                }
                return choices.Distinct(order).ToArray();
            }
            private static Demo CatalogueModel(string name)
            {
                if(String.IsNullOrWhiteSpace(name)||name.Length>76)return null;
                string key=ModelKey(name);
                StudyGrid family;
                if(MatchStudy(key,out family))return family.Create(family.Length,family.Width);
                int x,z;
                family=LookupSize(key,out x,out z);
                if(family!=null)return family.Create(x,z);
                var models=Catalogue.Value;
                Func<Demo> exact;
                if(models.TryGetValue(key,out exact))return exact();
                // Accept size-first fastener requests without admitting arbitrary
                // text into captions or creating unbounded geometry.
                var size=Regex.Match(key,@"^m(\d{1,2})(?: x (\d{2})(?: mm)?)? (.+)$");
                if(size.Success)key=size.Groups[3].Value+" M"+size.Groups[1].Value+(size.Groups[2].Success?" x "+size.Groups[2].Value:"");
                foreach(string suffix in new[]{""," M6 x 30"," x 30"," 24 teeth 8 mm bore"," 48 x 40 mm"," 32 to 16 mm"})
                    if(Catalogue.Value.TryGetValue(key+suffix,out exact))return exact();
                return null;
            }
            private void Pen(int kind)
            {
                bool tool=kind>=4;
                float r=tool?7:kind==1?4:5;
                Profile(tool?"Chuck":"Tapered nose",-58,-75,1.35f,-53,1.35f,-53,r,-60,r,-75,2);
                Ring(tool?"Tool body":"Barrel",0,-53,54,r-1,r);
                Ring(tool?"Knurled grip":"Grip",-42,-49,-23,r,r+1);
                // Nested parts would disappear inside the barrel if exploded
                // only along the shaft. Lift the shell clear of the cartridge.
                travel[1]+=new Vector3(0,32,0);
                if(tool)
                {
                    Ring(kind==4?"Hex drive bit":"Drill",-90,-92,-61,0,1.3f,kind==4?6:32);
                    Ring("Split collet",-71,-61,-43,0,1.25f,8);
                    Ring("Spindle",28,-43,57,0,3);
                    Ring("Bearing",50,54,57,3,6);
                    Ring("Palm cap",68,57,66,0,9);
                }
                else if(kind<2)
                {
                    Ring(kind==1?"Lead":"Tip",-107,-79,-60,0,kind==1?.35f:1);
                    Ring(kind==1?"Lead guide":"Ball socket",-82,-77,-60,kind==1?.35f:1,1.25f);
                    Ring("Return spring seat",-35,-57,-54,1.35f,2.45f);
                    Ring(kind==1?"Lead tube":"Ink refill",23,-54,50,0,1.3f);
                    ReturnSpring();
                    travel[6]+=new Vector3(0,-12,0);
                    travel[7]+=new Vector3(0,-12,0);
                    Ring("Cam follower",52,50,57,0,2.3f,8);
                    Ring("Collar",71,54,60,2.3f,r);
                    Ring("Push button",88,57,68,0,2.25f);
                }
                else
                {
                    if(kind==2)Profile("Nib",-84,-83,0,-68,0,-68,1.2f,-74,1.1f);
                    else Ring("Ball",-83,-77,-74,0,1);
                    Ring("Ink feed",-36,kind==2?-68:-74,-53,0,1.2f);
                    Ring("Cartridge",34,-53,36,0,3.5f);
                    Ring("Tail plug",68,54,60,0,r);
                    Ring("Cap",-118,-87,-54,r+.12f,r+1.2f);
                    Ring("Cap seal",-140,-89,-87,0,r+1.2f);
                }
            }
            private void ReturnSpring()
            {
                // Sweep a round wire in an orthonormal frame along the helix,
                // then seal its two ends so the section can be inspected.
                var spring=new Part("Return spring");
                parts.Add(spring);travel.Add(new Vector3(-25,0,0));
                const int slices=24, turns=9, edges=8;
                const float coil=1.85f, wire=.24f;
                int start=vertices.Count;
                for(int i=0;i<=slices*turns;i++)
                {
                    double angle=2*Math.PI*i/slices;
                    float c=(float)Math.Cos(angle),s=(float)Math.Sin(angle);
                    var centre=new Vector3(-52+i/(float)slices,coil*c,coil*s);
                    var radial=new Vector3(0,c,s);
                    var tangent=new Vector3((float)(.5/Math.PI),-coil*s,coil*c);
                    var side=Vector3.Normalize(Vector3.Cross(tangent,radial));
                    for(int k=0;k<edges;k++)
                    {
                        double around=2*Math.PI*k/edges;
                        vertices.Add(centre+wire*((float)Math.Cos(around)*radial+(float)Math.Sin(around)*side));
                        if(i==0)continue;
                        int a=start+(i-1)*edges+k,b=start+(i-1)*edges+(k+1)%edges;
                        Quad(spring,a,a+edges,b+edges,b);
                    }
                }
                int end=vertices.Count-edges;
                for(int k=1;k<edges-1;k++)
                {
                    spring.Faces.Add(new Triangle(start,start+k+1,start+k));
                    spring.Faces.Add(new Triangle(end,end+k,end+k+1));
                    faces+=2;
                }
            }
            // Three swept cross sections form each vane. Orient each solid
            // independently so the back surfaces remain visible when orbiting.
            private void Rotor(string title,float x,float dx,float inner,float outer,int count,float chord,float twist,float bore=4)
            {
                int start=parts.Count;
                Ring(title,dx,x-chord*.5f,x+chord*.5f,bore,inner,48);
                var part=parts[start];
                for(int i=0;i<count;i++)
                {
                    int begin=vertices.Count;
                    for(int j=0;j<=2;j++)
                    {
                        float t=j*.5f, radius=inner+(outer-inner)*t;
                        double phase=2*Math.PI/count*(i+twist*t*t);
                        double half=Math.PI/count*(.20+.08*t);
                        for(int k=0;k<4;k++)
                        {
                            double angle=phase+((k==1||k==2)?half:-half);
                            float sweep=((k==1||k==2)?1:-1)*twist*.34f;
                            float axial=x+chord*((k>=2?.32f:-.32f)+.16f*t+sweep);
                            vertices.Add(new Vector3(axial,radius*(float)Math.Cos(angle),radius*(float)Math.Sin(angle)));
                        }
                    }
                    Quad(part,begin,begin+1,begin+2,begin+3);
                    Quad(part,begin+8,begin+11,begin+10,begin+9);
                    for(int j=0;j<2;j++)for(int k=0;k<4;k++)
                    {
                        int a=begin+4*j+k,b=begin+4*j+(k+1)%4;
                        Quad(part,a,a+4,b+4,b);
                    }
                }
            }
            private void Quad(Part p,int a,int b,int c,int d)
            {
                p.Faces.Add(new Triangle(a,c,b));p.Faces.Add(new Triangle(a,d,c));faces+=2;
            }
            // Compact two-spool teaching model. Pull the covers and fuel
            // system radially away from the axis when the rotors separate.
            private void BypassEngine()
            {
                Ring("Main shaft",33,-78,73,0,3.9f);
                Ring("Compressor drive",-14,-42,37,4.05f,5.45f);
                Scatter(-8,-52,-9);
                Profile("Spinner",-145,-96,0,-78,0,-78,12,-85,10.5f,-92,5);
                Profile("Inlet lip",-161,-91,48,-85,47.8f,-85,53,-88,53,-90,52);
                Rotor("Fan",-70,-113,12,47,22,13,.43f);
                Profile("Fan shroud",0,-84.9f,48,-49,48,-48,52.9f,-84.9f,53);
                Scatter(-64,78,-3);
                Rotor("Booster",-55,-82,11,28.6f,18,8,.32f);
                Ring("Forward bearing",-65,-50,-44,4,10,32);
                Profile("Splitter",-81,-60,30,-52,29,-48,31,-48,34,-55,32.3f);
                Rotor("Bypass guide vanes",-43,-57,35,46.5f,24,8,-.32f,34);
                Profile("Bypass duct",0,-48,47.75f,-12,43,6,38,7,40,-14,47,-48,52.8f);
                Scatter(-17,-82,4);
                int group=parts.Count;
                for(int i=0;i<6;i++)
                {
                    float angle=(float)(i*Math.PI/3),y=(float)Math.Cos(angle),z=(float)Math.Sin(angle);
                    Bar("Bypass struts",new Vector3(-30,y*31,z*31),new Vector3(-26,y*44.3f,z*44.3f),
                        1.35f,5.7f,Vector3.Zero,.75f);
                }
                JoinFrom(group); Scatter(-24,51,26);
                Profile("Compressor casing",0,-47.9f,30,-25,27,0,24,0,27,-22,30,-47.9f,34);
                Scatter(19,81,-30);
                for(int i=0;i<4;i++)Rotor(i%2==0?"Compressor stage "+(i/2+1):"Stator "+(i/2+1),
                    -38+10*i,-51+17*i,13+i,28-i*1.6f,16+i*2,7,i%2==0?.36f:-.3f,5.55f);
                Ring("Diffuser",15,-3,.7f,13,23,36);
                Profile("Combustor",31,1,14,25,13,25,22,14,26,1,24);
                Profile("Combustor liner",0,2,11.7f,24,10.9f,24,12.6f,2,13.65f);
                Scatter(32,-48,14);
                Ring("Fuel manifold",0,4,7,29,30.3f);
                Scatter(31,46,21);
                group=parts.Count;
                for(int i=0;i<12;i++)
                {
                    int start=vertices.Count,part=parts.Count;
                    Post("Fuel nozzles",5.5f,26.98f,0,3.9f,.46f,1.25f,0,12);
                    TurnBank(start,part,(float)(i*Math.PI/6),Vector3.Zero);
                }
                JoinFrom(group);Scatter(31,48,-21);
                Rotor("Turbine guide vanes",27.6f,47,13,22.4f,24,4,-.2f,5.55f);
                Rotor("High pressure turbine",34,62,12,22,25,8,-.38f,5.55f);
                Rotor("Low pressure turbine",46,84,10,24,21,10,-.34f);
                Ring("Aft bearing",98,52.3f,58,4,8,32);
                Profile("Exhaust nozzle",137,26,25,47,26,79,20,80,23,48,29,26,28);
                Profile("Tail cone",111,58.2f,4,73,4,73,0,92,0,65,10,58.2f,10);
            }

            private void Turbine(int kind)
            {
                if(kind==0){BypassEngine();return;}
                bool fan=kind==4;
                bool shortFan=kind==4;
                bool prop=kind==2;
                float far=shortFan?-20:76;
                Ring("Main shaft",125,prop?-90:-78,far,0,4);
                if(!prop)Profile("Spinner",-200,-96,0,-78,0,-78,12,-85,10,-92,5);
                else
                {
                    Profile("Propeller cone",-260,-104,0,-90,0,-90,12,-99,8);
                    Ring("Reduction hub",-152,-60,-45,4,18);
                }
                Rotor(prop?"Propeller":fan?"Fan":"Inlet rotor",-70,-168,12,prop?80:fan?47:29,prop?6:fan?21:16,14,.35f);
                if(fan)Profile("Fan shroud",-104,-87,48,-48,48,-22,43,-20,47,-50,53,-84,53);
                if(shortFan)
                {
                    Rotor("Outlet stator",-43,-45,14,44,11,12,-.4f);
                    Profile("Tail cone",54,-34,4,-20,4,-20,8,-34,14);
                    return;
                }
                Profile("Compressor casing",-76,-51,30,-25,27,0,24,0,27,-22,30,-51,34);
                for(int i=0;i<4;i++)Rotor(i%2==0?"Compressor stage "+(i/2+1):"Stator "+(i/2+1),
                    -38+10*i,-54+24*i,13+i,28-i*1.6f,16+i*2,7,i%2==0?.36f:-.3f);
                if(kind==3)
                {
                    for(int i=0;i<3;i++)Rotor("High pressure stage "+(i+1),8+13*i,49+25*i,17+i,23,26+i*2,10,.25f);
                    Ring("Output bearing",150,50,64,4,16);
                    Ring("Outlet sleeve",197,0,65,24,28);
                }
                else
                {
                    Profile("Combustor",67,1,14,27,13,27,22,14,26,1,24);
                    Rotor("High pressure turbine",34,100,12,22,25,9,-.38f);
                    Rotor("Low pressure turbine",47,139,10,24,21,10,-.34f);
                    Profile("Exhaust nozzle",202,28,25,47,26,79,20,80,23,48,29,28,28);
                    Profile("Tail cone",168,54,4,76,4,76,0,92,0,65,10,54,10);
                }
            }
            private void Fastener(string kind,int d,int length)
            {
                float r=d*.5f, edge=d*.96f, h=d*.7f;
                switch(kind)
                {
                    case "Hex bolt":Ring("Hex head",-d*5,-h,0,0,edge,6);break;
                    case "Square head bolt":Ring("Square head",-d*5,-h,0,0,d*1.12f,4);break;
                    case "Cap screw":
                        Ring("Socket",-d*5,-d,-h*.3f,r*.60f,d*.82f);
                        Ring("Head base",-d*2,-h*.3f,0,0,d*.82f);break;
                    case "Button screw":
                        Profile("Button head",-d*5,-h,0,0,0,0,edge,-h*.3f,edge,-h*.8f,edge*.72f,-h,edge*.35f);break;
                    case "Flange bolt":
                        Ring("Hex head",-d*5,-d,-d*.22f,0,edge,6);
                        Ring("Flange",-d*2,-d*.22f,0,0,d*1.23f);break;
                    case "Thumb screw":
                        Revolve("Knurled dial",new Vector3(-d*5,0,0),Vector3.Zero,80,d*.1f,-d,0,0,0,0,d*1.5f,-d,d*1.5f);break;
                    case "Shoulder bolt":
                        Ring("Shoulder",-d*2,0,length*.35f,r,r*1.24f);
                        Ring("Head",-length*.5f-d*5,-d,0,0,edge);break;
                    case "Eye bolt":
                        int start=vertices.Count;
                        Ring("Eye",-d*6,-r,r,d*.92f,d*1.5f);
                        for(int i=start;i<vertices.Count;i++)
                        {
                            Vector3 p=vertices[i];
                            vertices[i]=new Vector3(p.Y-d*1.5f,-p.X,p.Z);
                        }
                        break;
                    default:Ring("Anchor nut",-d*5,-d*.85f,0,r,d,6);break;
                }
                Ring("M"+d+" shank",0,kind=="Stud"?-d:0,length,0,r);
                Ring("Washer",d*3,length-d*1.3f,length-d*1.1f,r+.12f,edge*1.18f);
                Ring("Lock nut",d*6,length-d*1.1f,length-d*.35f,r,edge,6);
                Ring("Lock insert",d*8,length-d*.35f,length-d*.13f,r,r*1.45f);
            }
            private void Toothed(string kind,int teeth,int bore)
            {
                float root=teeth-1, hole=bore*.5f;
                bool timing=kind=="Timing pulley",idler=kind=="Idler gear";
                float hub=hole+(idler?2:0);
                Ring("Shaft",-70,-24,24,0,hole);
                Ring("Rear stop",-36,-13,-6,hole,hole+3);
                if(idler)Ring("Sleeve",-14,-6,6,hole,hub);
                if(timing)Ring("Rear flange",-17,-6,-4,hole,root+4);
                Revolve(timing?"Toothed belt drum":"Gear "+teeth+"T",Vector3.Zero,Vector3.Zero,teeth*4,timing?1:2,
                    -4,hub,4,hub,4,root,-4,root);
                if(timing)Ring("Front flange",17,4,6,hole,root+4);
                if(kind=="Compound gear")
                {
                    float tip=teeth*.5f+4;
                    Revolve("Secondary gear",new Vector3(23,0,0),Vector3.Zero,(teeth/2+4)*4,2,4,hole,11,hole,11,tip-1,4,tip-1);
                }
                Ring("Collar",42,kind=="Compound gear"?11:6,17,hole,hole+3);
            }
            private void Roller(string kind,int diameter,int width)
            {
                float edge=width*.5f,r=diameter*.5f,d=diameter*.16f;
                Ring("Axle",-2*width,-edge-12,edge+12,0,d);
                Ring("Left bush",-width,-edge,-edge+7,d,d+3);
                Ring("Right bush",width,edge-7,edge,d,d+3);
                switch(kind)
                {
                    case "Conveyor roller":
                        Ring("Drum",0,-edge,edge,d+3,r);break;
                    case "Flanged roller":
                        Profile("Flanged rim",0,-edge,d+3,edge,d+3,edge,r+4,edge-3,r+4,edge-3,r,-edge+3,r,-edge+3,r+4,-edge,r+4);break;
                    case "Rubber roller":
                        Ring("Steel core",0,-edge,edge,d+3,r-4);Ring("Rubber sleeve",width*2,-edge,edge,r-4,r);break;
                    default:Profile("V groove rim",0,-edge,d+3,edge,d+3,edge,r,6,r,0,r-4,-6,r,-edge,r);break;
                }
                Ring("Lock ring",width*3,edge,edge+2,d,d+4);
            }
            private void Coupling(string kind,int inlet,int outlet)
            {
                float a=.5f*inlet,b=.5f*outlet;
                Ring("Inlet pipe",-52,-50,-15,a,a+3);
                Ring("Inlet seal",-26,-15,-13,a,a+3);
                Profile("Reducer",0,-13,a,-10,a,10,b,13,b,13,b+3,10,b+3,-10,a+3,-13,a+3);
                Ring("Outlet seal",25,13,15,b,b+3);
                Ring("Outlet tube",50,15,50,b,b+3);
                switch(kind)
                {
                    case "Pipe union":
                        Ring("Union nut",-85,-24,-10,a+3,a+9,6);
                        Ring("Tightening flats",85,10,24,b+3,b+8,6);break;
                    case "Hose reducer":
                        for(int i=0;i<3;i++)
                        {
                            float x=19+i*9;
                            Profile("Hose barb "+(i+1),75+i*18,x,b+3,x+7,b+3,x,b+5);
                        }
                        break;
                    case "Flanged joint":
                        Ring("Front flange",-84,-22,-15,a+3,a+12);
                        Ring("Mating flange",-50,-13,-10,a+3,a+12);break;
                    default:
                        Profile("Ferrule",73,13,b+3,21,b+3,14,b+6,13,b+6);
                        Ring("Compression nut",90,11,26,b+6,b+11,6);break;
                }
            }
        }
    }
}
