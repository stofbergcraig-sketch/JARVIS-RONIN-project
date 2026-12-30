using System;
using System.Numerics;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            private const string RoadRows=@"
Front bumper/bumper/car bumper/nose bumper|body_front|1722|346|A thin cover hides the energy absorber. A beam connects to two short crash boxes behind it.
Rear bumper/back bumper|body_rear|1783|366|A reinforcement beam sits behind the rear cover. Two reflectors and a lower trim strip attach to the outside.
Car grille/grille/radiator grille/front grill/front grille|body_grille|903|113|The vanes guide air through the opening. Lift the trim frame away to expose the horizontal bars and mounts.
Front wing/car wing/car fender/fender/wheel arch/front fender|body_arch|1179|308|A curved outer panel follows the tyre. The separate arch liner sits inside it and a lower guard closes the back edge.
Sill panel/rocker panel/side skirt/car sill|body_sill|1631|187|Inner and outer sections form a long channel. A reinforcement and a separate trim cover fit between the wheel arches.
Car roof/roof panel/roof rack|body_roof|1767|1386|The panel spans two roof rails. Transverse bows support it and two removable crossbars sit on top.
Sunroof/sliding roof/moonroof|body_sun|969|806|A sliding glass panel sits above the blind. Side runners guide the carriage and a wind deflector lifts at the front.
Boot lid/trunk lid/car boot/trunk/tailgate/boot/car trunk|body_boot|1394|869|The outer panel and stiffened inner frame lift away from the hinges. A latch secures the lower edge.
Rear spoiler/car spoiler/rear wing|body_spoiler|1530|319|A foil spans two supports. The end plates and mounting feet separate from the centre section.
Side mirror/wing mirror/door mirror/mirror assembly/side view mirror|body_mirror|269|152|The glass mounts on a tilting carrier behind the painted shell. The lower arm pivots at the door mounting plate.
Rear view mirror/rearview mirror/interior mirror|body_inmirror|251|82|The mirror glass clips to a backing shell. A ball pivot gives the mounting stem its adjustment.
Windscreen/windshield/car windscreen/front windshield/front window/car windshield/wind shield|body_glass|1477|532|Two glazing layers sandwich a polymer interlayer. The surrounding seal and lower trim separate from the glass.
Windscreen wiper/windshield wiper/wiper/wiper blade/windscreen wipers/wiper blades/windshield wipers/wipers|body_wiper|635|81|The wiper arm pivots at the drive end. A sprung carrier presses the replaceable rubber insert against the glass.
Washer pump/windscreen washer/washer bottle|body_washer|225|148|The filler feeds a shaped reservoir. A separate electric pump supplies the hose at the lower edge.
Window regulator/window motor/electric window|body_regulator|580|137|A cable pulls two sliding carriers up the guide rails. A small motor and drum drive the cable.
Door handle/car door handle/door latch|body_handle|211|82|The handle pivots in its carrier. The return lever and latch linkage fit behind the exterior trim.
Tail light/taillight/rear light/brake light/rear lamp/tail lights|body_taillight|447|135|The red lens covers separate light modules. A backplate carries the reflectors and wiring connector.
Fog lamp/fog light|body_fog|174|157|The compact reflector and lens sit inside an adjustable mounting cradle.
Indicator/turn signal/side repeater/indicator light/blinker|body_indicator|127|61|An amber lens fits over the lamp carrier. The socket connects through a seal at the rear.
Dashboard/dash/car dashboard|body_dash|1564|483|The instrument cluster faces the driver. The vents, central screen and glovebox fit above a cross-car beam.
Instrument cluster/gauge cluster/speedometer/speedo/tachometer/rev counter/instrument panel|body_clocks|446|164|Each dial has its own pointer and bezel. The two instruments and the central display share a rear board.
Infotainment display/car stereo/head unit/car radio|body_radio|227|151|The screen, faceplate and rotary controls fit the front of the unit. A circuit board and cooling fins sit behind it.
Glovebox/glove box/glove compartment|body_glove|457|331|A storage tray pivots on lower pins. A latch and damper control the front panel.
Centre console/center console/handbrake/parking brake|body_console|733|286|The console carries the handbrake lever, a switch panel and a pair of cup holders.
Seat belt/seatbelt/safety belt/seat belt retractor|body_belt|183|119|A spool stores the webbing. The return spring and locking wheel sit on opposite ends of the spindle.
Headrest/head restraint/car headrest|body_rest|283|143|Two adjustable posts carry an inner frame and cushion. The guide collars fit into the seat back.
Pedal box/car pedals/brake pedal/accelerator pedal/clutch pedal/gas pedal/accelerator and brake pedals|body_pedals|489|262|Three arms pivot beneath the mounting bracket. The pads correspond to clutch, brake and accelerator.
Car key/key fob/remote key/remote fob|body_key|89|39|The two case halves capture the switch board, coin cell and folding blade.
Car horn/horn unit|body_horn|107|127|The diaphragm vibrates above a coil. An outlet and mounting tab attach to the enclosure.
Fuse box/fusebox/blade fuse/automotive fuse|body_fuse|204|136|Rows of blade fuses share a busbar inside the box. Larger relays fit alongside them under the cover.
Engine control unit/ecu/engine computer/electronic control unit/engine control module/ecm|body_ecu|224|169|A circuit board sits in a finned housing. Two multi-pin connectors face the wiring loom.
Wiring loom/wiring harness/car wiring/engine loom/wire harness|body_loom|914|308|A main bundle branches towards three connectors. Clips keep the grouped cables in place.
Parking sensor/ultrasonic sensor|body_park|52|32|The sensing face fits through the bumper on a flexible collar. A cylindrical housing protects the electronics.
Wheel speed sensor/abs sensor|body_speed|184|94|The pickup sits beside a toothed ring. Each passing tooth changes the sensor signal.
Radiator cap/coolant cap|body_cap|58|74|A spring holds a sealing disc against its seat. The upper grip and centre valve lift out separately.
Expansion tank/coolant reservoir/header tank|body_coolant|259|182|The cap seals the filler neck. A lower hose connection and an upper return connect the tank to the cooling circuit.
Fuel filter/petrol filter/diesel filter|body_filter|198|85|A pleated element surrounds the centre tube. Fuel enters and leaves through separate fittings.
Piston rings/piston ring/ring pack|body_rings|46|93|Two compression rings sit above the oil control assembly. Each split ring has a small gap.
Timing pulley/cam pulley/cam sprocket|body_sprocket|69|172|A toothed outer ring and flanges surround the hub. The key locates the pulley on its shaft.
Crankshaft pulley/crank pulley/harmonic balancer|body_balancer|85|187|An elastic ring sits between the hub and outer inertia ring. The belt runs on the grooved rim.
Engine gasket/head gasket/cylinder head gasket|body_gasket|517|219|Four bore openings align between the block and head. Separate sealing rings surround the combustion openings.
Engine oil dipstick/dipstick|body_dip|574|53|The marked tip sits inside a guide tube. A seal below the loop handle closes the tube.
Glow plug/diesel glow plug|body_glow|142|22|A narrow heating tip extends from the threaded shell. A terminal and ceramic insulation sit at the other end.
Serpentine belt/accessory belt/fan belt/drive belt/auxiliary belt|body_serp|554|68|A continuous belt connects three pulleys. A smaller tensioning wheel takes up slack.
Fuel cap/filler cap/petrol cap|body_fuelcap|76|92|The grip, ratchet teeth, threaded plug and seal fit together around a common axis.
EV battery/ev battery pack/traction battery/electric car battery|body_evpack|1740|1325|An underfloor tray supports separate cell modules. Cooling channels, busbars and a lid complete the pack.
Electric drive unit/ev motor/electric car motor/traction motor|body_evdrive|610|389|A permanent magnet rotor turns inside the stator. The shaft drives a reduction pair inside a separate gear housing.
Charging port/charge port/ev charger socket/ev charge socket|body_socket|127|112|A flap protects the socket face. Separate contact groups and the rear cable entry sit inside the mounting box.
Pickup truck/pick up truck/pickup/pick-up truck/ute|body_pickup|5473|2069|A ladder chassis supports the cab and a separate load bed. Wheels, tailgate and bonnet move clear for inspection.
Chassis/car chassis/chassis frame/ladder chassis|body_chassis|4298|1493|Two longitudinal rails are joined by crossmembers. Front and rear attachment points carry the suspension.
Car suspension/front suspension/double wishbone/suspension/suspension system/suspension assembly|body_suspension|855|784|Upper and lower wishbones guide the upright. A coil spring and damper connect the lower arm to the frame.
";

            private void CarPanel(string k)
            {
                switch(k)
                {
                    case "front":case "rear":
                        bool rear=k=="rear";
                        Tile("Reinforcement beam",0,0,-17,91,30,28,0);Scatter(0,0,-48);
                        Tile("Energy absorber",0,0,8,95,39,21,31,.91f);
                        Tile("Outer cover",0,0,24,99,62,10,0,.95f);Scatter(0,0,48);
                        foreach(int s in Both){
                            Tile(SideName(s)+"crash box",s*28,0,-41,9,26,22,0);Scatter(19*s,0,-71);
                            if(rear){
                                Tile(SideName(s)+"reflector",s*35,-8,31,9,9,4,0);Scatter(19*s,0,82);
                            }else{
                                Tile(SideName(s)+"lower inlet",s*30,-19,31,17,14,6,0);Scatter(23*s,-25,78);
                            }
                        }
                        if(rear)Tile("Lower trim",0,-35,22,84,9,17,-36);break;
                    case "grille":
                        foreach(int s in Both){
                            Tile(s==1?"Upper frame":"Lower frame",0,75*s,0,100,15,42,32*s);
                            Tile(SideName(s)+"mount",s*47,0,0,6,135,42,0);Scatter(24*s,0,0);
                        }
                        for(int i=0;i<6;i++){
                            Tile("Grille bar "+(i+1),0,21*i-52.5f,0,90,8,41,0,.97f);
                            Scatter(0,(i-2.5f)*7,36);
                        }break;
                    case "arch":
                        for(int layer=0;layer<2;layer++){
                            int row=parts.Count;
                            for(int j=0;j<14;j++){
                                Func<int,Vector3> pos=i=>new Vector3(43*(float)Math.Cos(i*Math.PI/14),(110+layer*19)*(float)Math.Sin(i*Math.PI/14),layer*21);
                                Bar(layer==0?"Inner arch liner":"Wheel arch",pos(j),pos(j+1),8,47,new Vector3(0,0,layer==1?36:-32));
                            }
                            JoinFrom(row);
                        }
                        Tile("Rear splash guard",43,-18,-7,3,42,53,-35);
                        Tile("Front flange",-43,0,15,5,29,61,0);Scatter(-34,0,0);break;
                    case "sill":
                        Tile("Inner sill",0,0,-25,92,54,7,0);Scatter(0,0,-46);
                        Tile("Reinforcement web",0,0,0,99,5,49,0);
                        Tile("Outer sill",0,0,25,98,49,7,0,.94f);Scatter(0,0,44);
                        Tile("Lower trim",0,-27,24,99,7,35,-47);break;
                    case "roof":
                        Tile("Roof panel",0,0,0,100,3,93,23,.95f);
                        foreach(int s in Both){
                            Tile(SideName(s)+"roof rail",0,4,s*40,90,5,4,0);Scatter(0,36,s*29);
                            Tile((s<0?"Front":"Rear")+" rack crossbar",s*32,8,0,5,3,99,71);
                            Tile((s<0?"Front":"Rear")+" roof bow",s*21,-3,0,7,3,87,-42);
                        }break;
                    case "sun":
                        Tile("Glass",0,6,0,92,3,89,57);
                        Tile("Sliding blind",0,-4,0,91,2,85,-53);
                        foreach(int s in Both){Tile(SideName(s)+"track",0,1,s*47,100,7,5,0);Scatter(0,0,s*39);}
                        Tile("Air deflector",-45,3,0,6,4,86,0,.83f,2);Scatter(-35,26,0);break;
                    case "boot":
                        Tile("Outer panel",0,8,0,98,7,99,44,.91f,1);
                        Tile("Inner frame",0,0,0,89,8,93,-35);
                        foreach(int s in Both)Axle(SideName(s)+"hinge",s*35,0,-45,13,1,4,s*35);
                        Tile("Boot latch",0,-6,42,9,7,11,-73);break;
                    case "spoiler":
                        Tile("Foil",0,41,0,100,7,91,48,.96f);
                        foreach(int s in Both){
                            Tile(SideName(s)+"upright",29*s,20,0,3,38,51,12,.7f);
                            Tile(SideName(s)+"end plate",49*s,40,0,1.5f,34,100,0);Scatter(33*s,0,0);
                            Tile(SideName(s)+"foot",29*s,0,0,7,5,56,-41);
                        }break;
                    case "mirror":case "inmirror":
                        bool inside=k=="inmirror";
                        Tile("Backing shell",0,0,-9,98,55,inside?11:45,0,.88f);Scatter(0,0,-49);
                        Tile("Glass carrier",0,0,inside?1:19,93,48,8,0,.9f);Scatter(0,0,23);
                        Tile("Mirror glass",0,0,inside?8:27,91,46,4,0,.92f);Scatter(0,0,62);
                        if(inside){
                            Post("Ball pivot",0,35,-10,22,0,8,36);
                            Bar("Mounting stem",new Vector3(0,37,-10),new Vector3(0,52,-47),9,7,new Vector3(0,67,0));
                        }else{
                            Bar("Mounting arm",new Vector3(-24,-25,-12),new Vector3(-53,-36,40),14,10,new Vector3(-33,-39,0));
                            Post("Folding pivot",-49,-38,36,22,3,11,-63);
                        }break;
                    case "glass":
                        for(int j=0;j<3;j++){
                            Tile(j==0?"Outer pane":j==1?"Polymer film":"Inner pane",0,0,(j-1)*2,99,104,j==1?1:2.4f,0,.76f);
                            Scatter(0,0,(j-1)*41);
                        }
                        Tile("Lower trim",0,-52,0,100,5,15,-39);
                        Tile("Top seal",0,52,0,76,4,9,35);break;
                    case "wiper":
                        Tile("Rubber blade",0,-7,0,100,9,6,-33);
                        Tile("Blade carrier",0,2,0,98,9,17,15);
                        Tile("Bridge clip",0,11,0,11,12,27,39);
                        Bar("Wiper arm",new Vector3(-47,37,0),new Vector3(1,18,0),10,14,new Vector3(0,59,0));
                        Post("Pivot",-46,21,0,27,2,5,92);break;
                    case "washer":case "coolant":
                        bool water=k=="washer";
                        Tile("Lower reservoir",0,0,0,91,58,99,-42,1.04f);
                        Tile("Upper reservoir",0,42,0,94,27,100,31,.77f);
                        Post("Filler neck",-21,65,0,21,9,12,57);
                        Post("Cover cap",-21,80,0,9,0,15,84);
                        if(water){
                            Post("Pump motor",45,-3,0,34,0,8,0);Scatter(48,0,0);
                            Axle("Washer hose",49,-23,0,28,2,4,74);
                        }else{
                            Axle("Return line",39,42,0,30,3,6,43);
                            Axle("Lower hose",47,-17,0,22,7,10,63);
                        }break;
                    case "regulator":
                        foreach(int s in Both){
                            Tile(SideName(s)+"guide rail",s*35,0,0,5,232,12,0);Scatter(32*s,0,0);
                            Tile(SideName(s)+"glass clamp",s*35,50,13,16,24,18,0);Scatter(12*s,41,25);
                            Bar(SideName(s)+"cable",new Vector3(-35,105*s,11),new Vector3(35,-105*s,11),2,2,new Vector3(0,0,s*28));
                        }
                        CrossWheel("Drive drum",0,0,20,14,3,12,64);
                        CrossWheel("Motor",0,0,-14,21,0,15,-49);break;
                    case "handle":
                        Tile("Base carrier",0,0,-14,99,42,17,0);Scatter(0,0,-37);
                        Tile("Door grip",0,0,29,89,29,14,0,.85f);Scatter(0,0,51);
                        Post("Pivot",-38,0,15,39,0,6,42);
                        Tile("Return lever",35,0,3,8,18,49,-52);
                        Axle("Latch rod",7,0,-39,62,0,4,-46);break;
                    case "taillight":case "indicator":
                        bool tail=k=="taillight";
                        Tile("Rear plate",0,0,-28,97,78,9,0);Scatter(0,0,-57);
                        Tile("Lens",0,0,29,100,85,29,0,.87f);Scatter(0,0,53);
                        for(int j=0;j<(tail?3:1);j++)CrossWheel(tail?"Reflector "+(j+1):"Amber lamp",tail?j*30-30:0,0,-7,31,4,tail?14:29,25);
                        CrossWheel("Socket",0,0,-41,21,5,11,-83);
                        if(!tail)CrossWheel("Weather seal",0,0,-32,6,11,16,-29);
                        break;
                    case "fog":
                        Ring("Bezel",-68,-49,-37,35,49);
                        Ring("Lens",-41,-37,-31,0,42);
                        Profile("Reflector",36,-27,37,16,9,17,14,-26,42);
                        Ring("Lamp socket",73,17,47,4,16);
                        Tile("Cradle",7,-42,0,69,7,85,-56);break;
                    default:CarInterior(k);break;
                }
            }
            private void CarInterior(string k)
            {
                switch(k)
                {
                    case "dash":
                        Tile("Cross-car beam",0,0,-29,100,16,17,-47);
                        Tile("Dashboard cap",0,33,0,98,13,83,44,.86f);
                        Tile("Instrument binnacle",25,7,26,27,29,24,0);Scatter(14,13,48);
                        Tile("Central display",0,8,24,17,33,8,0);Scatter(0,0,62);
                        Tile("Glove compartment",-27,-4,0,24,43,61,0);Scatter(-24,-17,33);
                        foreach(int s in Both){Tile(SideName(s)+"vent",s*43,10,27,8,19,16,0);Scatter(23*s,0,44);}
                        break;
                    case "clocks":
                        Tile("Backing board",0,0,-29,96,85,6,0);Scatter(0,0,-46);
                        Tile("Centre display",0,0,9,15,61,8,0);Scatter(0,0,64);
                        foreach(int s in Both){
                            CrossWheel(s==1?"Speed dial":"Tachometer",s*29,0,0,22,0,18,-15);
                            CrossWheel(SideName(s)+"bezel",s*29,0,13,12,18,21,55);
                            Bar(SideName(s)+"needle",new Vector3(s*29,0,13),new Vector3(s*22,12,13),1.4f,1,new Vector3(0,0,32));
                        }break;
                    case "radio":
                        Tile("Chassis",0,-11,-20,95,33,68,-35);
                        Tile("Circuit board",0,8,-18,93,3,66,36);
                        Tile("Finned cover",0,17,-18,97,5,65,61);
                        Tile("Faceplate",0,0,24,100,53,12,0);Scatter(0,0,28);
                        Tile("Display",0,0,33,67,41,4,0);Scatter(0,0,58);
                        foreach(int s in Both)CrossWheel(SideName(s)+"dial",s*41,0,36,10,0,7,79);
                        for(int i=0;i<5;i++)Tile("Heat sink fin "+(i+1),0,0,-57-i*2,81,6,1,0);
                        break;
                    case "glove":
                        Tile("Storage tray",0,-11,0,96,36,83,-39,1.04f);
                        Tile("Door panel",0,1,47,99,53,8,0,.91f);Scatter(0,0,49);
                        Tile("Latch",0,17,53,22,7,7,0);Scatter(0,31,62);
                        foreach(int s in Both)Axle(SideName(s)+"pin",s*41,-24,39,14,0,4,44*s);
                        Post("Damper",-50,9,-17,40,0,3,48);break;
                    case "console":
                        Tile("Console shell",0,0,0,99,53,99,-53,.89f);
                        Tile("Switch plate",-24,29,0,30,4,73,44);
                        foreach(int s in Both)Post(SideName(s)+"cup holder",23,31,21*s,9,14,18,34);
                        Bar("Handbrake lever",new Vector3(16,29,36),new Vector3(-28,48,36),9,15,new Vector3(-18,71,0));
                        CrossWheel("Pivot",15,27,35,19,1,4,45);break;
                    case "belt":
                        Axle("Spool",0,0,0,65,0,11,-35);
                        Ring("Webbing roll",0,-28,28,11,34);
                        Ring("Return spring",-73,-42,-31,4,26);
                        WheelTeeth("Lock wheel",39,0,0,9,29,15,63);
                        Tile("Locking pawl",36,35,0,9,9,29,45);
                        Tile("Webbing",0,31,32,55,62,3,68);break;
                    case "rest":
                        Tile("Cushion",0,29,0,100,87,81,58,.87f,0,16);
                        Tile("Inner frame",0,-18,0,72,11,39,-26);
                        foreach(int s in Both){
                            Post(SideName(s)+"post",s*28,-67,0,84,0,4,-61);
                            Post(SideName(s)+"collar",s*28,-91,0,22,4,9,-96);
                        }break;
                    case "pedals":
                        Tile("Mounting bracket",0,44,-9,97,19,35,54);
                        Axle("Pivot shaft",0,34,0,98,0,3,55);
                        for(int i=0;i<3;i++){
                            string label=new[]{"Clutch","Brake","Accelerator"}[i];
                            Tile(label+" lever",31*i-31,0,3,5,64,9,-14);
                            Tile(label+" pad",31*i-31,-31,12,i==2?11:21,i==2?36:23,9,-47);
                        }break;
                    case "key":
                        Tile("Lower shell",-17,0,0,67,16,96,-48,.99f,0,20);
                        Tile("Button board",-17,10,0,55,3,79,22);
                        Post("Coin cell",-26,14,0,5,0,13,41);
                        Tile("Upper shell",-17,21,0,67,7,95,61,.95f,0,20);
                        Tile("Key blade",32,10,0,47,5,24,0);Scatter(57,0,0);
                        Post("Pivot",11,11,0,21,0,5,78);break;
                    case "horn":
                        Ring("Diaphragm",-65,-27,-25,0,44);
                        Ring("Coil",43,0,28,9,27);
                        Ring("Housing",81,-24,31,31,45);
                        Tile("Fixing tab",0,49,0,49,12,13,48);
                        Profile("Outlet",-91,-49,38,-31,16,-29,21,-46,41);break;
                    case "fuse":
                        Tile("Box base",0,0,0,99,27,99,-51);
                        Tile("Busbar",-14,15,0,59,3,83,-19);
                        for(int i=0;i<3;i++){
                            int row=parts.Count;
                            for(int j=0;j<6;j++)Tile("Blade fuse row "+(i+1),j*10-39,26,i*24-24,7,19,14,26+i*8);
                            JoinFrom(row);
                        }
                        for(int j=0;j<3;j++)Tile("Relay "+(j+1),32,26,j*30-30,23,25,26,54);
                        Tile("Snap cover",0,43,0,99,6,99,81);break;
                    case "ecu":
                        Tile("Base plate",0,0,0,100,5,92,-48);
                        Tile("Controller board",0,7,0,91,3,83,8);
                        Tile("Processor",1,11,1,21,4,21,31);
                        Tile("Heat spreader",0,16,0,99,5,95,56);
                        int at=parts.Count;
                        for(int i=0;i<11;i++)Tile("Cooling fins",i*8-40,23,0,3,9,87,73);
                        JoinFrom(at);
                        foreach(int s in Both){Tile(SideName(s)+"connector",s*23,9,47,31,11,18,0);Scatter(0,0,41);}
                        break;
                    case "loom":
                        Axle("Main cable bundle",0,0,0,97,0,5,0);
                        for(int i=0;i<3;i++){
                            float x=28*i-28,z=i==1?-42:42;
                            Bar("Branch "+(i+1),new Vector3(x,0,0),new Vector3(x+8,0,z),5,3,new Vector3(0,0,z*.51f));
                            Tile("Connector "+(i+1),x+8,0,z,8,11,14,0);Scatter(0,0,z);
                        }
                        foreach(int s in Both)Axle(SideName(s)+"clip",s*17,0,0,4,5,9,43*s);break;
                    case "park":
                        Ring("Sensor face",-81,-49,-45,0,32);
                        Ring("Housing",23,-43,28,23,35);
                        Ring("Rubber carrier",-39,-42,-19,35,47);
                        Ring("Transducer",0,-34,9,0,21);
                        Tile("Plug",35,0,0,29,39,46,0);Scatter(64,0,0);break;
                    case "speed":
                        WheelTeeth("Tone ring",0,0,0,17,42,42,-56);
                        Axle("Hub carrier",-1,0,0,56,5,10,43);
                        Tile("Pickup",0,55,0,21,14,15,47);
                        Axle("Sensor lead",26,56,0,35,0,4,66);break;
                    case "cap":case "fuelcap":
                        bool petrol=k=="fuelcap";
                        Ring("Upper grip",-78,-49,-26,0,47,petrol?12:24);
                        Ring("Lower seal",41,21,26,9,37);
                        Ring(petrol?"Filler plug":"Valve stem",73,-23,47,0,petrol?25:7);
                        if(petrol)WheelTeeth("Ratchet wheel",0,0,0,17,34,16,13);
                        else{
                            Spring("Pressure spring",-21,13,17,2,5,-28);
                            Ring("Sealing disc",8,15,21,7,34);
                        }break;
                    case "filter":
                        Ring("Filter shell",35,-35,34,37,42);
                        Ring("Centre tube",-28,-33,33,5,8);
                        Ring("Filter media",0,-31,30,11,35);
                        foreach(int s in Both){
                            Axle(s==1?"Outlet":"Inlet",s*44,0,0,13,4,9,s*83);
                            Axle(SideName(s)+"cap",s*36,0,0,4,6,42,s*64);
                        }break;
                    case "rings":
                        for(int i=0;i<4;i++){
                            int first=parts.Count;
                            float r=i==2?39:46;
                            for(int j=0;j<24;j++){
                                Func<int,Vector3> pt=t=>new Vector3(i*18-29,r*(float)Math.Cos(t*.255),r*(float)Math.Sin(t*.255));
                                Bar(new[]{"Top ring","Second ring","Oil expander","Oil rail"}[i],pt(j),pt(j+1),6,5,new Vector3((i-1.5f)*37,0,0));
                            }
                            JoinFrom(first);
                        }break;
                    case "sprocket":
                        WheelTeeth("Pulley teeth",0,0,0,39,43,32,0);
                        Ring("Hub",-31,-45,46,7,11);
                        foreach(int s in Both)Axle(SideName(s)+"guide flange",s*22,0,0,5,11,49,62*s);
                        Tile("Key",0,6,0,58,4,3,49);break;
                    case "balancer":
                        Ring("Inner hub",-62,-42,42,8,21);
                        Ring("Elastomer",0,-26,26,21,30);
                        Ring("Inertia ring",37,-37,38,30,45);
                        for(int i=0;i<5;i++)Axle("Belt rib "+(i+1),13*i-26,0,0,5,45,49,54+7*i);
                        break;
                    case "gasket":
                        for(int i=0;i<4;i++){
                            Post("Fire ring "+(i+1),i*24-36,0,0,2.3f,9,11,23+5*i,32);
                            Post("Bore surround "+(i+1),i*24-36,0,0,1.9f,11,12,-13,32);
                        }
                        foreach(int s in Both)Tile(SideName(s)+"rail",0,0,s*21,98,2,16,-43);break;
                    case "dip":
                        Ring("Graduated stem",56,-50,19,0,2);
                        Ring("Guide tube",-36,-24,14,3,6);
                        Ring("Seal",29,14,18,2,11);
                        CrossWheel("Loop handle",32,0,0,12,12,17,65);break;
                    case "glow":
                        Ring("Heating tip",-68,-50,-18,0,9);
                        Ring("Threaded barrel",-36,-18,13,5,31);
                        Ring("Hex shoulder",19,13,21,6,47,6);
                        Ring("Ceramic collar",46,21,33,5,22);
                        Ring("Terminal",79,-18,50,0,5);break;
                    case "serp":
                        for(int i=0;i<3;i++){
                            float x=29*i-29,y=i==1?27:0;
                            CrossWheel("Accessory pulley "+(i+1),x,y,0,83,3,12,42*i-32);
                        }
                        CrossWheel("Tensioner",0,-2,0,69,2,7,-66);
                        int id=parts.Count;
                        Bar("Auxiliary belt",new Vector3(-40,7,0),new Vector3(0,41,0),3,61,new Vector3(0,0,77));
                        Bar("Auxiliary belt",new Vector3(0,41,0),new Vector3(40,7,0),3,61,new Vector3(0,0,77));
                        foreach(int s in Both)Bar("Auxiliary belt",new Vector3(40*s,7,0),new Vector3(39*s,-14,0),3,61,new Vector3(0,0,77));
                        Tile("Lower span",0,-14,0,78,3,61,0);JoinFrom(id);break;
                    default:CarStructure(k);break;
                }
            }
            private void CarStructure(string k)
            {
                switch(k)
                {
                    case "evpack":
                        Tile("Battery tray",0,0,0,99,3,100,-45);
                        Tile("Cooling plate",0,2.5f,0,96,2,97,-21);
                        for(int i=0;i<4;i++)
                        for(int j=0;j<3;j++)
                            Tile("Cell module "+(i*3+j+1),23*i-34.5f,8,31*j-31,22,9,29,21+j*7);
                        foreach(int s in Both)Tile(SideName(s)+"busbar",0,13,s*16,91,1,3,53);
                        Tile("Top cover",0,16,0,99,4,99,73,.96f);break;
                    case "evdrive":
                        Ring("Motor housing",38,-48,11,28,33);
                        Ring("Motor stator",-32,-43,9,17,27);
                        Ring("Magnet rotor",-65,-43,9,4,16);
                        Ring("Drive shaft",-99,-50,41,0,4);
                        WheelTeeth("Input pinion",27,0,0,19,10,12,41);
                        WheelTeeth("Reduction wheel",27,0,34,19,22,26,69);
                        Axle("Axle output",35,0,34,30,0,5,93);
                        Tile("Gear casing",43,0,20,7,54,79,0);Scatter(52,48,0);break;
                    case "socket":
                        Tile("Mounting box",0,0,-18,100,84,48,0);Scatter(0,0,-16);
                        CrossWheel("Rear conduit",0,0,-39,21,10,21,-61);
                        CrossWheel("Socket face",0,0,12,18,27,37,34);
                        for(int i=0;i<7;i++){
                            double a=i*Math.PI/3;
                            CrossWheel("Contact "+(i+1),i==6?0:17*(float)Math.Cos(a),i==6?0:17*(float)Math.Sin(a),14,23,2,4,53);
                        }
                        Tile("Charge flap",0,0,34,91,81,7,0,.95f);Scatter(0,71,54);break;
                    case "pickup":case "chassis":
                        bool truck=k=="pickup";
                        foreach(int s in Both){
                            Tile(SideName(s)+"rail",0,5,23*s,96,7,6,-19);Scatter(0,-22,21*s);
                            for(int j=0;j<2;j++){
                                int pos=vertices.Count;
                                float x=j==0?-31:31,z=38*s;
                                string end=(j==0?"Front ":"Rear ")+SideName(s);
                                if(truck){
                                    CrossWheel(end+"wheel",x,9,z,13,2,10,34*s);
                                    CrossWheel(end+"tyre",x,9,z,14,10,16,61*s);
                                }else CrossWheel(end+"mount",x,6,s*30,9,2,5,55*s);
                                for(int m=pos;m<vertices.Count;m++){
                                    var v=vertices[m];v.X=x+(v.X-x)*.37f;vertices[m]=v;
                                }
                            }
                        }
                        for(int i=0;i<4;i++)Tile("Crossmember "+(i+1),i*24-36,5,0,5,5,40,-39);
                        if(truck){
                            Tile("Cab",-9,27,0,36,33,82,33,.76f,3);
                            Tile("Bonnet",-34,21,0,26,11,81,0,.94f);Scatter(-34,18,0);
                            Tile("Load bed",29,15,0,41,6,89,31);
                            foreach(int s in Both){Tile(SideName(s)+"bed wall",29,24,41*s,40,13,5,0);Scatter(0,27,34*s);}
                            Tile("Tailgate",49,24,0,3,13,80,0);Scatter(34,25,0);
                        }break;
                    case "suspension":
                        CrossWheel("Hub bearing",0,0,34,21,8,14,64);
                        Tile("Hub upright",0,0,21,13,59,7,0);Scatter(0,0,26);
                        foreach(int s in Both){
                            foreach(int j in Both)
                                Bar((s<0?"Lower ":"Upper ")+(j<0?"forward arm":"rear arm"),
                                    new Vector3(37*j,s*26,-37),new Vector3(0,s*26,19),5,5,new Vector3(20*j,32*s,0));
                        }
                        int begin=vertices.Count,g=parts.Count;
                        Ring("Damper housing",40,-29,0,3,6);
                        Ring("Damper rod",-44,-13,34,0,3);
                        Spring("Coil spring",-24,27,11,1.3f,7,78);
                        var tilt=Matrix4x4.CreateRotationZ((float)Math.PI/2);
                        for(int j=begin;j<vertices.Count;j++)vertices[j]=Vector3.Transform(vertices[j],tilt);
                        for(int j=g;j<travel.Count;j++)travel[j]=Vector3.Transform(travel[j],tilt);
                        break;
                    default:throw new InvalidOperationException("Missing road vehicle model.");
                }
            }
        }
    }
}
