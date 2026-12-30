using System;
using System.Numerics;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            // These are sectional teaching studies. The two dimensions scale
            // the envelope. They are neither production clearances nor ratings.
            private const string TransportRows=@"
V6 engine/v6/v six/v six engine/six cylinder v engine/v 6/v-6/v-6 engine/v 6 engine/v6 car engine|t_vsix|582|640|Two banks of three cylinders share a crankshaft. The heads lift clear so you can see the pistons between them.
V8 engine/v8/v eight/v eight engine/eight cylinder engine/v 8/v-8/v-8 engine/v 8 engine/v8 motor/v8 car engine/v eight motor/8 cylinder engine|t_veight|736|684|Four cylinders sit in each bank. Follow a piston down its connecting rod to see how it drives the shared crank.
V10 engine/v10/v ten/v ten engine/ten cylinder engine/v 10/v-10/v-10 engine/v 10 engine/10 cylinder engine|t_vten|840|716|The two banks have five cylinders each. The cutaway exposes the offset crank throws between the bearing supports.
V12 engine/v12/v twelve/v twelve engine/twelve cylinder engine/v 12/v-12/v-12 engine/v 12 engine/12 cylinder engine|t_vtwelve|956|745|Twelve cylinders share six crank throws. The heads and separate cylinder sleeves lift out along the two bank angles.
Flat four engine/boxer engine/flat four/boxer four/horizontally opposed engine/boxer 4 engine/boxer four engine|t_boxer|504|794|Opposing cylinders lie on either side of the crankcase. The low profile comes from laying the cylinders horizontally.
Inline six engine/straight six/straight 6/inline six/inline 6/i6/straight 6 engine/inline 6 engine/i6 engine/six cylinder engine|t_straight|812|397|A single row of six pistons runs along one crankshaft. Lift away the head and sleeves to inspect the crank throws.
Single cylinder engine/single cylinder/four stroke engine/4 stroke engine/four stroke/one cylinder engine/single-cylinder engine|t_single|328|255|The cylinder guides one piston. Its wrist pin lets the connecting rod pivot as the crank turns.
Cylinder head/engine head/cylinder heads|t_head|516|244|The head sits above the block. Lift the cover to see the cam drive and the paired rows of valve stems.
Cylinder block/engine block/short block/engine cylinder block|t_block|574|283|The cylinder liners locate the pistons above the crankcase. The lower bearing supports hold the crankshaft on its axis.
Rocker cover/valve cover/cam cover/cylinder head cover|t_cover|493|179|A gasket seals the perimeter of the cover. The cap gives access to the oil filler.
Oil pan/sump/oil sump|t_sump|430|315|The lower tray stores oil. The baffle limits slosh and a drain plug lets oil out at the low point.
Inlet manifold/intake manifold/induction manifold/intake plenum/air intake manifold|t_inlet|492|270|Air flows from the throttle through a shared plenum and out along four separate runners.
Throttle body/throttle valve/butterfly valve/engine throttle/throttle butterfly|t_throttle|132|118|A flat butterfly turns on a cross shaft to change the inlet area. The small side housing contains the drive.
Supercharger/roots blower/roots supercharger|t_blower|408|285|The belt pulley drives two synchronised rotors. This sectional view separates the two rotor packs and their timing gears.
Fuel rail/injector rail/fuel injection rail|t_rail|455|82|The common tube supplies four injectors. The end fitting connects the rail to the supply line.
Fuel pump/petrol pump/in tank pump|t_fuel|211|86|Fuel enters the strainer before reaching the motor-driven impeller. The outlet sits at the opposite end.
Water pump/coolant pump/engine water pump|t_water|148|151|A pulley drives the impeller through a sealed shaft. The inlet feeds the centre and coolant exits at the rim.
Oil pump/engine oil pump|t_oil|127|159|Two driven gears carry oil between the inlet and outlet. Remove the cover to see their relationship to the housing.
Coolant thermostat/engine thermostat/thermostat|t_thermo|91|78|The valve disc changes the coolant path as the central wax capsule expands against its return spring.
Radiator fan/cooling fan/engine fan/rad fan/engine cooling fan|t_radfan|129|483|A shroud directs air through the core. The motor turns the blades inside a fixed support ring.
Timing belt/cam belt/cambelt/timing drive/engine timing belt|t_timing|328|92|A toothed belt couples crank and cam pulleys. In this simplified layout the larger cam pulley turns more slowly.
Timing chain/cam chain/engine timing chain|t_chain|307|77|The chain links the crank and cam sprockets. A curved guide supports the return side.
Starter motor/car starter/engine starter|t_starter|283|135|The solenoid moves the drive pinion into engagement before the starter turns the flywheel.
Distributor/ignition distributor|t_dist|202|125|The drive turns the rotor beneath a cap. Its position selects a plug lead on a distributor ignition system.
Ignition coil/coil pack/spark coil|t_coil|161|81|The coil surrounds a central core. The high-voltage end connects to the plug through the insulated boot.
Air intake/intake duct/cold air intake|t_airbox|405|183|The bellmouth leads into a filter housing. A narrower tube carries filtered air to the engine.
Oxygen sensor/o2 sensor/lambda sensor/lambda probe|t_oxygen|136|43|A perforated guard protects the sensing tip in the exhaust. The cable exits from the insulated end.
Differential/diff/car differential/rear differential/final drive/diff unit/rear diff/diff assembly|t_diff|361|327|The input pinion turns a crown wheel. Inside the carrier the small gears let the two outputs turn at different speeds.
Universal joint/u joint/uj/ujoint/propshaft joint/u-joint|t_ujoint|155|109|The two yokes hinge on perpendicular axes of a central cross. This lets the shafts run at an angle.
CV joint/constant velocity joint/cv axle/cv axle joint|t_cv|202|133|Balls run between the inner race and the outer housing. A cage keeps them in position as the joint turns.
Rear axle/live axle/car axle/axle|t_axle|1566|258|Two half shafts run out from the centre housing. Wheel flanges attach at the ends of the axle tubes.
Clutch plate/friction disc/clutch disc/driven plate/clutch disk/clutch friction plate|t_disc|53|249|Friction linings grip both sides of the drive plate. Springs near the hub soften sudden changes in torque.
Torque converter/automatic torque converter|t_converter|183|312|The impeller moves fluid towards the turbine. The stator between them redirects the returning flow.
Gear lever/gear selector/gear stick/gear shifter/gearshift/shifter/stick shift/shift lever|t_shifter|208|172|The knob moves the shaft about a pivot. The lower arm transfers that movement to the selector linkage.
Gear synchroniser/synchronizer/synchro/synchromesh/gear synchronizer|t_sync|65|131|The sliding sleeve engages the selected gear after the cone ring brings the speeds closer together.
Brake pads/brake pad/disc pads|t_pads|146|54|Each pad has a backing plate, a damping shim and friction material. The friction faces point towards the brake disc.
Brake shoes/drum brake shoes/brake shoe|t_shoes|224|58|Curved linings sit outside the shoes. The wheel cylinder pushes the shoes apart against the inside of the drum.
Master cylinder/brake master cylinder|t_master|275|118|Two pistons serve separate hydraulic circuits. The reservoir above supplies the fluid.
Brake booster/brake servo/vacuum servo|t_servo|206|259|The diaphragm divides the casing into chambers. A pressure difference assists the central pushrod.
ABS module/abs pump/abs unit/antilock braking system/anti lock brakes/anti lock brake module|t_abs|252|197|The hydraulic block holds separate valves for the wheel circuits. The return pump sits beside the controller.
Steering column/steering shaft|t_column|706|123|The steering shaft turns in its outer jacket. The sliding section and lower coupling link it to the steering gear.
Track rod/tie rod/track rod end/steering tie rod|t_trackrod|393|104|A threaded adjuster changes the effective length. The ball end accommodates movement of the steering knuckle.
Ball joint/lower ball joint|t_ball|107|85|The ball stud pivots in a socket liner. A flexible boot helps keep grit away from the joint.
Coil spring/suspension spring/coilover/coil over|t_coilover|546|174|A helical spring sits between the two seats. The damper travels through the centre of the spring.
Leaf spring/leaf springs|t_leaf|1136|132|The curved leaves form a stack. End eyes carry the mounts and a clamp holds the leaves together in the middle.
Anti roll bar/antiroll bar/sway bar/stabiliser bar/arb/stabilizer bar|t_sway|1187|375|The cross bar twists as one wheel moves relative to the other. The end links transfer that movement to the arms.
Suspension upright/steering knuckle/upright|t_knuckle|234|123|The bearing bore supports the hub. The upper and lower lugs connect to the suspension and a side arm accepts steering input.
";
            private static string SideName(int s){return s<0?"Left ":"Right ";}
            private static readonly int[] Both={-1,1};

            // Cylinders and beams share the same closed-face conventions as
            // the original lathe and plate tools. Rotate both mesh and travel.
            private void Post(string name,float x,float y,float z,float h,float bore,float radius,float rise,int count=20)
            {
                int start=vertices.Count;
                Axle(name,0,0,0,h,bore,radius,0,count);
                for(int j=start;j<vertices.Count;j++){
                    var v=vertices[j];vertices[j]=new Vector3(x-v.Y,y+v.X,z+v.Z);
                }
                Scatter(0,rise,0);
            }
            private void Bar(string name,Vector3 a,Vector3 b,float height,float width,Vector3 travelBy,float end=1)
            {
                var u=Vector3.Normalize(b-a);
                var w=Vector3.Normalize(Vector3.Cross(u,Math.Abs(u.Y)<.9f?Vector3.UnitY:Vector3.UnitX));
                var v=Vector3.Cross(w,u);
                int start=vertices.Count;
                Tile(name,0,0,0,(b-a).Length(),height,width,0);
                for(int j=start;j<vertices.Count;j++){
                    var p=vertices[j];
                    float f=1+(end-1)*(p.X/(b-a).Length()+.5f);
                    vertices[j]=(a+b)*.5f+u*p.X+f*(v*p.Y+w*p.Z);
                }
                travel[travel.Count-1]=travelBy;
            }
            private void TurnBank(int start,int index,float angle,Vector3 centre)
            {
                var rotation=Matrix4x4.CreateRotationX(angle);
                for(int j=start;j<vertices.Count;j++)vertices[j]=centre+Vector3.Transform(vertices[j],rotation);
                for(int j=index;j<travel.Count;j++)travel[j]=Vector3.Transform(travel[j],rotation);
            }
            private void WheelTeeth(string name,float x,float y,float z,float thickness,float r,int teeth,float dx)
            {
                Revolve(name,new Vector3(dx,0,0),new Vector3(x,y,z),teeth*4,r*.1f,
                    -thickness/2,r*.26f,thickness/2,r*.26f,thickness/2,r,-thickness/2,r);
            }
            private void Spring(string name,float from,float to,float radius,float wire,int turns,float move)
            {
                // A continuous, capped helix. Every cross section faces along
                // the tangent of the projected circle rather than along X.
                int first=vertices.Count,steps=turns*16,n=8;
                var p=new Part(name);parts.Add(p);travel.Add(new Vector3(move,0,0));
                for(int i=0;i<=steps;i++){
                    double a=i*Math.PI/8;
                    for(int j=0;j<n;j++){
                        double b=j*2*Math.PI/n;
                        double r=radius+wire*Math.Sin(b);
                        vertices.Add(new Vector3(from+(to-from)*i/steps+wire*(float)Math.Cos(b),
                            (float)(r*Math.Cos(a)),(float)(r*Math.Sin(a))));
                    }
                    if(i==0)continue;
                    for(int j=0;j<n;j++){
                        int ix=first+(i-1)*n,lo=ix+j,hi=ix+(j+1)%n;
                        Quad(p,lo,lo+n,hi+n,hi);
                    }
                }
                int last=first+steps*n;
                for(int j=1;j<n-1;j++){
                    p.Faces.Add(new Triangle(first,first+j+1,first+j));
                    p.Faces.Add(new Triangle(last,last+j,last+j+1));
                    faces+=2;
                }
            }
            // Place an open-bored pipe along two endpoints using a local
            // right-handed frame. Each segment is still a closed metal solid.
            private void Tube(string label,Vector3 a,Vector3 b,float inner,float outer,Vector3 direction)
            {
                var x=Vector3.Normalize(b-a);
                var z=Vector3.Normalize(Vector3.Cross(x,Math.Abs(x.Y)<.95f?Vector3.UnitY:Vector3.UnitX));
                var y=Vector3.Cross(z,x);
                int begin=vertices.Count;
                Axle(label,0,0,0,(b-a).Length(),inner,outer,0,14);
                for(int j=begin;j<vertices.Count;j++){
                    var p=vertices[j];vertices[j]=(a+b)*.5f+x*p.X+y*p.Y+z*p.Z;
                }
                travel[travel.Count-1]=direction;
            }

            private void BankHardware(string prefix,int side,int n,float pitch)
            {
                // Valve timing, finned covers and the individual ignition
                // points follow the bank angle with the head and liners.
                int start=parts.Count;
                for(int j=-1;j<=1;j++)Tile(prefix+"cover ribs",0,49,j*5.25f,77,1.2f,1.55f,110);
                JoinFrom(start);
                start=parts.Count;
                for(int i=0;i<n;i++)
                {
                    float x=(i-(n-1)*.5f)*pitch+side*1.5f;
                    Post(prefix+"spark plugs",x,47,side*2.5f,13,.32f,1.32f,130,12);
                }
                JoinFrom(start);
                Axle(prefix+"camshaft",2,42.75f,0,89,0,1.65f,0,16);Scatter(48,82,0);
                WheelTeeth(prefix+"cam sprocket",45,42.75f,0,3,6.6f,15,70);
                start=parts.Count;
                for(int j=0;j<6;j++){
                    double a=j*Math.PI/3;
                    Axle(prefix+"sprocket bolts",46.95f,42.75f+4.25f*(float)Math.Cos(a),
                        4.25f*(float)Math.Sin(a),.85f,0,.82f,88,6);
                }
                JoinFrom(start);
                start=parts.Count;
                for(int i=0;i<n;i++){
                    float x=(i-(n-1)*.5f)*pitch+side*1.5f;
                    Tube(prefix+"exhaust runners",new Vector3(x,38.5f,11.3f*side),
                        new Vector3(x+3,26.6f,20.7f*side),2.51f,3.1f,new Vector3(0,14,36*side));
                }
                JoinFrom(start);
                Axle(prefix+"exhaust collector",5,23,22*side,86,4,4.85f,0);Scatter(15,9,62*side);
                Axle(prefix+"fuel rail",0,42.4f,-10.2f*side,78,.7f,1.64f,0,16);Scatter(0,54,-9*side);
            }

            private void IntakeAssembly(int n,float pitch,float angle,bool inline)
            {
                float top=inline?36:angle>1?21:48;
                float centre=inline?26:0;
                foreach(int side in Both)
                {
                    if(inline && side>0)continue;
                    int group=parts.Count;
                    for(int i=0;i<n;i++){
                        float x=(i-(n-1)*.5f)*pitch+side*1.5f;
                        var start=Vector3.Transform(new Vector3(x,38.5f,-11.1f*side),Matrix4x4.CreateRotationX(angle*side));
                        var target=new Vector3(x-3,top-3.4f,centre+side*5.9f);
                        Tube((inline?"":SideName(side))+"intake runners",start,target,2.27f,2.96f,
                            new Vector3(9,57,side*9));
                    }
                    JoinFrom(group);
                }
                BodyLine("Intake plenum",new Vector3(0,83,0),-43,top-2.7f,top+3.4f,4.2f,centre,
                    -37,top-6,top+6,8.1f,centre,32,top-6,top+6,8.1f,centre,42,top-5,top+5,5.8f,centre);
                Axle("Throttle body",46,top,centre,8,3.9f,5.7f,0);Scatter(60,79,0);
            }

            private void CylinderBanks(string kind)
            {
                int n=kind=="single"?1:kind=="boxer"?2:kind=="vsix"?3:kind=="veight"?4:kind=="vten"?5:6;
                bool inline=kind=="straight"||n==1;
                float r=inline?6.9f:7.6f, angle=inline?0:kind=="boxer"?(float)Math.PI/2:
                    kind=="veight"?.785398f:kind=="vten"?.628319f:.523599f;
                float pitch=84f/n;
                Axle("Crankshaft",0,0,0,100,0,3.7f,-65);
                int at=parts.Count;
                for(int i=0;i<n;i++){
                    float x=(i-(n-1)*.5f)*pitch;
                    Axle("Crank throws",x,0,0,pitch*.62f,3.7f,7,0);
                }
                JoinFrom(at);
                Scatter(0,-32,0);
                Tile("Lower crankcase",0,-10,0,88,6,32,-55,.91f);
                Tile("Oil sump",0,-17,0,81,8,26,-82,1.12f);
                for(int bank=0;bank<(inline?1:2);bank++)
                {
                    int side=bank==0?-1:1;
                    int start=vertices.Count,index=parts.Count;
                    string prefix=inline?"":SideName(side);
                    int group=parts.Count;
                    for(int i=0;i<n;i++){
                        float x=(i-(n-1)*.5f)*pitch+side*1.5f;
                        float lift=(i+bank)%2==0?26:22;
                        Post(prefix+"connecting rods",x,(lift+5)/2,0,lift-9,0,1.65f,12,12);
                    }
                    JoinFrom(group);
                    group=parts.Count;
                    for(int i=0;i<n;i++){
                        float x=(i-(n-1)*.5f)*pitch+side*1.5f;
                        float lift=(i+bank)%2==0?26:22;
                        Post(prefix+"pistons",x,lift,0,8,0,Math.Min(pitch*.32f,r),31);
                    }
                    JoinFrom(group);
                    group=parts.Count;
                    for(int i=0;i<n;i++)
                        Post(prefix+"cylinder liners",(i-(n-1)*.5f)*pitch+side*1.5f,26,0,21,
                            Math.Min(pitch*.32f,r)+.18f,Math.Min(pitch*.45f,r+2.5f),57);
                    JoinFrom(group);
                    Tile(prefix+"cylinder head",0,39,0,85,5,22,77);
                    Tile(prefix+"cam cover",0,45,0,83,7,21,99,.79f);
                    BankHardware(prefix,side,n,pitch);
                    TurnBank(start,index,side*angle,Vector3.Zero);
                }
                IntakeAssembly(n,pitch,angle,inline);
                Ring("Timing pulley",57,43,48.8f,3.7f,12);
                at=parts.Count;
                for(int bolt=0;bolt<6;bolt++){
                    float t=(float)(bolt*Math.PI/3);
                    Axle("Pulley bolts",49.4f,7.1f*(float)Math.Cos(t),7.1f*(float)Math.Sin(t),1.1f,0,1.17f,81,6);
                }
                JoinFrom(at);
                Ring("Flywheel",-39,-50,-44,3.7f,20);
            }
            private void Transport(string k)
            {
                switch(k)
                {
                    case "vsix":case "veight":case "vten":case "vtwelve":case "straight":case "single":case "boxer":
                        CylinderBanks(k);break;
                    case "head":
                        Tile("Head casting",0,0,0,100,18,95,-41);
                        Tile("Head gasket",0,-10,0,99,2,94,-68);
                        foreach(int s in Both)
                        {
                            Axle(SideName(s)+"camshaft",0,31,s*23,99,0,5,0);Scatter(0,43,s*18);
                            int row=parts.Count;
                            for(int j=0;j<4;j++)Post(SideName(s)+"valve stems",j*23-34.5f,17,s*23,16,0,3,19);
                            JoinFrom(row);Scatter(0,21,s*9);
                            WheelTeeth(SideName(s)+"timing sprocket",53,31,s*23,5,18,17,68);
                        }
                        Tile("Valve cover",0,49,0,96,14,86,87,.88f);break;
                    case "block":
                        Tile("Crankcase",0,-21,0,100,29,86,-44,.96f);
                        Axle("Main bearing axis",0,-2,0,99,0,4.4f,-66);
                        foreach(int s in Both){
                            Tile(SideName(s)+"water jacket",0,22,s*32,94,43,11,0);Scatter(0,12,s*58);
                            Tile(SideName(s)+"deck edge",0,45,s*31,98,3,17,0);Scatter(0,65,s*29);
                        }
                        for(int i=0;i<4;i++)Post("Liner "+(i+1),i*23-34.5f,25,0,40,8.5f,11,38+i*7,32);
                        break;
                    case "cover":
                        Tile("Cam cover",0,4,0,100,28,100,23,.88f);
                        Tile("Perimeter gasket",0,-12,0,100,3,100,-38);
                        Post("Filler neck",30,22,-12,8,11,14,48);
                        Post("Oil cap",30,30,-12,8,0,16,73,12);
                        for(int i=0;i<4;i++)Tile("Stiffening rib "+(i+1),-10,20,18*i-27,44,4,4,38);break;
                    case "sump":
                        Tile("Lower oil tray",-11,-18,0,75,37,81,-36,1.18f);
                        Tile("Return channel",34,-5,0,30,11,94,-21);
                        Tile("Gasket flange",0,2,0,100,3,100,30);
                        Tile("Baffle plate",-8,6,0,72,2,82,54);
                        Post("Drain seal",-33,-38,20,3,4,8,-58);
                        Post("Drain plug",-33,-43,20,7,0,9,-81,6);break;
                    case "inlet":
                        Axle("Plenum",0,0,-30,92,12,16,0);Scatter(0,27,-34);
                        Axle("Throttle flange",-49,0,-30,5,11,21,-55);
                        Tile("Port flange",0,0,47,96,27,6,0);Scatter(0,0,48);
                        for(int i=0;i<4;i++)CrossWheel("Intake runner "+(i+1),23*i-34.5f,0,15,58,8,10,20);
                        break;
                    case "throttle":
                        Ring("Throttle bore",64,-34,38,37,44);
                        Ring("Inlet flange",-49,-41,-34,37,50);
                        Ring("Manifold flange",92,38,45,37,49);
                        Post("Butterfly spindle",1,0,0,103,0,3,72);
                        Ring("Butterfly disc",-22,-2,1,0,36);
                        Tile("Actuator case",4,57,0,53,11,38,85);break;
                    case "blower":
                        Tile("Lower case",0,-26,0,77,9,100,-52);
                        Tile("Upper case",0,26,0,77,9,100,56);
                        foreach(int s in Both){
                            Axle(SideName(s)+"drive shaft",0,0,s*21,94,0,5,56*s);
                            int row=parts.Count;
                            for(int j=0;j<3;j++){
                                double a=j*2*Math.PI/3+(s<0?.52:0);
                                Axle(SideName(s)+"rotor lobes",1,12*(float)Math.Cos(a),s*21+12*(float)Math.Sin(a),66,0,8.5f,0);
                            }
                            JoinFrom(row);Scatter(0,0,s*42);
                            WheelTeeth(SideName(s)+"timing gear",-39,0,s*21,7,19,18,-67);
                        }
                        Axle("Belt pulley",43,0,-21,10,5,17,92);break;
                    case "rail":
                        Axle("Fuel supply tube",0,0,0,97,5,8,0);Scatter(0,44,0);
                        Axle("Supply fitting",-49,0,0,6,5,13,-50,6);
                        Axle("Pressure regulator",45,0,0,8,8,21,49);
                        for(int i=0;i<4;i++){
                            float x=22*i-33;
                            Post("Injector "+(i+1),x,-24,0,32,2,7,-38);
                            Post("Injector tip "+(i+1),x,-43,0,6,1,4,-74);
                            Post("Inlet seal "+(i+1),x,-10,0,3,7,9,-14);
                        }break;
                    case "fuel":
                        Ring("Strainer",-89,-50,-31,0,27);
                        Ring("Pump casing",26,-31,40,34,40);
                        Ring("Motor armature",4,-17,24,4,21);
                        Ring("Motor shaft",-36,-26,33,0,4);
                        Rotor("Pump impeller",-24,-62,10,32,9,6,.25f);
                        Ring("Outlet cover",58,32,40,6,34);
                        Ring("Outlet fitting",82,40,50,3,8);break;
                    case "water":
                        Ring("Coolant inlet",-92,-50,-26,15,21);
                        Profile("Volute",-62,-26,15,-20,15,-10,42,18,42,18,48,-15,48,-26,22);
                        Rotor("Impeller",0,-24,12,39,8,10,.52f);
                        Ring("Drive spindle",0,-11,49,0,4);
                        Ring("Pump seal",32,15,22,4,15);
                        Ring("Bearing cartridge",51,21,35,4,23);
                        Ring("Belt pulley",84,35,48,4,37);
                        Post("Coolant outlet",0,51,12,20,7,11,53);break;
                    case "oil":
                        Tile("Pump backplate",-24,0,0,12,58,100,0);Scatter(-57,0,0);
                        Tile("Front cover",24,0,0,12,58,100,0);Scatter(58,0,0);
                        foreach(int s in Both){
                            Axle(SideName(s)+"spindle",s<0?-7:0,0,s*23,s<0?86:49,0,5,70*s);
                            WheelTeeth(s<0?"Drive gear":"Idler gear",0,0,s*23,33,21.4f,13,0);Scatter(0,0,s*31);
                        }
                        Post("Pickup pipe",-8,-37,1,22,7,10,-51);break;
                    case "thermo":
                        Ring("Seat",-43,-7,-2,26,49);
                        Ring("Valve plate",-75,-10,-7,6,31);
                        Ring("Pushrod",-98,-45,38,0,5);
                        Profile("Wax capsule",29,-3,5,35,5,35,14,14,18,-3,18);
                        Spring("Return spring",1,38,22,1.7f,6,61);
                        Ring("Bridge",91,41,45,5,27);break;
                    case "radfan":
                        Ring("Fan shroud",72,-31,32,46,50);
                        Rotor("Cooling blades",-12,-47,12,45,9,16,.51f);
                        Ring("Motor",44,1,31,4,13);
                        Axle("Spindle",0,0,0,59,0,4,-76);
                        for(int i=0;i<4;i++){
                            int at=vertices.Count,id=parts.Count;
                            Tile("Support "+(i+1),35,25,0,7,46,5,53);
                            TurnBank(at,id,i*1.5707963f,Vector3.Zero);
                        }break;
                    case "timing":case "chain":
                        bool chain=k=="chain";
                        CrossWheel("Crank sprocket",-34,0,0,65,5,12,-67);
                        CrossWheel("Cam sprocket",22,0,0,65,8,24,48);
                        CrossWheel("Tensioner",-6,-13,0,48,3,6,-43);
                        int belt=parts.Count;
                        for(int i=0;i<2;i++)
                        {
                            float centre=i==0?-34:22,r=i==0?13.5f:25.5f;
                            for(int j=0;j<16;j++)
                            {
                                double angle=(i==0?.5:-.5)*Math.PI+j*Math.PI/16;
                                Func<double,Vector3> pos=t=>new Vector3(centre+r*(float)Math.Cos(t),r*(float)Math.Sin(t),0);
                                Bar(chain?"Chain links":"Timing belt",pos(angle),pos(angle+Math.PI/16),2.6f,chain?28:43,new Vector3(0,0,94));
                            }
                        }
                        foreach(int s in Both)
                            Bar("Belt run",new Vector3(-34,s*13.5f,0),new Vector3(22,s*25.5f,0),2.6f,chain?28:43,new Vector3(0,0,94));
                        JoinFrom(belt);
                        if(chain)Tile("Guide",0,-22,0,34,4,37,-52);
                        break;
                    case "starter":
                        Axle("Motor body",9,0,0,65,27,34,48);
                        Axle("Armature",10,0,0,57,4,24,-28);
                        Axle("Spindle",0,0,0,99,0,4,-64);
                        Axle("Solenoid",4,47,0,48,0,13,0);Scatter(1,49,0);
                        WheelTeeth("Drive pinion",-41,0,0,14,13,11,-96);
                        Ring("End cap",83,42,49,4,34);break;
                    case "dist":
                        Ring("Drive shaft",-75,-50,28,0,5);
                        Ring("Distributor housing",-42,-19,27,29,37);
                        Tile("Rotor arm",14,12,0,9,32,6,0);Scatter(0,48,0);
                        Ring("Distributor cap",49,27,33,0,38);
                        for(int i=0;i<4;i++)
                            Axle("Lead terminal "+(i+1),41,26*(float)Math.Cos(i*Math.PI/2),26*(float)Math.Sin(i*Math.PI/2),16,3,6,84);
                        break;
                    case "coil":
                        Ring("Iron core",-48,-32,29,0,9);
                        Ring("Primary winding",23,-30,22,9,17);
                        Ring("Secondary winding",53,-30,22,18,26);
                        Ring("Insulation",86,-31,25,27,29);
                        Profile("Plug boot",-84,-49,5,-32,5,-32,23,-41,12,-49,12);
                        Tile("Connector",37,0,0,24,29,42,58);break;
                    case "airbox":
                        Profile("Bellmouth",-67,-50,41,-24,23,-24,26,-50,45);
                        Ring("Filter chamber",39,-24,22,36,40);
                        Ring("Filter element",-22,-21,19,19,34);
                        Ring("Outlet tube",88,24,50,15,20);
                        Ring("Outlet plate",61,20,24,15,40);
                        Ring("Inlet seat",-43,-24,-20,22,37);break;
                    case "oxygen":
                        Ring("Ceramic tip",-75,-44,10,0,10);
                        Ring("Guard sleeve",-49,-48,-15,14,21);
                        Ring("Hex shoulder",7,-10,6,10,42,6);
                        Ring("Threaded seat",-22,-22,-10,10,26);
                        Ring("Insulator",35,6,28,5,20);
                        Ring("Signal lead",78,15,50,0,5);break;
                    default:Chassis(k);break;
                }
            }
            private void Chassis(string k)
            {
                switch(k)
                {
                    case "diff":
                        Ring("Differential carrier",0,-28,28,36,40);Scatter(0,47,0);
                        WheelTeeth("Crown wheel",-33,0,0,8,46,30,-71);
                        CrossWheel("Drive pinion",-23,0,49,12,3,14,65);
                        CrossWheel("Cross pin",0,0,0,69,0,4,-47);
                        foreach(int s in Both){
                            Axle(SideName(s)+"half shaft",34*s,0,0,32,0,5,87*s);
                            WheelTeeth(SideName(s)+"sun gear",s*19,0,0,8,19,17,43*s);
                            CrossWheel(SideName(s)+"planet gear",0,0,s*19,9,4,14,38*s);
                        }break;
                    case "ujoint":
                        Post("Vertical trunnion",0,0,0,69,0,7,64);
                        CrossWheel("Horizontal trunnion",0,0,0,65,0,7,-59);
                        foreach(int s in Both){
                            int start=vertices.Count,i=parts.Count;
                            Axle(SideName(s)+"shaft end",s*41,0,0,18,0,17,76*s);
                            Tile(SideName(s)+"yoke",s*29,0,0,7,65,24,0);Scatter(43*s,0,0);
                            foreach(int j in Both){
                                Tile(SideName(s)+(j<0?"first fork":"second fork"),s*13,j*25,0,27,11,19,0);Scatter(33*s,31*j,0);
                                Post(SideName(s)+(j<0?"first cap":"second cap"),0,j*34,0,5,7,12,47*j);
                            }
                            if(s==1)TurnBank(start,i,(float)(Math.PI/2),Vector3.Zero);
                        }break;
                    case "cv":
                        Profile("Outer cup",-58,-44,4,-35,4,-35,39,22,39,22,47,-44,47);
                        Ring("Inner race",44,-20,11,10,23);
                        Ring("Ball cage",60,-13,13,24,31);
                        Ring("Splined shaft",94,-17,50,0,10);
                        for(int i=0;i<6;i++){
                            double theta=2*Math.PI*i/6;float u=(float)Math.Cos(theta),v=(float)Math.Sin(theta);
                            int offset=vertices.Count;
                            Profile("Drive ball "+(i+1),0,-7,0,7,0,6,3.5f,3.5f,6,0,7,-3.5f,6,-6,3.5f);
                            for(int j=offset;j<vertices.Count;j++)vertices[j]+=new Vector3(0,31*u,31*v);
                            Scatter(0,48*u,48*v);
                        }break;
                    case "axle":
                        Profile("Differential housing",0,-11,11,11,11,11,24,6,44,-6,44,-11,24);Scatter(0,47,0);
                        foreach(int s in Both){
                            Axle(SideName(s)+"axle tube",29*s,0,0,36,10,15,34*s);
                            Axle(SideName(s)+"half shaft",24*s,0,0,48,0,8,69*s);
                            Axle(SideName(s)+"drive flange",48*s,0,0,3,8,32,89*s);
                            Axle(SideName(s)+"bearing",43*s,0,0,4,15,20,52*s);
                        }break;
                    case "disc":
                        Ring("Driven plate",0,-5,5,12,48);
                        Ring("Splined hub",-32,-38,38,8,12);
                        foreach(int s in Both)
                            Axle(SideName(s)+"friction lining",13*s,0,0,16,32,50,65*s);
                        for(int i=0;i<4;i++){
                            int start=vertices.Count,index=parts.Count;
                            CrossWheel("Damper spring "+(i+1),0,23,0,15,2,4,0);Scatter(0,47,0);
                            TurnBank(start,index,i*1.5707963f,Vector3.Zero);
                        }break;
                    case "converter":
                        Profile("Converter shell",-80,-50,4,-44,4,-44,44,33,44,33,49,-40,49,-50,36);
                        Rotor("Impeller",-32,-44,14,42,19,11,.42f);
                        Rotor("Stator",0,4,11,26,13,8,-.35f);
                        Rotor("Turbine",25,47,14,42,21,11,-.45f);
                        Ring("Turbine shaft",82,-19,50,0,4);
                        Ring("Front cover",68,34,41,9,49);break;
                    case "shifter":
                        Tile("Mounting bracket",1,-25,0,93,6,96,-57);
                        CrossWheel("Pivot socket",0,0,0,66,12,18,45);
                        CrossWheel("Pivot pin",0,0,0,89,0,11,-63);
                        Post("Gear stick",0,31,0,46,0,5,41);
                        Post("Knob",0,62,0,19,0,13,77);
                        Bar("Selector arm",new Vector3(2,-7,0),new Vector3(46,-17,0),6,6,new Vector3(48,0,0));break;
                    case "sync":
                        WheelTeeth("Dog teeth",-32,0,0,16,39,22,-81);
                        Profile("Balk ring",-38,-21,27,-10,23,-10,32,-21,35);
                        WheelTeeth("Selector hub",11,0,0,36,32,18,27);
                        Ring("Sliding sleeve",73,-10,36,36,47);
                        Ring("Fork groove",104,4,24,47,50);
                        Ring("Output shaft",46,-49,50,0,8);break;
                    case "pads":
                        foreach(int s in Both){
                            string name=s<0?"Inboard ":"Outboard ";
                            Tile(name+"lining",0,0,s*13,85,26,19,0,.91f);Scatter(0,0,27*s);
                            Tile(name+"backplate",0,0,s*27,100,34,8,0);Scatter(0,0,53*s);
                            Tile(name+"shim",0,0,s*33,90,27,3,0);Scatter(0,0,73*s);
                            Tile(name+"wear tab",34,18,s*25,8,8,17,0);Scatter(0,36,63*s);
                        }break;
                    case "shoes":
                        // Arc segments in the drum plane. The two layers keep
                        // independent travel for the shoes and the linings.
                        foreach(int s in Both)
                        for(int layer=0;layer<2;layer++)
                        {
                            int id=parts.Count;
                            for(int i=0;i<12;i++){
                                double angle=(i-5.5)*.21;
                                float r=layer==0?40:46;
                                Func<double,Vector3> pos=t=>new Vector3(s*r*(float)Math.Cos(t),r*(float)Math.Sin(t),0);
                                Bar(SideName(s)+(layer==0?"shoe":"friction lining"),pos(angle-.105),pos(angle+.105),
                                    layer==0?7:5,layer==0?36:73,new Vector3(s*(33+29*layer),0,0));
                            }
                            JoinFrom(id);
                        }
                        Axle("Wheel cylinder",0,39,0,28,0,6,0);Scatter(0,55,0);
                        Tile("Shoe adjuster",0,-39,0,26,6,36,-59);break;
                    case "master":
                        Axle("Cylinder body",0,0,0,86,13,19,36);
                        Tile("Fluid reservoir",-4,36,0,54,33,51,56,.88f);
                        Post("Reservoir cap",-10,56,0,6,0,14,83);
                        Axle("Primary piston",-25,0,0,15,0,12,-58);
                        Axle("Secondary piston",8,0,0,12,0,12,73);
                        Spring("Return spring",16,40,8,1.25f,6,84);
                        Axle("Pushrod",-35,0,0,31,0,4,-91);break;
                    case "servo":
                        Profile("Vacuum chamber",-62,-39,7,-34,7,-34,41,0,46,0,50,-39,45);
                        Profile("Rear chamber",62,4,46,34,41,34,7,39,7,39,45,4,50);
                        Ring("Diaphragm",8,0,4,6,49);
                        Axle("Operating rod",0,0,0,100,0,6,-31);
                        Ring("Reaction plate",33,4,14,6,20);
                        Spring("Diaphragm spring",-32,-3,26,2,4,-89);break;
                    case "abs":
                        Tile("Valve block",0,0,0,47,51,81,-40);
                        Axle("Return motor",-36,0,0,24,0,23,-40);
                        Tile("Control unit",34,0,0,20,51,80,0);Scatter(58,0,0);
                        for(int i=0;i<6;i++){
                            Post("Brake port "+(i+1),i%2==0?-10:10,32,i/2*26-26,12,3,7,36,6);
                            Post("Solenoid "+(i+1),i%2==0?-10:10,-32,i/2*26-26,12,0,7,-76);
                        }break;
                    case "column":
                        Ring("Steering jacket",40,-33,28,17,25);
                        Ring("Upper shaft",75,0,50,0,10);
                        Ring("Telescopic sleeve",-53,-34,10,10,16);
                        Ring("Column bearing",22,25,31,10,17);
                        Ring("Lower coupling",-92,-48,-34,5,28);
                        Tile("Support bracket",2,-29,0,16,8,92,-61);break;
                    case "trackrod":
                        Axle("Tie bar",-12,0,0,68,0,6,-66);
                        Ring("Threaded adjuster",47,0,25,6,10);
                        Ring("Jam nut",-28,-6,-1,6,13,6);
                        Post("Ball socket",36,0,0,25,9,14,40);
                        Post("Taper stud",36,-18,0,44,0,7,-68);
                        Post("Boot",36,-18,0,13,7,15,-32);break;
                    case "ball":
                        Profile("Ball stud",-69,-49,0,20,0,17,13,8,23,-3,25,-16,19,-23,9,-49,9);
                        Profile("Socket liner",38,-9,26,6,26,23,15,23,31,-9,31);
                        Ring("Socket housing",65,-12,29,31,48);
                        Ring("End plate",91,30,37,0,45);
                        Profile("Dust boot",-40,-37,9,-33,9,-15,30,-12,30,-12,36,-20,36,-37,15);break;
                    case "coilover":
                        Ring("Damper tube",-54,-50,9,8,15);
                        Ring("Piston rod",48,-23,50,0,7);
                        Ring("Lower seat",-29,-37,-32,15,49);
                        Ring("Upper seat",82,34,40,7,49);
                        Spring("Suspension spring",-29,31,37,2.8f,7,6);
                        CrossWheel("Mounting eye",-46,0,0,44,10,20,-59);break;
                    case "leaf":
                        for(int i=0;i<5;i++){
                            int at=parts.Count;
                            for(int j=-6;j<6;j++){
                                Func<int,Vector3> pos=t=>new Vector3(t*(7.25f-i),t*t*.59f-i*6,0);
                                Bar("Spring leaf "+(i+1),pos(j),pos(j+1),5,60,new Vector3(0,18-i*18,0));
                            }
                            JoinFrom(at);
                        }
                        foreach(int s in Both)CrossWheel(SideName(s)+"eye",s*45,21,0,67,5,10,57*s);
                        Tile("Centre saddle",0,-31,0,9,7,84,-85);break;
                    case "sway":
                        Axle("Torsion section",0,0,0,80,0,3,0);
                        foreach(int s in Both){
                            Axle(SideName(s)+"bush",s*24,0,0,8,3,8,s*39);
                            Bar(SideName(s)+"bent arm",new Vector3(s*39,0,0),new Vector3(s*47,0,47),6,3,new Vector3(s*32,0,32));
                            Post(SideName(s)+"drop link",s*47,-19,47,38,0,3,-43);
                        }break;
                    case "knuckle":
                        CrossWheel("Wheel bearing",0,0,0,57,14,23,-71);
                        CrossWheel("Upright body",0,0,0,43,23,32,51);
                        Bar("Steering arm",new Vector3(26,3,0),new Vector3(48,16,17),12,21,new Vector3(51,9,0));
                        foreach(int s in Both){
                            Tile(s>0?"Upper lug":"Lower lug",-8,43*s,0,21,28,27,43*s);
                            CrossWheel(s>0?"Upper bush":"Lower bush",-8,49*s,0,31,5,9,53*s);
                        }break;
                    default:throw new InvalidOperationException("Unknown transport study.");
                }
            }
        }
    }
}
