using System;
using System.Numerics;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            private const string AircraftRows=@"
Low pressure compressor/low-pressure compressor/lp compressor/lpc/booster compressor|air_lpc|1640|1630|These large front stages add pressure before the air reaches the smaller core compressor. Fixed guide vanes sit between rotating rows.
High pressure compressor/high-pressure compressor/hp compressor/hpc/compressor core/high pressure compressor stage/jet engine compressor|air_hpc|1290|960|The shorter rear blades fit a narrowing passage as the air becomes denser. Separate the six rotor rows to see the decreasing blade height.
High pressure turbine/high-pressure turbine/hpt/hp turbine|air_hpt|642|974|The first turbine stages take energy from the hot gas to turn the high-pressure compressor. The stationary row guides flow into the moving blades.
Low pressure turbine/low-pressure turbine/lpt/lp turbine|air_lpt|1240|1530|The gas path expands across the rear turbine. The rotor discs share a shaft that drives the forward fan or low-pressure compressor.
Fan casing/fan case/containment case/fan housing|air_fancase|1400|2620|An annular casing surrounds the fan. The front and rear flanges separate from the acoustic liner and outer band.
Engine inlet/intake lip/jet intake/air intake lip/inlet cowl|air_lip|922|2710|The rounded lip turns air into the engine inlet. A separate inner liner and an outer skin meet the aft frame.
Fan spinner/spinner/nose spinner/cone spinner|air_spinner|876|772|The cone covers the fan hub. Its rear flange joins a support disc and the fastener sits on the centreline.
Engine shaft/turbine shaft/fan shaft/turbine spool/engine spool|air_spool|2810|605|Two concentric shafts let the fan and core turn at different speeds. Each shaft carries its own drive disc.
Thrust reverser/reverser/cascade reverser/reverse thrust unit/engine reverser|air_reverse|2120|2280|The translating sleeve uncovers the cascade vanes. Blocker doors redirect bypass air through the exposed passages.
Engine mount/engine mounting/aircraft engine mount|air_mount|950|464|Pinned links connect the engine attachment points to a beam. The separate bushes show where the load passes into the pins.
Accessory gearbox/engine accessory gearbox/agb|air_agb|873|478|A train of gears distributes rotation to accessory pads. Individual input and output shafts can be inspected with the cover removed.
Auxiliary power unit/apu/aircraft apu|air_apu|1370|695|This small turbine unit can provide power without the main engines running. The accessory drive sits ahead of the compressor and exhaust.
Turboshaft/turboshaft engine/helicopter engine|air_shaftengine|1640|705|A separate power turbine turns the output shaft. The compressor and its turbine form the gas generator.
Centrifugal compressor/centrifugal impeller/radial compressor|air_centrifugal|551|874|Air enters along the shaft and leaves the impeller towards the rim. A surrounding diffuser slows the flow.
Afterburner/reheat/jet afterburner|air_reheat|2890|1120|The flame holder sits downstream of the turbine. The liner and variable exit surround the additional combustion region.
Variable stator/stator vanes/stator/guide vanes/inlet guide vanes|air_stator|218|1127|A fixed annulus supports the guide row. The outer ring links the vane pivots in this simplified study.
Combustor liner/flame tube/combustion liner|air_liner|787|879|Concentric walls surround the flame region. The forward dome carries the fuel nozzles and the outlet ring leads towards the turbine.
Engine fuel nozzle/fuel spray nozzle/jet fuel injector|air_nozzle|216|94|A supply stem ends at the swirler. The tip, air cap and mounting collar separate along the nozzle axis.
Bypass duct/fan duct/bypass channel|air_duct|2640|2420|The annular passage between core and fan casings carries bypass air. Fixed struts connect the inner and outer structures.
Wing rib/rib/airfoil rib/aircraft rib|air_rib|1860|85|The rib defines an aerofoil section between leading and trailing edges. Caps and vertical stiffeners brace its web.
Wing box/centre wing box/center wing box|air_box|2510|3770|Front and rear spars close the box with upper and lower skins. Internal ribs maintain the cross section.
Wing skin/wing panel/aircraft skin|air_skin|1740|2530|Longitudinal stringers support the skin between ribs. Lift the skin sheet to reveal the stiffeners underneath.
Wing root/root fitting/wing attachment|air_root|1380|927|The main fittings transfer spar loads into the centre structure. Pins and bushes separate from their lugs.
Wing leading edge/leading edge/leading edge panel|air_leading|621|1920|A curved nose skin wraps around supporting formers. A rear web closes the leading edge section.
Wing trailing edge/trailing edge|air_trailing|710|1840|The two tapered skins converge towards the trailing strip. Ribs maintain the wedge shape.
Flap track/flap track fairing/flap mechanism|air_track|2220|422|A carriage travels along the track. Rollers guide it while the link supports the flap attachment.
Trim tab/aileron trim/elevator trim tab|air_trim|291|1280|A small hinged tab sits at the edge of the control surface. A pushrod acts on the control horn.
Empennage/tail assembly/aircraft tail/aeroplane tail/plane tail|air_tail|4180|7780|The tail cone carries the fin and tailplanes. Separate the rudder and paired elevators from the fixed surfaces.
Fuselage frame/airframe frame/ring frame|air_frame|192|3970|This transverse frame supports the fuselage shell. The floor beam bridges the lower portion of the ring.
Stringer/fuselage stringer/aircraft stringer/longeron|air_stringer|2230|242|A long section stiffens the panel. Clips connect it to the transverse supports at intervals.
Pressure bulkhead/rear pressure bulkhead/bulkhead|air_bulkhead|651|3715|The dished end closes the pressurised cabin. A rim and reinforcement rings distribute the load into the surrounding structure.
Radome/aircraft nose/weather radar/nose cone/airplane nose/radar dome|air_radome|2340|2780|A protective nose shell surrounds the radar antenna. The dish can pivot on its mounting yoke behind the radome.
Aircraft window/cabin window/aeroplane window/airplane window/passenger window|air_window|359|78|An outer pane, inner pane and scratch cover sit in a rounded frame. The gaps are enlarged to show the layers.
Cockpit windscreen/cockpit windshield/flight deck window|air_wind|1490|1760|The angled front panes meet at a centre post. A lower sill and brow frame the flight deck glazing.
Cargo door/cargo hatch/aircraft cargo door|air_cargo|2690|185|A reinforced door panel carries multiple latches. The upper hinge beam supports the door as it opens.
Main landing gear/main gear/landing gear bogie/multi wheel landing gear/main undercarriage|air_bogie|3730|1860|Two axles carry four wheels on a bogie beam. The main leg pivots above the beam and a brace steadies it.
Oleo strut/oleo/landing gear strut/shock strut|air_oleo|1970|331|A sliding piston runs in the outer cylinder. A seal pack guides it and a pair of torque links keeps the wheel aligned.
Aircraft brake/aircraft brakes/carbon brake/aircraft wheel brake|air_brake|388|573|Rotating discs alternate with fixed plates. A pressure plate squeezes the stack against the backing ring.
Gear door/landing gear door/undercarriage door|air_geardoor|1620|701|Two hinges and an operating link carry the stiffened panel. The outside skin closes the wheel bay opening.
Flight yoke/control yoke/yoke/control column|air_yoke|467|183|The two hand grips connect through a central hub. A shaft and column transfer the pilot's control movement.
Side stick/sidestick/flight stick/joystick|air_stick|230|190|The hand grip tilts about two pivot axes. Sensors at the base measure movement and buttons sit on the top of the grip.
Throttle quadrant/aircraft throttle/throttle levers|air_quadrant|365|266|Separate thrust levers pivot on a common shaft. The side controls represent the flap and speed brake levers.
Rudder pedals/aircraft pedals/flight pedals|air_pedals|638|226|A cross shaft links two pedal arms. The individual upper pads pivot separately for toe braking.
Altimeter/barometric altimeter|air_altimeter|153|83|A pressure-sensitive capsule moves a linkage behind the dial. The scale and pointer separate from the instrument case.
Airspeed indicator/asi/airspeed gauge|air_asi|168|81|Pitot and static pressure enter through separate ports. The pointer represents the response to their difference.
Artificial horizon/attitude indicator/gyro horizon|air_horizon|195|92|A horizon bar sits behind a fixed reference. Separate the instrument face to see the nested gimbal rings.
Flight display/primary flight display/pfd/glass cockpit display|air_pfd|353|184|The display glass, backlight and processing boards sit inside a bezel. Connectors face the instrument panel.
Flight recorder/flight data recorder/black box/cockpit voice recorder/fdr/cvr/aircraft black box/blackbox|air_recorder|346|216|The protected memory unit sits inside a mounting chassis. The cylindrical locator beacon attaches to the front.
Static port/static vent|air_static|72|143|A flush plate carries the small pressure opening. A rear connection leads to the instrument line.
Angle of attack sensor/aoa sensor/angle of attack vane|air_aoa|234|176|The external vane aligns with the airflow. Its spindle carries motion to a sensor behind the mounting plate.
Navigation light/wingtip light/position light|air_nav|205|122|The outer lens covers a light module and reflector. A mounting plate follows the wingtip.
Landing light/aircraft landing light|air_landlight|195|211|A reflector sits behind the lamp array. The retaining rim holds a clear front cover.
Cabin air vent/gasper/overhead vent|air_vent|91|110|A movable nozzle sits inside the passenger air vent. Its inner control adjusts the opening.
Hydraulic pump/aircraft hydraulic pump|air_pump|336|210|The drive turns a cylinder block with a ring of pistons. An angled plate varies their stroke.
Air cycle machine/air conditioning pack/air cycle pack/aircraft air conditioning|air_pack|1123|622|A turbine and compressor share a shaft. The heat exchanger and connecting duct complete the simplified cooling pack.
Wing fuel pump/aircraft fuel pump/boost pump|air_boost|324|281|The inlet screen protects an impeller at the bottom of the unit. The motor and outlet separate from the pump body.
Aircraft antenna/communication antenna/blade antenna/aircraft aerial|air_aerial|282|96|An aerodynamic blade rises from the mounting plate. A cable connector sits underneath the skin.
Propeller hub/variable pitch hub/prop hub|air_hub|526|713|Blade roots turn in separate bearings around the hub. A central piston changes the blade angle through links.
Tail rotor/helicopter tail rotor|air_tailrotor|272|1850|A compact rotor balances torque on a conventional helicopter. Pitch links connect blade grips to the central slider.
Helicopter/rotorcraft/chopper/helo/rotary wing aircraft|air_helicopter|11500|10400|The upper gearbox drives the main rotor above the cabin. A long boom carries the tail rotor and two skids support the fuselage.
";

            private void JetStages(string key)
            {
                bool hot=key=="hpt"||key=="lpt",high=key=="hpc"||key=="hpt";
                int rows=hot?(high?2:4):high?6:3;
                float spacing=78f/rows;
                Ring(hot?"Turbine shaft":"Compressor drive",-88,-50,50,0,4);
                for(int i=0;i<rows;i++)
                {
                    float progress=i/(rows-1f),x=-39+spacing*(i+.33f);
                    float radius=hot?29+progress*15:44-progress*(high?14:9);
                    float hub=hot?20-progress*5:14+progress*8;
                    float offset=(i-(rows-1)*.5f)*35;
                    Rotor((hot?"Turbine":"Compressor")+" rotor "+(i+1),x,offset,hub,radius,
                          (hot?17:13)+i*2,spacing*.42f,hot?-.34f:.33f);
                    Rotor("Guide vanes "+(i+1),x+spacing*.50f,offset+17,hub+1,radius-.4f,16+i*2,spacing*.31f,hot?.28f:-.23f);
                }
                Ring("Outer casing",0,-40,41,45,48,32);Scatter(0,64,0);
                Ring("Front flange",-102,-44,-40,41,50,32);
                Ring("Rear flange",117,41,45,41,50,32);
            }

            private void AircraftStudy(string k)
            {
                switch(k)
                {
                    case "lpc":case "hpc":case "hpt":case "lpt":JetStages(k);break;
                    case "fancase":
                        Ring("Front flange",-76,-48,-41,42,50);
                        Ring("Acoustic liner",-41,-41,42,39,41);
                        Ring("Containment band",39,-38,32,42,46);
                        Ring("Outer casing",0,-41,42,46,48);
                        Ring("Aft flange",76,42,49,42,50);break;
                    case "lip":
                        Profile("Inlet lip",-73,-48,38,-39,33,-26,32,-26,35,-39,36,-43,39,-43,44,-39,46,-28,47,-28,50,-40,49,-48,45);
                        Ring("Inner barrel",-35,-26,46,32,35);
                        Ring("Outer skin",33,-28,46,47,50);
                        Ring("Rear frame",69,46,50,32,50);
                        Ring("Anti-ice duct",3,-33,-26,40,43);break;
                    case "spinner":
                        Profile("Spinner cone",-68,-50,0,-45,0,-40,9,-15,21,31,36,31,40,-18,25,-44,11);
                        Ring("Bulkhead",28,28,32,4,35);
                        Ring("Mounting flange",51,32,37,13,44);
                        Ring("Hub adapter",80,37,49,6,22);
                        Ring("Centre screw",-36,13,38,0,4);break;
                    case "spool":
                        Ring("Fan shaft",-66,-50,48,4,9);
                        Ring("Core shaft",62,-28,27,12,17);
                        Ring("Fan drive flange",-98,-49,-44,9,46);
                        Ring("Compressor drum",-34,-27,-21,17,39);
                        Ring("High pressure disc",38,20,26,17,33);
                        Ring("Low pressure disc",92,40,46,9,48);
                        Ring("Intershaft bearing",4,-4,6,9,12);break;
                    case "reverse":
                        Ring("Fixed frame",-86,-50,-40,37,49);
                        Ring("Translating sleeve",76,-35,40,46,49);
                        Ring("Aft seal",107,40,46,38,49);
                        for(int j=0;j<6;j++){
                            int start=vertices.Count,index=parts.Count,group=parts.Count;
                            for(int i=0;i<6;i++)
                                Tile("Cascade "+(j+1),-32+i*10,41,0,2.9f,6,37,50,1,-3);
                            JoinFrom(group);
                            Tile("Blocker door "+(j+1),-3,34,0,58,3,33,27,.94f);
                            TurnBank(start,index,j*(float)Math.PI/3,Vector3.Zero);
                        }break;
                    case "mount":
                        Tile("Mounting beam",0,37,0,100,11,71,62);
                        Tile("Engine bracket",0,-27,0,50,16,65,-62);
                        foreach(int s in Both){
                            Bar(SideName(s)+"link",new Vector3(43*s,28,0),new Vector3(18*s,-21,0),8,21,new Vector3(s*43,0,0));
                            CrossWheel(SideName(s)+"bearing",s*39,23,0,39,4,9,34*s);
                            CrossWheel(SideName(s)+"pin",s*39,23,0,58,0,4,63*s);
                        }break;
                    case "agb":
                        Tile("Drive housing",0,0,-26,100,52,14,0);Scatter(0,0,-73);
                        Tile("Access cover",0,0,23,100,52,7,0);Scatter(0,0,74);
                        for(int j=0;j<4;j++){
                            float x=j*23-34.5f;
                            int start=vertices.Count,index=parts.Count;
                            WheelTeeth(j==0?"Input gear":"Accessory gear "+j,0,0,0,16,10.6f,16,22);
                            for(int i=start;i<vertices.Count;i++){
                                var v=vertices[i];vertices[i]=new Vector3(x-v.Z,v.Y,v.X);
                            }
                            travel[index]=new Vector3(0,0,28);
                            CrossWheel("Drive spline "+(j+1),x,0,0,91,0,2.7f,-34);
                            CrossWheel("Mounting pad "+(j+1),x,0,34,13,3,10,93);
                        }break;
                    case "apu":case "shaftengine":
                        bool apu=k=="apu";
                        Ring(apu?"Generator coupling":"Power output",-101,-50,-37,0,apu?25:11);
                        Ring("Gear casing",-69,-36,-23,8,apu?32:26);
                        Ring("Rotor shaft",0,-38,44,0,4);
                        Rotor("Compressor",-15,-38,12,31,14,9,.37f);
                        Ring("Combustion liner",0,-7,11,18,31);
                        Rotor("Gas generator turbine",18,36,13,29,19,8,-.26f);
                        if(apu)Profile("Exhaust cone",87,25,29,49,21,49,25,25,33);
                        else{
                            Rotor("Free power turbine",31,67,10,31,24,9,-.41f);
                            Ring("Output shaft",91,-36,32,4.2f,7);
                            Ring("Exhaust ring",109,39,49,28,34);
                        }
                        Ring("Engine casing",0,-22,24,32,36);Scatter(0,64,0);break;
                    case "centrifugal":
                        Profile("Axial inlet",-88,-48,19,-21,19,-14,31,-14,34,-23,23,-48,23);
                        Rotor("Radial impeller",0,-35,14,38,13,24,.46f);
                        Ring("Diffuser ring",38,-14,17,39,46);
                        Ring("Back plate",62,18,24,4,49);
                        Ring("Drive shaft",91,-15,49,0,4);break;
                    case "reheat":
                        Ring("Inner liner",40,-45,31,35,38);
                        Ring("Afterburner casing",0,-44,33,44,48);
                        Ring("Fuel spray bar",-83,-39,-37,23,27);
                        Profile("Flame holder",-48,-31,19,-24,14,-23,16,-28,20,-23,24,-24,26);
                        Profile("Variable nozzle",92,33,39,48,25,48,30,33,46);break;
                    case "stator":
                        Rotor("Vane ring",0,0,28,41,23,28,-.32f);
                        Ring("Pitch control ring",42,-19,20,42,46);
                        Ring("Inner shroud",-42,-33,36,12,16);
                        Ring("Mounting ring",89,34,45,39,49);
                        Tile("Actuating link",0,48,0,97,4,7,47);break;
                    case "liner":
                        Ring("Outer liner",46,-33,34,41,43);
                        Ring("Inner liner",-8,-33,34,17,19);
                        Profile("Dome",-54,-42,19,-34,17,-34,43,-42,40);
                        Ring("Exit ring",89,34,46,20,41);
                        for(int i=0;i<10;i++){
                            int at=vertices.Count,index=parts.Count;
                            Axle("Fuel nozzle "+(i+1),-41,30,0,17,1.8f,4,-87);
                            TurnBank(at,index,i*(float)Math.PI/5,Vector3.Zero);
                        }break;
                    case "nozzle":
                        Ring("Supply stem",-92,-50,14,3,8);
                        Ring("Mounting flange",-53,-19,-13,8,41);
                        Ring("Nozzle sleeve",17,-12,27,9,21);
                        Rotor("Swirler",32,47,9,23,9,8,.47f);
                        Profile("Air cap",81,22,23,39,23,46,8,50,8,41,30,22,30);break;
                    case "duct":
                        Ring("Outer fan duct",73,-44,46,46,49);
                        Ring("Core casing",-66,-48,49,23,26);
                        Ring("Rear lip",101,46,50,44,49);
                        for(int j=0;j<8;j++){
                            int at=vertices.Count,id=parts.Count;
                            Tile("Bypass strut "+(j+1),0,36,0,39,20,2.1f,37,.74f,7);
                            TurnBank(at,id,j*(float)Math.PI/4,Vector3.Zero);
                        }break;
                    default:AirStructure(k);break;
                }
            }
            private void RibSection(string name,float z,float depth,float xScale,float dz)
            {
                // Clockwise, convex section. The front and back use opposite
                // winding so the profile can make a closed, thin transverse rib.
                float[] x={-50,-46,-35,-17,7,48,48,9,-20,-41,-48};
                float[] y={0,4.5f,7,8,6,1,-.4f,-3,-4,-3,-2};
                var p=new Part(name);parts.Add(p);travel.Add(new Vector3(0,0,dz));
                int start=vertices.Count,n=x.Length;
                foreach(int s in Both)
                    for(int i=0;i<n;i++)vertices.Add(new Vector3(x[i]*xScale,y[i],z+s*depth*.5f));
                for(int j=0;j<n;j++){
                    int a=start+j,b=start+(j+1)%n;
                    Quad(p,a,b,b+n,a+n);
                    if(j>0 && j+1<n){
                        p.Faces.Add(new Triangle(start,a,b));
                        p.Faces.Add(new Triangle(start+n,b+n,a+n));
                        faces+=2;
                    }
                }
            }
            private void AirStructure(string k)
            {
                switch(k)
                {
                    case "rib":
                        RibSection("Rib web",0,8,1,0);
                        Bar("Upper cap",new Vector3(-39,7,0),new Vector3(39,3,0),1,65,new Vector3(0,32,0));
                        Bar("Lower cap",new Vector3(-39,-3,0),new Vector3(39,-1,0),1,65,new Vector3(0,-32,0));
                        for(int i=0;i<4;i++){
                            Tile("Stiffener "+(i+1),-34+18*i,2,14,1.4f,9-i,17,0);Scatter(0,0,42);
                        }break;
                    case "box":
                        foreach(int s in Both){
                            Tile(s<0?"Front spar":"Rear spar",s*40,0,0,3,12,100,0);Scatter(41*s,0,0);
                            Tile(s<0?"Lower wing skin":"Upper wing skin",0,s*7,0,87,1.65f,100,42*s);
                        }
                        for(int i=0;i<6;i++)RibSection("Wing rib "+(i+1),-45+18*i,1,.76f,(i-2.5f)*11);
                        break;
                    case "skin":
                        Tile("Skin panel",0,6,0,100,1.5f,100,44);
                        for(int i=0;i<7;i++){
                            float x=i*14-42;
                            Tile("Stringer "+(i+1),x,3,0,2,4,96,0);Scatter(x*.5f,-12,0);
                            Tile("Stringer flange "+(i+1),x,.6f,0,6,1,96,0);Scatter(x*.5f,-38,0);
                        }break;
                    case "root":
                        Tile("Carry-through beam",0,0,-19,94,21,39,0);Scatter(0,0,-48);
                        foreach(int s in Both){
                            Tile(SideName(s)+"spar root",s*35,0,32,22,20,34,0);Scatter(0,0,49);
                            Axle(SideName(s)+"root lug",s*35,0,8,16,5,14,37*s);
                            Axle(SideName(s)+"bush",s*35,0,8,20,3,5,62*s);
                            Axle(SideName(s)+"pin",s*35,0,8,27,0,3,89*s);
                        }break;
                    case "leading":
                        for(int j=0;j<8;j++){
                            Func<double,Vector3> pos=t=>new Vector3(32-80*(float)Math.Cos(t),14*(float)Math.Sin(t),0);
                            double a=(j-4)*Math.PI/8;
                            Bar("Nose skin",pos(a),pos(a+Math.PI/8),1.6f,100,new Vector3(-51,0,0));
                        }
                        JoinFrom(0);
                        Tile("Rear web",33,0,0,3,29,99,0);Scatter(53,0,0);
                        for(int i=0;i<4;i++){
                            Tile("Nose former "+(i+1),-5,0,i*28-42,67,20,1.3f,0,.84f,6);
                            Scatter(0,0,i*17-25);
                        }break;
                    case "trailing":
                        foreach(int s in Both)
                            Bar(s==1?"Upper skin":"Lower skin",new Vector3(-47,s*9,0),new Vector3(49,s*.7f,0),1,99,new Vector3(0,s*32,0));
                        Tile("Trailing strip",48,0,0,4,1.3f,100,0);Scatter(38,0,0);
                        for(int i=0;i<4;i++){
                            int start=vertices.Count;
                            Tile("Taper rib "+(i+1),-4,0,i*29-43.5f,81,13,2,0);Scatter(-22,0,22*i-33);
                            for(int j=start;j<vertices.Count;j++){
                                var a=vertices[j];a.Y*=.6f-.0115f*a.X;vertices[j]=a;
                            }
                        }break;
                    case "track":
                        Tile("Lower rail",0,0,0,98,6,65,-43);
                        Tile("Track web",0,8,0,96,10,8,-24);
                        Tile("Upper rail",0,16,0,97,6,63,25);
                        foreach(int s in Both){
                            Tile(SideName(s)+"carriage",-9,10,s*34,43,26,6,0);Scatter(0,0,s*43);
                            foreach(int i in Both)
                                CrossWheel(SideName(s)+(i<0?"front roller":"rear roller"),-9+i*13,8,s*17,23,1,4,24*s);
                        }
                        Bar("Flap link",new Vector3(-3,21,0),new Vector3(39,41,0),7,21,new Vector3(10,58,0));break;
                    case "trim":
                        Tile("Trim tab",7,0,0,82,4,92,29,.91f);
                        for(int i=0;i<3;i++)CrossWheel("Hinge "+(i+1),-38,0,i*38,14,1,4,33*(i-1));
                        Tile("Control horn",-7,-7,0,14,11,4,-35,.55f);
                        Axle("Pushrod",-27,-12,0,41,0,1,-61);break;
                    case "tail":
                        Profile("Tail cone",-43,-48,0,49,0,49,2,-48,17);
                        Tile("Vertical fin",4,27,0,46,47,5,45,.36f,23);
                        Tile("Rudder",33,28,0,13,45,3,0,.71f,13);Scatter(41,39,0);
                        foreach(int s in Both){
                            Tile(SideName(s)+"stabiliser",6,5,s*28,32,2,43,0);Scatter(0,0,34*s);
                            Tile(SideName(s)+"elevator",27,5,s*28,9,1.8f,42,0);Scatter(43,0,37*s);
                        }break;
                    case "frame":
                        Ring("Fuselage ring",0,-15,15,45,48);
                        Ring("Forward lip",-51,-27,-15,44,49);
                        Ring("Aft lip",49,15,27,44,49);
                        Tile("Floor beam",0,-12,0,26,4,86,-31);
                        foreach(int s in Both)Tile(SideName(s)+"support",0,-27,s*22,14,26,3,-57);
                        break;
                    case "stringer":
                        Tile("Skin",0,0,0,99,4,100,-41);
                        Tile("Stringer web",0,19,0,98,32,4,18);
                        Tile("Upper flange",0,37,0,98,4,39,51);
                        Tile("Lower flange",0,4,12,98,4,27,-18);
                        for(int i=0;i<3;i++){Tile("Frame clip "+(i+1),-33+i*33,9,-16,4,14,25,0);Scatter(0,0,-49);}
                        break;
                    case "bulkhead":
                        Profile("Pressure dome",24,-43,45,-7,39,26,22,40,0,46,0,33,24,-3,42,-43,48);
                        Ring("Outer frame",-68,-49,-43,41,50);
                        Ring("Middle reinforcement",-32,-22,-16,41,44);
                        Ring("Central reinforcement",62,24,29,24,27);break;
                    case "radome":
                        Profile("Radome shell",-70,-48,0,-44,0,-37,15,-23,28,0,39,31,45,31,48,-2,42,-25,31,-41,17);
                        Profile("Radar dish",-26,-8,32,9,0,13,0,-5,33);
                        CrossWheel("Antenna pivot",16,0,0,59,0,4,57);
                        Tile("Radar mounting frame",28,0,0,6,60,65,0);Scatter(48,0,0);
                        Ring("Nose attachment",83,35,48,40,50);break;
                    case "window":
                        for(int j=0;j<3;j++){
                            int start=vertices.Count;
                            CrossWheel(new[]{"Outer pane","Inner pane","Scratch cover"}[j],0,0,-22+j*22,6,0,42,(j-1)*54);
                            for(int i=start;i<vertices.Count;i++){
                                var v=vertices[i];v.Y*=6.3f;vertices[i]=v;
                            }
                        }
                        int first=vertices.Count;
                        CrossWheel("Window frame",0,0,0,61,43,49,82);
                        for(int i=first;i<vertices.Count;i++){
                            var v=vertices[i];v.Y*=6.3f;vertices[i]=v;
                        }break;
                    case "wind":
                        Tile("Lower sill",-14,0,0,49,5,99,-42);
                        Tile("Centre post",1,18,0,4,34,4,52,1,38);
                        foreach(int s in Both){
                            Tile(SideName(s)+"windscreen",-13,18,s*25,3,32,44,0,.88f,25);Scatter(-26,19,35*s);
                        }
                        Tile("Brow frame",14,36,0,25,4,83,70);break;
                    case "cargo":case "geardoor":
                        bool wide=k=="cargo";
                        Tile("Door skin",0,0,-23,100,wide?1000:52,8,0);Scatter(0,0,-42);
                        float h=wide?940:48;
                        foreach(int s in Both){
                            Tile(SideName(s)+"stiffener",s*31,0,-13,5,h,12,0);Scatter(35*s,0,0);
                            CrossWheel(SideName(s)+"latch",s*36,-h*.41f,10,21,1,5,53);
                            Axle(SideName(s)+"hinge",s*30,.5f*h,0,21,2,6,0);Scatter(0,42,0);
                        }
                        if(!wide)Bar("Actuator",new Vector3(0,-10,-14),new Vector3(9,28,41),5,7,new Vector3(12,34,55));
                        break;
                    case "bogie":
                        Post("Main strut",0,32,0,60,4,9,63);
                        Tile("Bogie beam",0,0,0,74,10,16,-43);
                        Bar("Drag brace",new Vector3(-31,0,0),new Vector3(0,44,0),5,5,new Vector3(-41,28,0));
                        foreach(int s in Both){
                            string end=s<0?"Front ":"Rear ";
                            CrossWheel(end+"axle",s*28,0,0,92,0,3,-29);
                            foreach(int j in Both){
                                CrossWheel(end+SideName(j)+"wheel",s*28,0,j*34,23,3,15,36*j);
                                CrossWheel(end+SideName(j)+"tyre",s*28,0,j*34,28,15,21,64*j);
                            }
                        }break;
                    case "oleo":
                        Ring("Outer cylinder",-68,-50,9,18,28);
                        Ring("Piston",62,-22,43,0,17);
                        Ring("Seal pack",25,10,13,17,28);
                        Ring("Gland nut",-33,4,9,28,33);
                        foreach(int s in Both)Bar(s<0?"Upper torque link":"Lower torque link",new Vector3(0,49,0),new Vector3(22*s,29,0),6,15,new Vector3(s*22,38,0));
                        CrossWheel("Axle fitting",44,0,0,87,9,15,59);break;
                    case "brake":
                        Ring("Torque tube",-76,-44,44,10,19);
                        Ring("Rear stop",-101,-50,-44,10,47);
                        Ring("Pressure plate",106,34,44,19,49);
                        for(int i=0;i<9;i++)Axle((i%2==0?"Rotor ":"Stator ")+(i/2+1),-34+8*i,0,0,7,i%2==0?22:19,i%2==0?48:43,18*(i-4));
                        break;
                    default:FlightControls(k);break;
                }
            }
            private void FlightControls(string k)
            {
                switch(k)
                {
                    case "yoke":
                        CrossWheel("Control shaft",0,0,0,90,0,9,-76);
                        CrossWheel("Central boss",0,0,32,20,9,21,35);
                        foreach(int s in Both){
                            Bar(SideName(s)+"fork",new Vector3(5*s,0,40),new Vector3(42*s,-24,40),12,12,new Vector3(35*s,-21,0));
                            Post(SideName(s)+"grip",42*s,7,40,76,0,8,0);Scatter(48*s,28,0);
                            Post(SideName(s)+"switch",42*s,47,40,5,0,4,0);Scatter(41*s,71,0);
                        }break;
                    case "stick":
                        Tile("Base plate",0,-34,0,98,7,97,-53);
                        CrossWheel("Roll joint",0,-23,0,56,4,9,-54);
                        Axle("Pitch pin",0,-12,0,78,0,5,68);
                        Tile("Grip",2,18,0,30,54,20,48,.93f,-10,18);
                        Tile("Top controls",-8,49,0,37,10,28,73,.87f);
                        Post("Thumb switch",-17,57,0,6,0,4,94);break;
                    case "quadrant":
                        Tile("Console base",0,-24,0,94,27,96,-53);
                        CrossWheel("Lever shaft",0,-9,0,92,0,4,-57);
                        for(int i=0;i<4;i++){
                            float z=i*24-36;
                            string title=i==0?"Speed brake":i==3?"Flap lever":"Thrust lever "+i;
                            Tile(title,0,11,z,9,42,5,39,.84f,12-i*6);
                            CrossWheel(title+" grip",12-i*6,34,z,18,0,i==0||i==3?5:9,0);Scatter(0,67,i*18-27);
                        }break;
                    case "pedals":
                        Axle("Cross shaft",0,0,0,94,0,5,-59);
                        Tile("Floor bracket",0,-19,0,89,6,72,-60);
                        foreach(int s in Both){
                            Tile(SideName(s)+"pedal arm",s*32,20,0,8,38,9,0,1,-4);Scatter(34*s,19,0);
                            Axle(SideName(s)+"toe pivot",s*32,39,0,24,0,4,0);Scatter(43*s,43,0);
                            Tile(SideName(s)+"toe pad",s*32,51,7,25,24,6,73,.92f);
                        }break;
                    case "altimeter":case "asi":case "horizon":
                        bool horizon=k=="horizon";
                        Ring("Instrument case",64,-40,37,43,49);
                        Ring("Lens",-88,-47,-45,0,44);
                        Ring("Bezel",-121,-50,-43,42,50);
                        Ring("Back plate",99,37,41,0,48);
                        if(horizon)
                        {
                            CrossWheel("Inner gimbal",0,0,0,8,24,30,44);
                            Post("Outer gimbal",0,0,0,8,31,38,49);
                            Tile("Horizon bar",-42,0,0,3,3,61,0);Scatter(-42,0,0);
                        }
                        else
                        {
                            Ring("Instrument dial",-32,-38,-35,3,42);
                            Axle("Static port",46,16,0,10,3,6,122);
                            if(k=="asi")Axle("Pitot connection",46,-16,0,10,3,6,122);
                            for(int i=0;i<(k=="asi"?1:3);i++)
                                Axle("Pressure capsule "+(i+1),-2+10*i,0,0,k=="asi"?15:7,3,27,i*22);
                            Ring("Pointer shaft",-64,-43,19,0,2);
                            Tile("Pointer",-40,11,0,2,39,3,0,.59f);Scatter(-62,0,0);
                            if(k=="altimeter"){Tile("Short pointer",-42,0,-8,2,4,23,0);Scatter(-68,0,0);}
                        }break;
                    case "pfd":
                        Tile("Instrument chassis",0,0,-36,99,124,16,0);Scatter(0,0,-71);
                        for(int i=0;i<2;i++){
                            Tile("Display board "+(i+1),0,0,-21+i*14,87,104,4,0);Scatter(0,0,-44+i*22);
                        }
                        Tile("Backlight",0,0,10,93,109,9,0);Scatter(0,0,15);
                        Tile("Display glass",0,0,22,88,103,4,0);Scatter(0,0,43);
                        foreach(int s in Both){
                            Tile(SideName(s)+"bezel",s*47,0,22,6,123,12,0);Scatter(32*s,0,20);
                            Tile(s==1?"Upper bezel":"Lower bezel",0,56*s,22,88,9,12,44*s);
                        }break;
                    case "recorder":
                        Tile("Mounting tray",0,0,0,100,5,99,-54);
                        Tile("Recorder case",-7,26,0,77,46,82,29);
                        Axle("Protected memory",1,68,0,57,0,16,0);Scatter(0,69,0);
                        CrossWheel("Locator beacon",39,32,0,64,0,9,51);
                        foreach(int s in Both)CrossWheel(SideName(s)+"strap",39,32,22*s,5,9,12,82*s);
                        Tile("Wiring connector",-46,21,0,6,13,40,0);Scatter(-51,0,0);break;
                    case "static":
                        Ring("Pressure plate",0,-50,-41,4,49);
                        Ring("Seal",28,-41,-37,7,43);
                        Ring("Pressure line",64,-37,50,4,9);
                        Ring("Retaining nut",93,-36,-21,9,21,6);break;
                    case "aoa":
                        CrossWheel("Mounting plate",0,0,-13,5,5,37,-41);
                        CrossWheel("Sensor housing",0,0,-34,34,6,27,-76);
                        CrossWheel("Vane spindle",0,0,11,71,0,5,37);
                        Tile("Flow vane",-12,1,41,76,4,14,0,.88f);Scatter(4,0,68);
                        CrossWheel("Bearing",0,0,-5,8,5,12,19);break;
                    case "nav":case "landlight":
                        bool nav=k=="nav";
                        Ring("Rear plate",-79,-48,-36,0,46);
                        Profile("Reflector",-41,-36,6,9,39,9,44,-36,12);
                        int lamps=nav?3:8;
                        for(int i=0;i<lamps;i++){
                            double a=2*Math.PI*i/lamps;
                            Axle("Light module "+(i+1),5,18*(float)Math.Cos(a),18*(float)Math.Sin(a),8,0,6,27);
                        }
                        Ring("Retaining rim",56,9,28,39,48);
                        if(nav)Profile("Curved lens",91,28,0,49,0,46,21,28,39);
                        else Ring("Front cover",97,28,37,0,43);
                        break;
                    case "vent":
                        Ring("Air inlet",-81,-50,-19,30,34);
                        Ring("Seat",-43,-19,11,35,49);
                        Profile("Adjustable nozzle",39,-20,19,39,13,39,20,12,29,-3,34,-20,32);
                        Ring("Control ring",73,18,39,29,36);
                        Ring("Panel trim",101,9,14,37,50);break;
                    case "pump":
                        Ring("Pump shell",56,-40,39,35,42);
                        Ring("Drive shaft",-97,-50,42,0,6);
                        Ring("Cylinder drum",-53,-26,1,6,34);
                        for(int i=0;i<7;i++){
                            int start=vertices.Count,id=parts.Count;
                            Axle("Hydraulic piston "+(i+1),10,23,0,24,0,5,0);Scatter(7,36,0);
                            TurnBank(start,id,2*i*(float)Math.PI/7,Vector3.Zero);
                        }
                        int tilt=vertices.Count;
                        Ring("Swash plate",93,25,32,9,34);
                        for(int i=tilt;i<vertices.Count;i++){
                            var v=vertices[i];v.X+=v.Y*.17f;vertices[i]=v;
                        }
                        Ring("Port plate",-79,-39,-27,6,32);break;
                    case "pack":
                        Ring("Shared shaft",-76,-49,48,0,4);
                        Rotor("Compressor",-28,-43,11,32,12,15,.37f);
                        Rotor("Cooling turbine",32,52,13,26,18,11,-.31f);
                        Ring("Turbine casing",89,22,42,28,31);
                        Tile("Heat exchanger",0,51,0,59,32,61,63);
                        foreach(int s in Both)Post(SideName(s)+"duct",s*32,31,0,14,7,10,30);
                        break;
                    case "boost":
                        Ring("Suction screen",-91,-48,-34,0,39);
                        Rotor("Impeller",-24,-56,14,36,9,12,.31f);
                        Ring("Discharge volute",-14,-33,-7,39,45);
                        Ring("Electric motor",60,-6,47,4,27);
                        Ring("Drive spindle",9,-33,43,0,4);
                        Post("Fuel outlet",-16,49,0,13,6,9,52);break;
                    case "aerial":
                        Tile("Base plate",0,0,0,97,7,72,-29);
                        Tile("Antenna blade",-7,64,0,61,121,29,63,.43f,25);
                        Tile("Mounting pad",0,-7,0,87,6,69,-59);
                        Post("Coax connector",-12,-21,0,21,5,11,-82);
                        Post("Rear fixing",23,-20,0,19,0,4,-83);break;
                    case "hub":
                        Ring("Propeller hub",0,-26,27,9,24);
                        Ring("Pitch piston",-61,-38,19,0,8);
                        Ring("Control collar",47,27,37,9,25);
                        for(int j=0;j<3;j++){
                            int pos=vertices.Count,index=parts.Count;
                            Post("Blade root "+(j+1),0,36,0,24,0,7,61);
                            Post("Blade bearing "+(j+1),0,28,0,9,7,13,36);
                            Bar("Pitch link "+(j+1),new Vector3(7,36,0),new Vector3(28,19,0),3,3,new Vector3(42,32,0));
                            TurnBank(pos,index,j*2*(float)Math.PI/3,Vector3.Zero);
                        }break;
                    case "tailrotor":
                        Axle("Tail rotor shaft",0,0,0,98,0,3,-67);
                        Ring("Pitch slider",64,-33,-2,3,7);
                        Ring("Tail rotor hub",32,8,31,3,9);
                        for(int i=0;i<4;i++){
                            int start=vertices.Count,index=parts.Count;
                            Tile("Tail blade "+(i+1),18,29,0,16,42,6,32,.84f,5);
                            Tile("Pitch link "+(i+1),5,7,0,21,2,2,18);
                            TurnBank(start,index,i*1.5707963f,Vector3.Zero);
                        }break;
                    case "helicopter":
                        Tile("Cabin",-12,0,0,36,19,21,21,.89f,2,24);
                        Tile("Glazing",-23,4,0,17,12,19,42,.64f,4,20);
                        Bar("Tail boom",new Vector3(3,3,0),new Vector3(45,8,0),7,8,new Vector3(37,8,0),.3f);
                        Tile("Tail fin",44,11,0,6,12,1,26,.62f,3);
                        CrossWheel("Tail rotor",45,9,3,1,1,6,29);
                        Post("Transmission",-9,12,0,5,0,7,41);
                        Post("Rotor mast",-9,17,0,6,0,1.6f,56);
                        for(int i=0;i<4;i++){
                            int offset=vertices.Count;
                            Tile("Rotor blade "+(i+1),16,20,0,49,.6f,3,78);
                            var rot=Matrix4x4.CreateRotationY(i*1.5707963f);
                            var pivot=new Vector3(-9,0,0);
                            for(int j=offset;j<vertices.Count;j++)vertices[j]=Vector3.Transform(vertices[j]-pivot,rot)+pivot;
                            travel[parts.Count-1]+=Vector3.Transform(new Vector3(14,0,0),rot);
                        }
                        foreach(int s in Both){
                            Tile(SideName(s)+"skid",-13,-14,9*s,41,1,1,-29);
                            foreach(int i in Both)Post(SideName(s)+(i<0?"front strut":"aft strut"),-12+10*i,-11,9*s,6,0,.7f,-15);
                        }break;
                    default:throw new InvalidOperationException("Missing aircraft model.");
                }
            }
        }
    }
}
