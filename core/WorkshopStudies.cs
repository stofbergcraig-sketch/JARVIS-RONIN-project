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
            // Hold a single recipe per family. Generate the other lengths
            // and widths only for a specific request or an expanded size list.
            private sealed class StudyGrid
            {
                internal readonly string Name,Kind,Explanation,Section;
                internal readonly string[] Keys;
                internal readonly int Length,Width,StepX,StepZ;
                internal StudyGrid(string line,string block)
                {
                    var fields=line.Trim().Split('|');
                    Keys=fields[0].Split('/'); Name=Keys[0]; Kind=fields[1]; Explanation=fields[4];
                    Section=block==AircraftRows?"Aircraft":block==TransportRows || block==RoadRows?"Cars":block==EverydayRows?"Everyday":
                        Regex.IsMatch(Kind,@"^(?:airliner|cockpit|seat|door|spar|winglet|spoiler|slat|pylon|wingtank|prop|heli|turbine|compressor|jetfan|landing|airwheel|wing|aileron|flap|elevator|rudder|tail|fin|fuselage|nacelle|combustor|nozzle|hydraulic|probe)$")?"Aircraft":
                        Regex.IsMatch(Kind,@"^(?:saloon|electric|carseat|cardoor|hood|tank|rod|valve|injector|manifold|wheelhub|caliper|arm|rack|pipe|cat|tyre|lampunit|wheel|brake|drum|engine|piston|crank|cam|plug|oil|air|rad|intercooler|battery|drive|shock|clutch|flywheel|alternator|turbo|steer|silencer)$")?"Cars":"Everyday";
                    Length=int.Parse(fields[2]);Width=int.Parse(fields[3]);
                    StepX=Math.Max(1,Length/25);StepZ=Math.Max(1,Width/25);
                }
                internal string Title(int x,int z){return Name+" "+x+" x "+z+" mm";}
                internal string Usual {get{return Title(Length,Width);}}
                internal IEnumerable<string> Sizes()
                {
                    for(int i=-4;i<=5;i++)
                        for(int j=-4;j<=5;j++)
                            yield return Title(Length+i*StepX,Width+j*StepZ);
                }
                internal bool Supports(int x,int z)
                {
                    return x>=Length-4*StepX && x<=Length+5*StepX && (x-Length)%StepX==0 &&
                           z>=Width-4*StepZ && z<=Width+5*StepZ && (z-Width)%StepZ==0;
                }
                internal Demo Create(int x,int z)
                {
                    return Supports(x,z)?new Demo(Title(x,z),Explanation,d=>d.Study(Kind,x,z)):null;
                }
            }
            private static readonly Lazy<Dictionary<string,StudyGrid>> Studies=new Lazy<Dictionary<string,StudyGrid>>(()=>{
                var result=new Dictionary<string,StudyGrid>(StringComparer.OrdinalIgnoreCase);
                var rows=new[]{StudyRows,TransportRows,AircraftRows,RoadRows,EverydayRows};
                foreach(var block in rows)
                    foreach(string line in block.Trim().Split('\n'))
                    {
                        var family=new StudyGrid(line,block);
                        foreach(var alias in family.Keys)result.Add(alias,family);
                    }
                return result;
            });
            private static IEnumerable<StudyGrid> Families {get{return Studies.Value.Values.Distinct();}}
            internal static IEnumerable<KeyValuePair<string,string>> StudyAliases
            {
                get{return Studies.Value.Select(p=>new KeyValuePair<string,string>(p.Key,p.Value.Usual));}
            }
            private static readonly Regex Sized=new Regex(@"^(.+?) ([0-9]{1,5}) x ([0-9]{1,5})(?: mm| millimetres| millimeters)?$");
            private static StudyGrid LookupSize(string text,out int x,out int z)
            {
                x=z=0;
                var sized=Sized.Match(text);
                StudyGrid item;
                if(!sized.Success||!Studies.Value.TryGetValue(sized.Groups[1].Value,out item))return null;
                x=int.Parse(sized.Groups[2].Value);z=int.Parse(sized.Groups[3].Value);
                return item.Supports(x,z)?item:null;
            }
            internal static bool HasSizes(string title)
            {
                int x,z;
                return title!=null&&LookupSize(title,out x,out z)!=null;
            }
            internal static string[] SizeList(string title)
            {
                int x,z;
                var grid=title==null?null:LookupSize(title,out x,out z);
                return grid==null?new string[0]:grid.Sizes().ToArray();
            }
            private static bool MatchStudy(string key,out StudyGrid grid)
            {
                if(Studies.Value.TryGetValue(key,out grid))return true;
                string spoken=Regex.Replace(key,@"(?<=\w)-(?=\w)"," ");
                if(spoken!=key && Studies.Value.TryGetValue(spoken,out grid))return true;
                if(SingularStudy(spoken,out grid))return true;
                var prefix=Regex.Match(spoken,@"^(?:an? |the )?(?:(?<air>aircraft|aero ?plane|air ?plane|plane|jet)|car|automotive|automobile|vehicle) ");
                if(!prefix.Success)return false;
                string section=prefix.Groups["air"].Success?"Aircraft":"Cars";
                string part=spoken.Substring(prefix.Length);
                // Do not offer a car door for "airplane doors", or a gaming
                // mouse simply because a request ends with the word "mouse".
                string named=(section=="Aircraft"?"aircraft ":"car ")+part;
                if(Studies.Value.TryGetValue(named,out grid) || SingularStudy(named,out grid))return grid.Section==section;
                if(part=="engine")return false;
                if(Studies.Value.TryGetValue(part,out grid) || SingularStudy(part,out grid))return grid.Section==section;
                return false;
            }
            private static bool SingularStudy(string word,out StudyGrid grid)
            {
                grid=null;
                if(word.EndsWith("ies",StringComparison.Ordinal) && Studies.Value.TryGetValue(word.Substring(0,word.Length-3)+"y",out grid))return true;
                if(Regex.IsMatch(word,@"(?:ch|sh|ss|x)es$") && Studies.Value.TryGetValue(word.Substring(0,word.Length-2),out grid))return true;
                return word.Length>2 && word.EndsWith("s",StringComparison.Ordinal) && !word.EndsWith("ss",StringComparison.Ordinal) &&
                    Studies.Value.TryGetValue(word.Substring(0,word.Length-1),out grid);
            }
            private const string StudyRows=@"
Airliner/aeroplane/airplane/plane/jet/aircraft/passenger jet/passenger plane/jet airliner/aero plane/air plane/fixed wing aircraft/passenger aircraft/commercial aeroplane/commercial airplane/passenger airliner/commercial jet/jet plane/jet aircraft/twin engine jet/twin engine airliner/airliner jet|airliner|24000|22000|The wings carry the engines on pylons. The tail surfaces provide stability and control. Separate the sections to inspect the cabin and fan ducts.
Car/automobile/motor car/saloon/sedan/vehicle/whip/passenger car/road car/family car/four door car/sedan car/saloon car/auto|saloon|4500|1850|Lift the roof, glazing and body panels to reveal the floor, power unit and running gear. The wheels separate from their hubs.
Electric car/ev/electric vehicle/battery electric vehicle/ev car/bev/battery powered car|electric|4650|1900|The tray sits low between the axles. The rear drive unit powers the wheels without a conventional prop shaft.
Cockpit/flight deck/aeroplane cockpit/aircraft cockpit/pilot cockpit/airplane cockpit/plane cockpit/jet cockpit|cockpit|2100|2400|Two crew stations share a centre console beneath the instrument panel.
Aircraft seat/airline seat/passenger seat|seat|550|500|Seat rails carry a frame with a separate cushion, reclining back and armrests.
Car seat/bucket seat|carseat|530|540|Sliding runners carry the seat frame, cushion, backrest and head restraint.
Aircraft door/cabin door/aeroplane door|door|970|120|The outer skin, bracing, inspection window and inside trim separate around the door frame.
Car door/door panel|cardoor|1120|140|The inner panel supports the glass and handle. The trim sits inside the structural frame.
Car bonnet/bonnet/car hood|hood|1450|1540|The outer panel is stiffened by a perimeter frame and transverse ribs.
Wing spar/spar/main spar/main wing spar/wing beam|spar|3100|124|The web carries shear between upper and lower caps. The stiffeners help resist local buckling.
Winglet/wing tip/wingtip/wing tip device/winglets|winglet|1420|540|The turned tip has a tapered skin and a short internal frame.
Spoiler/air brake/airbrake/flight spoiler|spoiler|1100|440|A hinged panel rises from the upper wing surface to reduce lift and add drag.
Leading edge slat/slat/wing slat/leading-edge slat/leading edge slats|slat|1750|310|A movable leading edge section opens a slot ahead of the wing.
Engine pylon/aircraft pylon/pylon/jet pylon/engine strut|pylon|1910|250|An aerodynamic fairing surrounds the load path between wing and engine.
Fuel tank/car fuel tank/petrol tank|tank|840|620|Internal baffles limit fuel movement. A filler neck and inspection cover sit above the shell.
Aircraft fuel tank/wing tank/wing fuel tank/aviation fuel tank|wingtank|2010|1070|Ribs and baffles support the tank skins and limit spanwise surge.
Piston rod/connecting rod/conrod/con rod/engine connecting rod|rod|176|52|The small end holds the wrist pin. The web joins it to the larger crank journal bearing.
Engine valve/poppet valve/intake valve/exhaust valve/inlet valve|valve|126|42|The valve stem slides through the guide. The retainer locates the return spring above the seat.
Fuel injector/injector/petrol injector/gasoline injector/fuel injection nozzle|injector|110|24|A nozzle, needle, actuator body and connector share the injector axis.
Exhaust manifold/manifold/exhaust header/exhaust headers|manifold|465|210|Four runners take exhaust from the cylinder head into a common collector.
Wheel hub/hub bearing/wheel bearing/bearing hub/hub assembly/hub and bearing|wheelhub|145|160|A flanged hub supports an inner race, bearing sleeve and retaining nut.
Brake calliper/brake caliper/caliper/calliper/disc brake caliper/disc brake calliper/brake calipers/brake callipers|caliper|190|125|A piston drives the pad against one face of the rotor. The bridge carries the reaction to the other pad.
Suspension arm/control arm/wishbone/lower control arm/lower wishbone|arm|390|235|Two inboard bushes and an outboard joint connect the arm to the chassis and upright.
Steering rack/rack and pinion/rack and pinion steering/steering gear/rack and pinion assembly|rack|1160|85|Tie rods extend from the rack housing. The input shaft turns the pinion to move the rack.
Exhaust pipe/tailpipe/exhaust|pipe|640|76|The tube, flange, sleeve, clamp and tip slide apart along the pipe axis.
Catalytic converter/catalyst converter/cat converter|cat|375|155|An outer shield surrounds a ceramic core and transitions to inlet and outlet pipes.
Car tyre/car tire/tyre/tire/rubber tyre/rubber tire/road tyre/road tire/tyres/tires|tyre|215|640|The tread covers reinforcement belts. The sidewalls run inwards towards the two bead rings.
Headlight/headlamp/car headlight|lampunit|198|168|A reflector, light source and clear lens sit inside the headlamp housing.
Computer mouse/mouse/pc mouse/gaming mouse/wireless mouse/pc gaming mouse/optical mouse/cordless mouse/mouse for a computer/desk mouse/bluetooth mouse|mouse|115|64|Lift the buttons to see the switches, scroll wheel and optical sensor board.
Mechanical keyboard/keyboard/gaming keyboard/computer keyboard/mech keyboard/pc keyboard/keyboard assembly/qwerty keyboard/full size keyboard/wireless keyboard/typing keyboard|keys|360|135|The keycaps sit over a switch plate and a printed circuit board. Each row lifts separately.
Numeric keypad/keypad/numpad/number pad/numeric pad/number keypad/num pad/numerical keypad|pad|88|130|The number keys transmit force to contacts in the switch matrix.
Calculator/pocket calculator/electronic calculator|calc|82|150|The display and key matrix connect to the board inside the case.
Remote control/tv remote/remote/television remote/television remote control|remote|48|182|A rubber keypad presses contacts on the board. An infrared emitter sends the command.
Laptop/notebook computer/lappy/laptop computer/portable computer/gaming laptop|laptop|320|220|The screen pivots on the rear hinge. The keyboard and trackpad sit above the base.
Tablet/tablet computer/touchscreen tablet/tablet pc|tablet|168|244|The glass, display, battery and rear housing separate in layers.
Smartphone/phone/mobile phone/mobile/cell phone/mobe/smart phone/cellphone/mobile telephone/handset/touchscreen phone|phone|74|152|The display covers the battery and logic board. The camera sits at the back.
Power bank/portable charger/powerbank/battery bank/phone power bank/portable battery|power|72|130|The cell pack feeds a regulated output through a charging board.
External SSD/ssd/solid state drive/portable ssd/ssd drive/external solid state drive|ssd|60|100|Flash storage and its controller are protected by a thin enclosure.
Hard drive/hdd/hard disk/hard disk drive/disk drive/harddrive/hdd drive|disk|101|146|The spindle carries the disk beneath a read arm and sealed lid.
Network switch/ethernet switch/lan switch|switch|218|110|Front sockets connect to the switching board beneath the lid.
WiFi router/router/wi-fi router/home router/wireless router/broadband router/internet router|router|180|110|The radio board feeds two antennae. The row along the front represents network ports.
USB hub/usb splitter/usb port hub/usb splitter box|hub|110|40|The controller shares one upstream data link between the downstream sockets.
Memory module/ram stick/ram module/ram memory/memory dimm/dimm/pc ram|ram|133|31|The memory packages share a board with a row of edge contacts.
Graphics card/gpu/video card/graphics processing unit/graphics adapter/display card/gaming graphics card/pc graphics card|gpu|270|112|Two fans push air through a fin stack above the processor and board.
CPU cooler/heat sink/heatsink/processor fan/cpu heatsink/processor heatsink|cooler|110|92|A baseplate spreads heat into the fins. The fan moves air through the gaps.
Computer fan/pc fan/case fan/computer cooling fan/pc case fan/pc cooling fan/chassis fan|fan|25|120|An electric motor spins the blades inside a stationary frame.
Desk fan/table fan|deskfan|70|230|The blade hub turns on a motor shaft between protective guards.
Monitor/computer monitor/display monitor/lcd monitor/desktop monitor/gaming monitor/pc monitor/computer screen|monitor|520|300|A stand carries a back panel, display and front glass.
Television/tv/telly/flat screen tv/smart tv|tv|950|540|The back panel supports the display stack. Two feet spread the load.
Desk lamp/reading lamp/table lamp/office lamp|lamp|135|200|A weighted base supports the upright and an overhanging lamp head.
Bookshelf/bookcase/book case/book shelves|shelf|800|280|Side panels support the shelves and rear panel.
Desk/table/workbench/office desk/pc desk/computer desk/writing desk/work bench|desk|1200|650|A cross rail ties the legs together underneath the top.
Chair/dining chair|chair|440|440|The rear supports carry the backrest above the seat.
Drawer/storage drawer|drawer|480|420|The base slides between two sides and a front with a pull handle.
Toolbox/tool box/tool case/tool chest/tools box|case|460|230|The tray lifts out of the shell beneath a carrying handle.
Chessboard/chess board|chess|360|360|Eight rows of tiles sit on a backing board inside an edge frame.
Camera/digital camera/photo camera/photographic camera|camera|135|82|A lens barrel and front ring sit ahead of the image sensor and body.
Binoculars/field glasses|binocular|150|135|A hinged bridge links two optical tubes with eyepieces.
Telescope/refractor/astronomical telescope/optical telescope|scope|640|92|The main tube separates the objective lens and the eyepiece.
Water bottle/bottle/sports bottle/drinks bottle/refillable bottle|bottle|230|72|A neck joins the body to a cap and sealing insert.
Vacuum flask/thermos/flask/thermos flask/insulated flask/vacuum bottle|flask|285|90|The inner vessel and outer jacket are separated by an insulating gap.
Travel mug/mug/coffee cup/insulated mug/coffee travel mug|mug|118|88|The body, removable lid and handle are shown separately.
Bicycle wheel/bike wheel/bike rim/cycle wheel|bike|48|620|Spokes link the rim to a hub that turns on the axle.
Skateboard/longboard/skate board|board|810|205|The two trucks carry four wheels underneath the deck.
Roller skate/roller skates|skate|260|92|Two axles and four wheels support a foot plate and front stop.
Car wheel/automotive wheel/alloy wheel/wheel rim/alloy/rim/car rim/road wheel/car wheels/car wheel assembly|wheel|205|590|The tyre surrounds the rim. Spokes carry forces to the central mounting face.
Brake disc/disc brake/brake rotor/brake disk/car brake/brake discs/brake disks/brake rotors/disc brakes/disc rotor/disk brake|brake|36|280|A calliper squeezes pads against opposite sides of the rotating disc.
Brake drum/drum brake|drum|74|245|Brake shoes press outwards against the inside of the drum.
Car engine/engine/automotive engine/petrol engine/inline four/inline four engine/straight four/straight four engine/i4 engine/inline 4/inline 4 engine/four cylinder engine/4 cylinder engine/combustion engine/internal combustion engine/petrol motor|engine|500|330|Four pistons connect to a common crankshaft beneath a cylinder head.
Piston/engine piston/piston assembly/cylinder piston/car piston/pistons/engine pistons|piston|82|78|Compression rings seal the crown. The wrist pin links the piston to the connecting rod.
Crankshaft/engine crankshaft/crank shaft/engine crank|crank|455|108|Offset crankpins and counterweights sit between the main journals.
Camshaft/engine camshaft/cam shaft/overhead camshaft/inlet camshaft|cam|420|44|Offset cam lobes lift the valve followers in sequence.
Spark plug/ignition plug/sparkplug|plug|76|18|A ceramic insulator surrounds the centre electrode inside a threaded body.
Oil filter/car oil filter/engine oil filter/oil filter cartridge|oil|100|76|A cylindrical filter element sits inside the housing between the base and end plate.
Air filter/engine air filter/air filter element|air|270|170|Pleated media increases the filtering area within a sealed frame.
Radiator/car radiator/cooling radiator/vehicle radiator|rad|600|390|Coolant travels between end tanks through a bank of narrow tubes.
Intercooler/charge air cooler/charge cooler/charge-air cooler|intercooler|520|240|Compressed intake air cools as it passes between the end tanks.
Car battery/automotive battery/lead acid battery/starter battery/12v car battery|battery|250|175|A case holds six cell groups beneath the cover and two terminals.
Drive shaft/driveshaft/prop shaft/propeller shaft/drivetrain shaft/cardan shaft|drive|760|75|Two end flanges transfer torque through a hollow tube.
Shock absorber/damper/strut/shock damper/suspension damper/shock absorbers|shock|410|60|A piston rod slides through a guide into the damper body.
Clutch/clutch assembly|clutch|72|230|A friction plate is pressed against a flywheel to transmit torque.
Flywheel/engine flywheel|flywheel|46|310|The heavy rim stores rotational energy. The hub mounts to the crankshaft.
Alternator/car alternator/vehicle alternator/engine alternator|alternator|180|132|A belt pulley turns the rotor inside a fixed stator.
Turbocharger/turbo/turbo charger/exhaust turbocharger/turbo unit|turbo|170|130|The turbine and compressor share a shaft supported by a centre housing.
Steering wheel/car steering wheel|steer|74|360|Spokes connect the hand grip to the steering column hub.
Exhaust silencer/muffler/silencer/exhaust muffler/exhaust back box|silencer|440|160|Inlet and outlet pipes connect to a baffled chamber.
Aircraft propeller/aeroplane propeller/airplane propeller/propeller/prop/aircraft prop/plane prop/propeller assembly/propeller blade/propeller blades|prop|145|1450|Three pitched blades attach to a hub beneath the spinner.
Helicopter rotor/main rotor/main rotor blades/helicopter blades|heli|230|2300|Blade roots meet at a central rotating hub.
Turbine rotor/turbine wheel/turbine blades/turbine blade|turbine|72|450|A ring of blades transfers gas momentum to a turbine disc.
Compressor rotor/compressor blades/compressor blade/compressor disk|compressor|84|410|Successive blade rows compress the air along the shaft.
Jet fan/fan blades/aircraft fan/fan blade/jet engine fan/turbofan fan/fan rotor/jet engine blades/jet blade/jet blades|jetfan|250|1800|The inlet fan moves air into the bypass duct and engine core.
Landing gear/undercarriage/nose gear/aircraft landing gear/airplane landing gear/aeroplane undercarriage/aircraft undercarriage/landing wheels|landing|320|460|Twin tyres run on an axle at the foot of a telescopic strut.
Aircraft wheel/aircraft tyre/aeroplane wheel/airplane wheel/plane wheel/aircraft tire/landing gear wheel|airwheel|210|710|A split rim supports the tyre around a reinforced hub.
Wing/aircraft wing/airplane wing/aeroplane wing/main wing/wings/jet wing|wing|2500|850|A tapered wing carries skin loads through ribs to two spars.
Aileron/aircraft aileron/ailerons/wing aileron|aileron|1400|340|A hinged surface near the wing tip controls roll.
Flap/wing flap/aircraft flap/trailing edge flap/wing flaps/flaps|flap|1700|460|The flap extends behind the wing to change lift and drag.
Elevator/tailplane elevator/tail elevator/pitch control surface|elevator|1530|395|The horizontal tail surface pivots to control pitch.
Rudder/aircraft rudder/tail rudder/rudder assembly|rudder|1800|630|The rudder pivots about a vertical hinge to control yaw.
Horizontal stabiliser/horizontal stabilizer/tailplane/horizontal tail/horizontal tailplane|tail|2200|730|A stiff horizontal surface stabilises pitch.
Vertical stabiliser/vertical stabilizer/tail fin/vertical tail/vertical fin|fin|1950|830|The fin and spar form the fixed vertical tail structure.
Fuselage/aircraft fuselage/airframe body/aircraft body/plane body/body of an aircraft|fuselage|3600|1900|Frames carry the skin around a cabin floor.
Engine nacelle/nacelle/cowling/engine cowling/jet nacelle/engine casing|nacelle|2500|1600|The inlet lip and outer cowling surround the engine mounting rings.
Combustion chamber/combustor/jet engine combustor/annular combustor/burner can|combustor|560|420|An annular liner fits between two casings with an inlet and exit ring.
Exhaust nozzle/jet nozzle/jet exhaust/engine nozzle|nozzle|670|540|A tapered duct and exit ring guide exhaust flow.
Hydraulic actuator/hydraulic cylinder/actuator|hydraulic|340|82|Fluid pressure moves a piston rod inside a sealed cylinder.
Pitot tube/pitot probe/pitot sensor|probe|310|31|The forward opening communicates pressure through a hollow tube to a mounting fitting.
";

            // A bevelled prism with independent top taper and sweep. Axes Y up, X long.
            private void Tile(string name,float x,float y,float z,float w,float h,float d,float lift,
                float taper=1,float sweep=0,int sides=8,float cut=.12f)
            {
                var p=new Part(name);parts.Add(p);travel.Add(new Vector3(0,lift,0));
                int b=vertices.Count;
                for(int level=0;level<2;level++)
                {
                    for(int k=0;k<sides;k++)
                    {
                        double a=Math.PI*2*k/sides;
                        float u=(float)Math.Cos(a),v=(float)Math.Sin(a);
                        if(sides==8)
                        {
                            float c=1-cut;
                            u=k==0||k==5?-c:k==1||k==4?c:k==2||k==3?1:-1;
                            v=k==0||k==1?-1:k==2||k==7?-c:k==3||k==6?c:1;
                        }
                        vertices.Add(new Vector3(x+level*sweep+u*w*.5f*(level==0?1:taper),
                            y+(level-.5f)*h,z+v*d*.5f*(level==0?1:taper)));
                    }
                }
                for(int k=0;k<sides;k++)
                {
                    int a=b+k,c=b+(k+1)%sides;
                    Quad(p,a,c,c+sides,a+sides);
                    if(k>0 && k+1<sides)
                    {
                        p.Faces.Add(new Triangle(b,a,c));
                        p.Faces.Add(new Triangle(b+sides,c+sides,a+sides));
                        faces+=2;
                    }
                }
            }
            private void JoinFrom(int index)
            {
                while(parts.Count>index+1)
                {
                    parts[index].Faces.AddRange(parts[index+1].Faces);
                    parts.RemoveAt(index+1);travel.RemoveAt(index+1);
                }
            }
            private void Axle(string label,float x,float y,float z,float len,float inner,float outer,float dx,int n=24)
            {
                Revolve(label,new Vector3(dx,0,0),new Vector3(x,y,z),n,0,-len/2,inner,len/2,inner,len/2,outer,-len/2,outer);
            }
            private void Study(string k,int length,int width)
            {
                switch(k)
                {
                    case "mouse":MouseModel(width/(float)length);break;
                    case "keys":TypingBoard();break;
                    case "pad":case "remote":case "calc":case "laptop":
                        bool large=k=="laptop",display=k=="calc";
                        int cols=large?14:k=="remote"?3:4, rows=k=="remote"?8:5;
                        Tile("Lower shell",0,0,0,100,3,100,-45);
                        Tile("Printed circuit board",0,2.5f,0,97,1.8f,97,-21);
                        Tile("Switch plate",0,4.4f,0,99,1.8f,99,6);
                        float step=(display?70:k=="laptop"?61:90f)/rows;
                        for(int r=0;r<rows;r++){
                            int start=parts.Count;
                            for(int c=0;c<cols;c++){
                                bool space=large && r==rows-1 && c==4;
                                Tile("Key row "+(r+1),(c+.5f+(space?2.5f:0))*94/cols-47,7,(display?-23:-45)+step*(r+.5f),
                                    (space?552:86f)/cols,3,step*.86f,25+6*r,.85f);
                                if(space)c+=5;
                            }
                            JoinFrom(start);
                        }
                        if(display)Tile("LCD",0,6,-35,79,1,17,24);
                        if(k=="laptop"){
                            Tile("Trackpad",0,5.8f,32,35,1,22,26);
                            Tile("Screen housing",0,37,-51,100,69,2,72);
                            Tile("LCD panel",0,37,-49.4f,95,64,1,91);
                        }
                        if(k=="remote")Tile("Infrared emitter",0,2,-52,12,3,4,15);
                        break;
                    case "phone":case "tablet":case "ssd":case "power":case "disk":
                        Tile("Rear housing",0,0,0,100,3,100,-48);
                        Tile("Logic board",0,2.6f,-31,92,2,31,-16);
                        if(k=="disk"){
                            Tile("Spindle",0,5,15,13,6,13,5,1,0,20);
                            Tile("Platter",0,9,15,87,2,61,26,1,0,32);
                            Tile("Read arm",25,12,-3,8,2,45,43);
                        }else{
                            Tile(k=="ssd"?"Flash memory":"Cell pack",0,5,16,87,6,58,16);
                            Tile(k=="ssd"?"Controller":k=="power"?"Charge socket":"Camera module",-31,6,-33,16,4,15,38);
                        }
                        if(k=="phone")Tile("Second camera",-11,6,-33,14,4,14,51,1,0,16);
                        if(k=="power")Tile("Charge indicator",0,6,-34,20,3,6,47);
                        Tile(k=="phone"||k=="tablet"?"Display glass":"Front cover",0,k=="disk"?15:10,0,100,3,100,70);
                        break;
                    case "switch":case "router":case "hub":case "ram":case "gpu":case "cooler":
                        Tile("Baseplate",0,0,0,100,3,100,-49);
                        Tile("Board",0,3,0,97,2.8f,96,-22);
                        if(k=="gpu" || k=="cooler"){
                            for(int j=0;j<16;j++)Tile("Cooling fin "+(j+1),6*j-45,11,0,2,13,84,12);
                            int count=k=="gpu"?2:1;
                            for(int j=0;j<count;j++)Tile("Fan "+(j+1),count==1?0:48*j-24,21,0,44,6,83,58,1,0,24);
                        }else{
                            int ports=k=="hub"?4:k=="router"?5:k=="switch"?12:8;
                            for(int j=0;j<ports;j++)Tile((k=="ram"?"Chip ":"Port ")+(j+1),(j+.5f)*94/ports-47,8,k=="ram"?0:37,76f/ports,7,k=="ram"?67:25,23);
                            if(k!="ram")Tile("Cover",0,13,0,100,3,100,50);
                            else Tile("Edge contacts",0,5,43,92,1,9,48);
                            if(k=="router")foreach(int side in new[]{-1,1})Tile("Antenna "+side,43*side,38,-53,4,76,6,51);
                        }
                        break;
                    case "monitor":case "tv":
                        Tile("Rear panel",0,0,0,100,55,4,-55);
                        Tile("Display",0,0,3,97,52,2,45);
                        travel[1]=new Vector3(0,0,42);
                        Tile("Support",0,-34,0,k=="tv"?70:8,13,4,-19);
                        Tile("Foot",0,-42,0,k=="tv"?81:46,3,26,-41);
                        break;
                    case "lamp":
                        Tile("Weighted base",0,0,0,85,7,52,-43,1,0,24);
                        Tile("Upright",-26,49,0,8,91,6,-12);
                        Tile("Light housing",7,99,0,77,9,19,52);
                        Tile("Diffuser",17,92,0,51,4,16,19);
                        break;
                    case "desk":case "chair":case "shelf":case "drawer":case "case":case "chess":
                        bool legs=k=="desk"||k=="chair";
                        Tile(legs?"Top panel":"Base",0,0,0,100,4,100,legs?29:-45);
                        if(legs){
                            foreach(int i in new[]{-1,1})foreach(int j in new[]{-1,1}){
                                Tile("Leg "+parts.Count,i*43,-34,j*43,7,64,7,-25);
                                travel[parts.Count-1]+=new Vector3(26*i,0,26*j);}
                            Tile("Cross rail",0,-8,0,78,10,6,-11);
                            if(k=="chair")Tile("Backrest",0,36,-46,98,68,7,62);
                        }else if(k=="chess"){
                            for(int i=0;i<8;i++){
                                int first=parts.Count;
                                for(int j=0;j<8;j++)Tile("Tiles "+(i+1),12*j-42,3,12*i-42,11.9f,2,11.9f,18+6*i);
                                JoinFrom(first);}
                            Tile("Rear frame",0,3,-49,100,2,2,8);
                        }else{
                            float h=k=="shelf"?122:40;
                            foreach(int s in new[]{-1,1}){
                                Tile("Side "+s,48*s,h/2+2,0,4,h,100,0);travel[parts.Count-1]=new Vector3(47*s,0,0);}
                            Tile("Rear panel",0,h/2+2,-48,92,h,4,0);travel[3]=new Vector3(0,0,-48);
                            if(k=="shelf")for(int i=1;i<=4;i++)Tile("Shelf "+i,0,i*30,2,92,4,96,22*i);
                            else {Tile("Front",0,22,48,92,40,4,15);Tile("Handle",0,22,54,40,8,8,33);
                                if(k=="case"){Tile("Tray",0,29,0,90,4,88,48);Tile("Lid",0,45,0,100,6,100,80);}}
                        }
                        break;
                    case "camera":case "scope":case "binocular":
                        if(k=="camera"){Tile("Body",-24,0,0,50,55,100,-60);Tile("Shutter button",-20,31,32,16,7,14,44);}
                        if(k=="binocular")Tile("Bridge",0,0,0,21,15,29,-50);
                        foreach(int side in k=="binocular"?new[]{-1,1}:new[]{0}){
                            float z=side*29,r=k=="camera"?30:k=="binocular"?20:49;
                            Axle("Barrel "+side,k=="camera"?20:0,0,z,k=="camera"?37:70,r-4,r,0);
                            Axle("Front ring "+side,42,0,z,7,r-5,r+1,46);
                            Axle("Lens "+side,42,0,z,3,0,r-5,73);
                            if(k!="camera")Axle("Eyepiece "+side,-41,0,z,12,3,r/2,-60);
                        }break;
                    case "bottle":case "mug":case "flask":
                        Ring("Vessel",-48,-47,29,35,39);Ring("Foot",-74,-50,-47,0,39);
                        if(k=="flask")Ring("Outer jacket",-18,-46,29,43,48);
                        if(k=="mug")Tile("Handle",-8,0,46,45,14,14,57);
                        Profile("Neck",21,29,33,40,20,40,24,29,39);
                        Ring("Seal",47,40,42,15,24);Ring("Cap",73,42,50,0,26);
                        break;
                    case "board":case "skate":
                        Tile("Deck",0,6,0,100,5,90,50);
                        foreach(int i in new[]{-1,1}){
                            Tile("Truck "+i,i*34,-3,0,9,13,29,6);
                            Tile("Axle "+i,i*34,-11,0,3,3,78,-18);
                            foreach(int s in new[]{-1,1}){
                                Tile("Wheel "+parts.Count,i*34,-12,43*s,9,17,8,-45,1,0,16);
                                travel[parts.Count-1]+=new Vector3(0,0,25*s);}
                        }
                        if(k=="skate")Tile("Stop",46,-5,0,8,15,20,-32);
                        break;
                    case "airliner": PassengerAircraft();break;
                    case "saloon":case "electric": Saloon(k=="electric",width/(float)length);break;
                    case "cockpit":case "seat":case "carseat":case "cardoor":case "door":case "hood":case "spar":case "pylon":case "tank":case "wingtank":case "rod":case "valve":case "injector":case "manifold":case "wheelhub":case "caliper":case "arm":case "rack":case "pipe":case "cat":case "tyre":case "lampunit":
                        VehicleStudy(k);break;
                    default: if(k.StartsWith("air_",StringComparison.Ordinal))AircraftStudy(k.Substring(4));
                        else if(k.StartsWith("body_",StringComparison.Ordinal))CarPanel(k.Substring(5));
                        else if(k.StartsWith("life_",StringComparison.Ordinal))EverydayModel(k.Substring(5));
                        else if(k.StartsWith("t_",StringComparison.Ordinal))Transport(k.Substring(2));else Machine(k);break;
                }
                float a=length/100f,b=width/100f;
                bool vertical=k=="rudder"||k=="fin"||k=="winglet";
                float y=k=="door"||k=="cardoor"?a:k=="phone"||k=="tablet"?a*.65f:k=="shelf"||k=="desk"||k=="chair"||k=="keys"||k=="laptop"||k=="gpu"||k=="board"||k=="skate"||k=="remote"||k=="hub"||k=="ram"||k=="switch"?Math.Min(a,b):b;
                Func<Vector3,Vector3> scale=v=>vertical?new Vector3(-v.Y*b,v.X*a,v.Z*b):new Vector3(v.X*a,v.Y*y,v.Z*b);
                for(int j=0;j<vertices.Count;j++)vertices[j]=scale(vertices[j]);
                for(int j=0;j<travel.Count;j++){
                    var dir=scale(travel[j]);
                    float throwScale=k=="keys"?.47f:k=="mouse"?.52f:k=="airliner"?.83f:k=="saloon"||k=="electric"?.78f:1f;
                    if(dir.Length()>0)travel[j]=Vector3.Normalize(dir)*travel[j].Length()*Math.Max(a,b)*throwScale;
                }
            }

            private void Machine(string k)
            {
                switch(k)
                {
                    case "wheel":case "airwheel":case "bike":case "steer":
                        Ring(k=="steer"?"Grip":"Tyre",69,-14,14,k=="bike"?46:38,50);
                        Ring("Rim",42,-13,13,k=="bike"?44:35,k=="bike"?46:38);
                        Ring("Hub",-27,-34,34,5,13);
                        Axle("Axle",0,0,0,98,0,5,-72);
                        int spokes=k=="bike"?24:k=="steer"?3:k=="airwheel"?8:5;
                        for(int i=0;i<spokes;i++){
                            int first=vertices.Count;
                            Tile("Spoke "+(i+1),0,k=="bike"?28.5f:24,0,7,k=="bike"?31:22,k=="bike"?1:6,0);
                            var m=Matrix4x4.CreateRotationX((float)(2*Math.PI*i/spokes));
                            for(int j=first;j<vertices.Count;j++)vertices[j]=Vector3.Transform(vertices[j],m);
                            travel[parts.Count-1]=Vector3.Transform(new Vector3(0,36,0),m);
                        }break;
                    case "brake":case "drum":case "clutch":case "flywheel":
                        Ring("Mounting hub",-58,-45,20,6,16);
                        Ring(k=="brake"?"Rotor":k=="drum"?"Backing plate":"Flywheel",0,-14,-6,16,48);
                        if(k=="brake"){
                            Tile("Inner pad",-18,33,0,6,20,32,-36);
                            Tile("Outer pad",-2,33,0,6,20,32,38);
                            Tile("Calliper bridge",-10,54,0,46,10,40,69);
                        }else if(k=="drum"){
                            Ring("Drum",54,-6,45,43,48);
                            Ring("Shoe linings",24,2,33,37,42);
                        }else if(k=="clutch"){
                            Ring("Friction plate",29,-6,2,23,45);Ring("Pressure plate",64,2,22,22,45);
                            Ring("Release bearing",91,23,44,7,16);
                        }else{Ring("Starter ring",47,-16,-4,48,50,64);Ring("Mounting face",24,-6,4,16,26);}
                        break;
                    case "engine":
                        Tile("Crankcase",0,-25,0,99,18,64,-83);
                        Axle("Crankshaft",0,-10,0,100,0,6,-77);
                        for(int i=0;i<4;i++){
                            float x=-36+i*24;
                            Tile("Connecting rod "+(i+1),x,7,0,6,22,6,-24);
                            Tile("Piston "+(i+1),x,24,0,20,12,20,25,1,0,20);
                            Tile("Connecting cap "+(i+1),x,-1,0,11,6,11,8);
                        }
                        Tile("Cylinder head",0,36,0,100,12,54,64);
                        Tile("Cam cover",0,47,0,98,10,48,99,.84f);break;
                    case "piston":
                        Ring("Skirt",8,0,35,35,43);Ring("Crown",67,35,49,0,43);
                        for(int i=0;i<3;i++)Ring("Compression ring "+(i+1),20+14*i,16+6*i,19+6*i,43,47);
                        Tile("Connecting rod",-23,0,0,46,22,15,-53);
                        Axle("Pin",7,0,0,12,2,10,-73);break;
                    case "cam":case "crank":
                        Axle("Shaft",0,0,0,100,0,12,-80);
                        for(int j=0;j<6;j++){
                            float x=j*14-35,y=j%2==0?12:-12;
                            Axle((k=="cam"?"Lobe ":"Web ")+j,x,y,0,6,0,29,0);
                            travel[parts.Count-1]=new Vector3(x,y*4,0);
                            if(k=="crank"){Axle("Crankpin "+j,x+7,2*y,0,8,0,7,0);travel[parts.Count-1]=new Vector3(x,y*6,0);}
                        }
                        Ring("End collar",59,44,49,12,23);break;
                    case "plug":
                        Ring("Centre electrode",-75,-49,50,0,6);Ring("Ceramic insulator",56,-25,39,6,20);
                        Ring("Hex body",16,-12,8,20,48,6);Ring("Threaded body",-32,-38,-12,20,29);
                        Ring("Gasket",-53,-17,-14,29,38);break;
                    case "battery":
                        Tile("Base",0,0,0,100,5,100,-44);
                        for(int i=0;i<6;i++)Tile("Cell group "+(i+1),i*16-40,38,0,15,70,96,8*i);
                        Tile("Cover",0,76,0,100,6,100,62);
                        foreach(int s in new[]{-1,1})Tile(s<0?"Negative terminal":"Positive terminal",s*39,84,28,11,10,14,93,1,0,16);
                        break;
                    case "air":case "rad":case "intercooler":
                        for(int i=0;i<16;i++)Tile((k=="air"?"Pleat ":"Tube ")+(i+1),0,0,i*5.8f-43.5f,80,k=="intercooler"?27:12,4,20+i);
                        foreach(int s in new[]{-1,1}){
                            Tile((k=="air"?"Frame ":"End tank ")+s,45*s,0,0,10,30,100,0);
                            travel[parts.Count-1]=new Vector3(35*s,0,0);
                            Tile((k=="air"?"Seal ":"Rail ")+s,0,0,48*s,80,18,4,-35);
                        }break;
                    case "prop":case "heli":case "fan":case "deskfan":case "jetfan":case "turbine":case "compressor":case "turbo":
                        Axle("Drive shaft",0,0,0,100,0,4,-91);
                        int blades=k=="heli"?4:k=="prop"?3:k=="compressor"?13:k=="jetfan"?19:k=="turbine"?23:k=="deskfan"?5:7;
                        Rotor("Blade wheel",-8,-23,11,45,blades,14,.28f);
                        Ring("Hub lock",-57,-31,-16,4,13);
                        if(k=="prop"||k=="heli"||k=="jetfan")Profile("Spinner",-91,-50,4,-32,4,-32,13,-41,11);
                        else Ring("Inlet guard",-74,-42,-32,38,50);
                        if(k=="turbo"||k=="compressor")Rotor("Compressor stage",24,59,12,39,12,13,-.21f);
                        if(k=="prop"||k=="heli")Ring("Mounting flange",78,15,25,4,14);
                        else Ring("Shroud",78,-24,38,46,k=="deskfan"?49:50);
                        Ring("Rear bearing",105,39,48,4,15);break;
                    case "landing":
                        Axle("Axle",0,0,0,100,0,6,-76);
                        foreach(int s in new[]{-1,1}){
                            Axle("Tyre "+s,30*s,0,0,36,24,49,71*s);
                            Axle("Rim "+s,30*s,0,0,35,6,24,39*s);}
                        Tile("Sliding strut",0,37,0,15,62,15,54,1,0,20);
                        Tile("Upper strut",0,92,0,20,48,20,98,1,0,20);break;
                    case "winglet":case "slat":case "spoiler":case "wing":case "aileron":case "flap":case "elevator":case "rudder":case "tail":case "fin":
                        int ribs=k=="winglet"?3:k=="slat"?11:k=="spoiler"?12:k=="wing"?10:k=="flap"?7:k=="tail"?9:k=="fin"?8:k=="rudder"?5:k=="aileron"?6:4;
                        for(int s=-1;s<=1;s+=2){
                            int start=vertices.Count;
                            Tile(s<0?"Lower skin":"Upper skin",0,5*s,0,100,2,100,s*47);
                            Tile(s<0?"Front spar":"Rear spar",0,0,s*24,100,8,4,s*19);
                            for(int v=start;v<vertices.Count;v++){var p=vertices[v];p.Z=p.Z*(.8f-.004f*p.X)+p.X*.26f;vertices[v]=p;}
                        }
                        for(int r=0;r<ribs;r++){
                            float x=96f*r/(ribs-1)-48;
                            Tile("Rib "+(r+1),x,0,x*.26f,2,8,43*(.8f-.004f*x),0);
                            travel[parts.Count-1]=new Vector3(x*.6f,0,43);
                        }break;
                    case "fuselage":case "nacelle":case "combustor":case "nozzle":
                        if(k=="nozzle")Profile("Tapered duct",30,-40,45,40,27,40,30,-40,48);
                        else Ring("Outer skin",48,-40,40,46,49);
                        Ring("Inlet lip",-71,-50,-40,40,50);
                        Ring("Exit ring",88,40,50,k=="nozzle"?25:39,k=="nozzle"?31:49);
                        if(k=="fuselage")Tile("Floor",0,-10,0,80,3,78,-60);
                        if(k=="combustor")Ring("Inner liner",-22,-35,35,25,28);
                        if(k!="nozzle")for(int i=0;i<(k=="nacelle"?2:4);i++)Ring("Frame "+(i+1),-38+17*i,-34+20*i,-31+20*i,42,46);
                        else Ring("Mount",0,-48,-44,36,40);
                        break;
                    case "hydraulic":case "shock":case "probe":case "drive":case "silencer":case "oil":case "alternator":
                        float radius=k=="probe"?9:k=="drive"?23:k=="hydraulic"?34:k=="shock"?30:k=="oil"?45:k=="alternator"?44:50;
                        Ring("Body",-25,-34,34,radius-4,radius);
                        Ring(k=="drive"?"Input flange":"Front seal",-69,-43,-34,4,radius+4);
                        Ring(k=="drive"?"Output flange":"End cap",69,34,43,4,radius+4);
                        if(k=="oil"||k=="alternator")Ring(k=="oil"?"Filter element":"Stator",22,-28,28,24,38);
                        if(k=="alternator"){Ring("Rotor",42,-27,27,6,22);Ring("Pulley",-98,-50,-44,6,28);}
                        if(k=="silencer")for(int i=0;i<4;i++)Ring("Baffle "+i,23*i,-27+16*i,-24+16*i,10,45);
                        if(k=="shock"||k=="hydraulic")Ring("Piston",29,2,8,4,radius-5);
                        Ring(k=="probe"?"Pressure tube":"Central shaft",98,-50,50,2,4);break;
                    default:throw new InvalidOperationException("Missing study recipe");
                }
            }
        }
    }
}
