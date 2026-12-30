using System;
using System.Numerics;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            private const string EverydayRows=@"
Solar panel/solar panels/pv panel/photovoltaic panel/solar module/pv module/photovoltaic module|life_solar|1722|1134|The glass and backsheet protect the solar cells. The cells link in rows and a junction box carries the electrical connections behind the panel.
3D printer/three d printer/filament printer/fdm printer/fused deposition printer/desktop 3d printer/3d filament printer/three dee printer|life_print|460|466|The print head travels across the gantry while the bed moves underneath it. Separate the frame, spool and extruder to follow the filament path.
Inkjet printer/office printer/printer/desktop printer|life_inkjet|437|341|Ink cartridges ride on the print carriage. The roller feeds paper under the head and the output tray catches it.
Electric drill/power drill/cordless drill/drill/drill driver/hand drill/battery drill|life_drill|243|79|A battery in the handle supplies the motor. A reduction gear connects it to the chuck at the front.
Drill chuck/chuck/keyless chuck|life_chuck|92|51|Three jaws move together to centre a bit. The sleeve turns around the threaded body behind them.
Game controller/gamepad/games controller/console controller/controller/joypad/pad controller/gaming controller|life_pad|164|108|Two grips surround the button board. The thumbsticks, direction pad and four face buttons lift clear of the shell.
Computer keyboard switch/key switch/mechanical switch/keyswitch/keyboard switch/mechanical key switch/mechanical keyboard switch|life_keys|18|18|The stem slides inside the switch housing. A spring returns it when the keycap is released.
Computer processor/microprocessor/cpu/processor/computer chip/central processing unit/cpu chip/pc processor|life_cpu|46|45|The lid spreads heat from the silicon die. A substrate routes the contacts to the underside of the package.
Motherboard/mother board/mainboard/pc motherboard/main board/system board/mobo|life_main|305|244|The processor socket, memory slots, expansion slots and power connectors all sit on the same board.
Desktop computer/pc/computer/gaming pc/desktop pc/computer tower/gaming computer/pc tower/pc build/gaming rig|life_pc|484|244|A side panel reveals the mainboard, graphics card, storage, power supply and fans. Separate them to see the space each occupies.
Computer power supply/power supply unit/power supply/psu/atx power supply/pc psu|life_psu|152|141|A fan moves air across the heat sinks. The transformer and output connectors sit on the circuit board below.
USB stick/memory stick/flash drive/usb flash drive/thumb drive/usb memory stick/pen drive/usb thumb drive|life_usb|68|21|The case encloses the controller and flash memory. A metal shell surrounds the contacts at the plug.
Earbuds/wireless earbuds/earphones/bluetooth earbuds|life_ear|64|47|Two small speaker modules lift out of their charging recesses. The battery sits below the charging contacts.
Headphones/over ear headphones/headset/studio headphones|life_cans|192|91|Each ear cup holds a driver behind a cushion. The headband and adjustable arms support the two sides.
Microphone/mic/studio microphone/podcast mic/podcast microphone|life_mic|189|62|The grille protects a capsule that converts pressure changes into an electrical signal. The connector sits behind the electronics.
Camera tripod/tripod|life_tripod|868|878|Three legs meet at the head. A centre column carries the mounting plate and an adjustable handle controls the tilt.
Smartwatch/smart watch/fitness watch/fitness tracker|life_watch|186|43|The display sits above a controller and battery. The two straps attach to the watch body on opposite sides.
Wristwatch/watch/analogue watch/mechanical watch|life_clock|194|46|The hands share a central spindle above the dial. A gear train sits between the face and the rear cover.
Washing machine/washer appliance|life_wash|601|622|The clothes drum turns inside the outer tub. The front door, rear pulley and control fascia surround it.
Dishwasher/dish washer|life_dish|599|587|Two racks sit above a rotating spray arm. A pump circulates water under the lower basket.
Kettle/electric kettle/tea kettle|life_kettle|234|221|A concealed heating plate sits above the electrical base. The spout, lid and handle separate from the vessel.
Coffee grinder/bean grinder|life_grind|183|159|Beans fall between a pair of burrs. A motor turns the lower burr above the collection cup.
Air fryer/airfryer|life_fryer|328|343|A fan circulates hot air past the heating element and through the removable food basket.
Hair dryer/hairdryer/blow dryer|life_dryer|274|102|A fan draws air through the rear guard. The heater and tapering outlet sit in front of it.
Electric toothbrush/toothbrush|life_brush|238|35|The replaceable head couples to the drive shaft. The motor and rechargeable cell fit inside the handle.
Lawn mower/lawnmower/mower|life_mower|810|516|The deck encloses a rotating cutter below the motor. Wheels support the deck and the handle rises towards the operator.
Electric scooter/e scooter/kick scooter/scooter/e-scooter/escooter|life_scoot|1120|475|A steering column folds towards the deck. The front fork and rear hub locate the wheels at either end.
Bicycle pedal/bike pedal/pedal|life_pedal|109|89|The body runs on bearings around a spindle. Tread blocks attach to the pedal faces.
Bicycle chain/roller chain/bike chain|life_chain|182|24|Inner plates, outer plates, pins and rollers alternate along the chain. Separate the rows to see which parts pivot.
Skateboard truck/skate truck|life_truck|159|78|The hanger carries the axle. The kingpin compresses two bushings against the baseplate.
Wind turbine/wind generator/windmill generator/wind power generator/wind energy turbine|life_wind|8250|8810|Three blades drive a hub in front of the nacelle. A generator sits behind the shaft at the top of the tower.
Space telescope/orbital telescope/space observatory|life_scope|8900|7120|A primary mirror sits at the back of the optical tube. Side panels provide power to the instruments.
Satellite/orbiting satellite/communications satellite|life_sat|2600|7300|Solar arrays extend from a central service module. A dish and two antennas attach to the instrument deck.
Sailing boat/sailboat/yacht/sailing yacht|life_yacht|7870|2650|A tapered hull carries the deck and mast. The boom, mainsail, rudder and keel separate from their attachment points.
Submarine/submersible|life_sub|14600|3480|The pressure hull lies inside the outer fairing. The sail, control surfaces and propulsor sit outside it.
Greenhouse/glasshouse|life_green|3054|2372|Glazing panels sit between posts on a perimeter rail. Two sloping roof sections meet at the ridge.
";

            private void EverydayModel(string k)
            {
                switch(k)
                {
                    case "solar":
                        Tile("Backsheet",0,0,0,98,.5f,98,-43);
                        for(int i=0;i<6;i++){
                            int at=parts.Count;
                            for(int j=0;j<10;j++)
                                Tile("Cell column "+(i+1),9.5f*j-42.75f,.69f,15.5f*i-38.75f,9.1f,.54f,15,19+i*1.9f);
                            JoinFrom(at);Scatter(0,11,(i-2.5f)*8);
                            Tile("Interconnect "+(i+1),0,1,15.5f*i-38.75f,94,.14f,.52f,28);
                        }
                        Tile("Front glass",0,1.5f,0,98,.72f,98,54);
                        Tile("Junction box",34,-2,0,11,3.2f,18,-73);
                        foreach(int s in Both){
                            Tile(SideName(s)+"rail",0,.3f,49*s,98,3,2,0);Scatter(0,0,29*s);
                            Tile(s<0?"Lower frame":"Upper frame",49*s,.3f,0,2,3,100,0);Scatter(28*s,0,0);
                        }break;
                    case "print":
                        Tile("Base",0,1,0,91,8,94,-62);
                        Tile("Heated bed",0,10,4,61,4,65,0);Scatter(0,-19,28);
                        Tile("Print sheet",0,12.5f,4,61,1,65,0);Scatter(0,6,49);
                        foreach(int s in Both){
                            Tile(SideName(s)+"upright",41*s,49,0,5,89,7,0);Scatter(42*s,0,0);
                            Post(SideName(s)+"lead screw",34*s,49,0,87,0,1.6f,0,12);Scatter(24*s,13,0);
                            Tile(SideName(s)+"bed guide",21*s,6,0,3,3,87,-29);
                        }
                        Tile("Gantry",0,61,0,85,7,5,32);
                        Tile("Upper beam",0,94,0,88,5,8,54);
                        Tile("Extruder",-6,60,9,14,16,12,0);Scatter(0,20,52);
                        Post("Nozzle",-6,49,10,6,.4f,2,0,12);Scatter(0,-21,36);
                        CrossWheel("Filament spool",21,114,0,17,6,17,-43);
                        Tile("Control screen",31,13,39,17,12,5,0);Scatter(37,5,31);break;
                    case "inkjet":
                        Tile("Bottom tray",0,1,0,98,7,82,-49);
                        Tile("Output tray",0,8,32,64,3,50,0);Scatter(0,0,38);
                        Axle("Paper roller",0,17,-17,92,2,6,-64);
                        Axle("Carriage rail",0,29,3,97,0,2,57);
                        Tile("Print head",18,23,10,27,9,17,0);Scatter(0,0,39);
                        for(int j=0;j<4;j++)Tile(new[]{"Black cartridge","Cyan cartridge","Magenta cartridge","Yellow cartridge"}[j],
                            j*6+9,35,10,5,15,11,41+j*6);
                        Tile("Top lid",0,48,0,99,9,91,83,.95f);
                        foreach(int s in Both){Tile(SideName(s)+"case",47*s,24,-2,5,42,78,0);Scatter(36*s,0,0);}
                        break;
                    case "drill":
                        Ring("Motor case",57,1,42,31,40);
                        Ring("Drive motor",35,4,38,0,29);
                        Ring("Reduction stage",-23,-20,2,4,32);
                        Profile("Chuck",-69,-45,3,-19,3,-19,24,-27,24,-44,13);
                        Ring("Bit",-98,-52,-30,0,3,6);
                        Tile("Handle",17,-83,0,24,102,43,-37,.9f,-9);
                        Tile("Trigger",-1,-47,0,9,23,21,0);Scatter(-31,-19,0);
                        Tile("Battery pack",13,-151,0,57,33,95,-82,.86f);break;
                    case "chuck":
                        Profile("Chuck sleeve",38,-35,22,-16,32,31,32,31,48,-17,48,-35,35);
                        Ring("Drive body",69,1,48,8,29);
                        Ring("Jaw nut",3,-16,0,16,30);
                        for(int j=0;j<3;j++){
                            int pos=vertices.Count,idx=parts.Count;
                            Bar("Jaw "+(j+1),new Vector3(-49,4,0),new Vector3(-3,17,0),7,7,new Vector3(-33,39,0));
                            TurnBank(pos,idx,j*2.0943951f,Vector3.Zero);
                        }break;
                    case "pad":
                        Tile("Lower shell",0,0,-13,94,11,63,-49,.96f,0,24);
                        Tile("Button board",0,8,-15,83,5,44,-16);
                        Tile("Top cover",0,14,-13,95,7,61,33,.92f,0,28);
                        foreach(int s in Both){
                            Tile(SideName(s)+"grip",s*36,3,8,22,25,76,0,.89f,0,18);Scatter(27*s,0,15);
                            Post(SideName(s)+"thumbstick",s*17,23,3,13,0,7,58);
                        }
                        Tile("D-pad",-32,20,-24,16,5,6,58);
                        Tile("D-pad rocker",-32,22,-24,6,3,17,62);
                        for(int i=0;i<4;i++)Post("Face button "+(i+1),32+7*(float)Math.Sin(i*Math.PI/2),21,
                            -23+10*(float)Math.Cos(i*Math.PI/2),7,0,3.2f,61);
                        break;
                    case "keys":
                        Tile("Lower housing",0,2,0,76,27,76,-46);
                        int start=vertices.Count,springIndex=parts.Count;
                        Spring("Return spring",12,39,12,1.9f,5,22);
                        var rotate=Matrix4x4.CreateRotationZ((float)Math.PI/2);
                        for(int j=start;j<vertices.Count;j++)vertices[j]=Vector3.Transform(vertices[j],rotate);
                        travel[springIndex]=new Vector3(0,13,0);
                        Tile("Top housing",0,28,0,73,19,73,44,.87f);
                        Tile("Slider stem",0,46,0,24,23,24,67);
                        Tile("Keycap",0,70,0,99,28,99,99,.73f);
                        foreach(int s in Both)Tile(SideName(s)+"contact",s*19,-23,0,5,28,14,-71);
                        break;
                    case "cpu":
                        Tile("Package substrate",0,0,0,100,4,100,-23);
                        Tile("Silicon die",0,3.5f,0,43,3,38,18);
                        Tile("Interface layer",0,5.2f,0,44,.4f,39,42);
                        Tile("Heat spreader",0,9,0,85,7,85,71,.87f);
                        int baseRow=parts.Count;
                        for(int i=0;i<10;i++)for(int j=0;j<10;j++)
                            Tile("Contact array",9*i-40.5f,-2.6f,9*j-40.5f,5,1,5,-54);
                        JoinFrom(baseRow);break;
                    case "main":
                        Tile("Multilayer board",0,0,0,99,2,98,-47);
                        Tile("CPU socket",-16,6,9,23,9,27,49);
                        Tile("Chipset",9,4,33,14,5,16,35);
                        Tile("Rear connectors",-41,7,12,13,12,70,23);
                        for(int i=0;i<4;i++)Tile("Memory slot "+(i+1),15+6*i,4,21,3,6,47,36+i*5);
                        for(int j=0;j<3;j++)Tile("Expansion slot "+(j+1),-7,5,-39+9*j,55,7,3,29+j*7);
                        Tile("Power connector",43,5,28,6,9,30,73);break;
                    case "pc":
                        Tile("Floor",0,0,0,100,4,99,-66);
                        Tile("Top",0,171,0,100,4,99,63);
                        Tile("Mainboard tray",0,92,-42,92,147,5,0);Scatter(0,0,-65);
                        Tile("Motherboard",9,103,-36,66,104,4,0);Scatter(0,0,-32);
                        Tile("Processor cooler",9,125,-11,26,39,44,0);Scatter(0,13,61);
                        Tile("Graphics card",4,73,-6,65,12,58,0);Scatter(0,-21,51);
                        Tile("Power supply",24,21,0,41,37,79,-38);
                        Tile("Storage",-26,18,0,27,12,51,-22);
                        for(int j=0;j<3;j++)Axle("Front fan "+(j+1),-43,44+j*49,0,9,4,23,-46);
                        Tile("Side panel",0,85,49,100,168,2,0);Scatter(0,0,89);break;
                    case "psu":
                        Tile("Lower case",0,0,0,99,4,97,-45);
                        Tile("Main board",0,6,0,93,3,88,-19);
                        Tile("Transformer",-18,18,4,26,21,31,25);
                        for(int i=0;i<5;i++)Tile("Heat sink "+(i+1),i*5+9,19,0,2,23,52,38+i*4);
                        Tile("Output connectors",0,26,43,86,37,7,0);Scatter(0,0,41);
                        Post("Fan frame",0,39,0,10,35,42,78,32);
                        Post("Fan motor",0,39,0,10,0,9,55);
                        Tile("Case lid",0,46,0,99,4,99,91);break;
                    case "usb":
                        Tile("Bottom cover",-14,0,0,71,14,95,-39);
                        Tile("Upper cover",-14,23,0,71,12,95,54);
                        Tile("Flash board",-7,11,0,76,6,79,-11);
                        Tile("Controller",5,16,0,16,4,47,22);
                        Tile("Memory chip",-24,16,0,26,4,62,31);
                        Tile("USB connector",34,12,0,29,23,62,0);Scatter(53,0,0);break;
                    default:HomeMachine(k);break;
                }
            }
            private void HomeMachine(string k)
            {
                switch(k)
                {
                    case "ear":
                        Tile("Charging case",0,-7,0,99,46,99,-55,.95f,0,24);
                        Tile("Battery",0,17,0,70,6,50,-18);
                        Tile("Charging plate",0,22,0,89,4,76,24,.91f,0,22);
                        Tile("Case lid",0,69,0,98,13,98,92,.84f,0,24);
                        foreach(int s in Both){
                            Post(SideName(s)+"stem",s*21,38,0,26,0,6,0);Scatter(s*22,39,0);
                            Axle(SideName(s)+"driver",s*22,51,0,18,0,12,0);Scatter(s*29,62,0);
                            Axle(SideName(s)+"ear tip",s*37,51,0,11,5,9,s*64);
                        }break;
                    case "cans":
                        int arch=parts.Count;
                        for(int j=0;j<20;j++){
                            Func<int,Vector3> pt=i=>new Vector3(42*(float)Math.Cos(i*Math.PI/20),36+78*(float)Math.Sin(i*Math.PI/20),0);
                            Bar("Headband",pt(j),pt(j+1),5,24,new Vector3(0,73,0));
                        }
                        JoinFrom(arch);
                        foreach(int s in Both){
                            Tile(SideName(s)+"slider",42*s,25,0,4,37,16,0);Scatter(23*s,38,0);
                            Axle(SideName(s)+"cup",43*s,0,0,12,0,33,63*s);
                            Axle(SideName(s)+"driver",32*s,0,0,7,0,25,34*s);
                            Axle(SideName(s)+"cushion",22*s,0,0,12,21,35,15*s);
                        }break;
                    case "mic":
                        Profile("Grille",-66,-50,0,-49,0,-44,25,-36,37,-13,37,-13,41,-38,41,-47,28,-50,10);
                        Ring("Capsule",-26,-36,-22,0,26);
                        Ring("Body",41,-12,37,24,32);
                        Tile("Signal board",11,0,0,44,5,41,-49);
                        Ring("Output connector",79,31,49,7,20);break;
                    case "tripod":
                        for(int i=0;i<3;i++){
                            Func<float,Vector3> pt=r=>new Vector3(r*(float)Math.Cos(i*2*Math.PI/3),0,r*(float)Math.Sin(i*2*Math.PI/3));
                            Bar("Tripod leg "+(i+1),pt(6)+new Vector3(0,71,0),pt(53),5,5,pt(34),.58f);
                            var foot=pt(53);Post("Foot "+(i+1),foot.X,1,foot.Z,4,0,4,-21);
                        }
                        Post("Centre column",0,66,0,43,0,3,26);
                        Post("Pan head",0,89,0,9,0,9,47);
                        Tile("Quick release plate",0,95,0,27,4,15,69);
                        Bar("Tilt handle",new Vector3(3,87,0),new Vector3(41,73,0),3,3,new Vector3(31,29,0));break;
                    case "watch":case "clock":
                        bool digital=k=="watch";
                        Post("Case",0,0,0,18,15,23,-44,32);
                        Post("Rear cover",0,-10,0,3,0,23,-69,32);
                        foreach(int s in Both){Tile(SideName(s)+"strap",s*31,0,0,38,5,55,0);Scatter(s*39,0,0);}
                        if(digital){
                            Tile("Battery",0,-3,0,16,7,17,-19);
                            Tile("Watch board",0,3,0,17,3,18,13);
                            Post("OLED display",0,9,0,4,0,20,31,32);
                        }else{
                            for(int i=0;i<3;i++)Post("Gear "+(i+1),i*6-6,1,0,6,1,2.8f,12+i*9);
                            Post("Watch face",0,9,0,2,1,21,42,32);
                            Tile("Minute hand",0,11,6,1,1,17,58);
                            Tile("Hour hand",4,13,0,9,1,2,66);
                            Post("Spindle",0,8,0,12,0,.75f,29);
                        }
                        Post("Crystal",0,16,0,2,0,22,87,32);break;
                    case "wash":
                        Tile("Base",0,-49,0,98,7,96,-63);
                        Tile("Control panel",0,57,41,99,16,12,54);
                        CrossWheel("Outer tub",0,0,0,69,39,44,-42);
                        CrossWheel("Laundry drum",0,0,0,63,33,37,21);
                        CrossWheel("Drive pulley",0,0,-42,5,4,27,-81);
                        CrossWheel("Front door",0,0,41,11,27,38,62);
                        CrossWheel("Door glass",0,0,44,5,0,27,95);
                        foreach(int s in Both){Tile(SideName(s)+"panel",s*48,2,0,3,99,97,0);Scatter(51*s,0,0);}
                        break;
                    case "dish":
                        Tile("Rear panel",0,17,-47,99,128,5,0);Scatter(0,0,-52);
                        Tile("Floor",0,-45,0,99,6,96,-42);
                        Tile("Drop down door",0,17,47,99,128,8,0);Scatter(0,0,73);
                        foreach(int s in Both){
                            int row=parts.Count;
                            for(int j=0;j<10;j++)Tile(s<0?"Lower rack":"Upper rack",j*9-41,24*s+9,0,1,1,73,s*32);
                            foreach(int j in Both)Tile("Crossbar",0,24*s+10,j*32,89,1,1,s*32);
                            JoinFrom(row);
                        }
                        Tile("Spray arm",0,-29,0,73,4,9,-14);
                        Post("Pump",0,-55,0,17,0,13,-69);break;
                    case "kettle":
                        Post("Power base",0,-4,0,8,0,40,-71,36);
                        Post("Heating plate",0,4,0,6,0,33,-35,32);
                        Post("Vessel",0,42,0,70,31,34,6,40);
                        Post("Lid",0,80,0,6,0,34,44,36);
                        Post("Lid button",0,86,0,7,0,9,69);
                        Tile("Spout",-37,64,0,18,24,21,0,.69f,-9);Scatter(-52,17,0);
                        int at=parts.Count;
                        Tile("Handle",49,43,0,6,53,9,0);Scatter(49,0,0);
                        foreach(int s in Both)Tile("Handle fixing",41,43+25*s,0,17,5,9,0);
                        JoinFrom(at);break;
                    case "grind":
                        Post("Stand",0,0,0,8,0,40,-61,28);
                        Post("Collection cup",0,25,0,40,30,34,-21,28);
                        Post("Motor",0,57,0,22,0,17,0);
                        Post("Rotating burr",0,72,0,5,0,26,25);
                        Post("Fixed burr",0,79,0,6,11,26,51);
                        Tile("Bean hopper",0,99,0,45,31,45,91,1.83f,0,32);break;
                    case "fryer":
                        Tile("Cooking chamber",0,0,0,99,69,95,-32,.95f);
                        Tile("Basket",0,0,47,83,49,7,0);Scatter(0,0,54);
                        Tile("Handle",0,0,56,13,41,12,0);Scatter(0,0,87);
                        Post("Heating ring",0,36,0,4,25,32,28);
                        Post("Fan assembly",0,47,0,13,0,22,56);
                        Tile("Control lid",0,59,0,97,11,94,82,.85f);break;
                    case "dryer":
                        Ring("Rear guard",91,39,49,0,41);
                        Ring("Fan casing",48,-19,38,37,41);
                        Rotor("Intake fan",19,19,10,36,9,11,.41f);
                        Spring("Heater coil",-16,4,24,1.4f,5,-28);
                        Profile("Outlet nozzle",-86,-50,17,-20,34,-20,39,-50,22);
                        Tile("Hand grip",16,-68,0,19,58,29,-59,.89f,-7);break;
                    case "brush":
                        Ring("Handle",31,-4,49,26,39);
                        Ring("Rechargeable cell",72,14,44,0,21);
                        Ring("Motor",-26,-9,12,0,19);
                        Ring("Drive spindle",-48,-37,-9,0,6);
                        Tile("Brush head",-42,0,0,18,19,37,0);Scatter(-71,0,0);
                        int b=parts.Count;
                        for(int i=0;i<6;i++)Tile("Bristles",-49+i*2.6f,17,0,1.8f,17,33,44);
                        JoinFrom(b);break;
                    default:LeisureModel(k);break;
                }
            }
            private void LeisureModel(string k)
            {
                switch(k)
                {
                    case "mower":
                        Tile("Mower deck",0,18,0,88,11,89,24,.84f,0,24);
                        Post("Motor",0,36,0,26,0,23,59);
                        Tile("Rotor",0,9,0,68,2,9,-51);
                        Bar("Handle",new Vector3(31,18,0),new Vector3(58,81,0),4,4,new Vector3(38,28,0));
                        foreach(int i in Both)foreach(int s in Both)
                            CrossWheel((i<0?"Front ":"Rear ")+SideName(s)+"wheel",i*32,11,42*s,11,2,11,37*s);
                        break;
                    case "scoot":
                        Tile("Deck",0,15,0,73,6,29,-48);
                        Tile("Battery",1,10,0,51,4,23,-21);
                        Bar("Steering column",new Vector3(-39,26,0),new Vector3(-32,178,0),4,6,new Vector3(-42,18,0));
                        CrossWheel("Handlebar",-32,177,0,98,0,3,0);Scatter(0,46,0);
                        Tile("Fork",-40,18,0,3,24,9,0);Scatter(-29,0,0);
                        foreach(int s in Both){
                            int at=vertices.Count;
                            CrossWheel((s<0?"Front":"Rear")+" wheel",s*41,18,0,11,4,18,s*38);
                            CrossWheel((s<0?"Front":"Rear")+" hub",s*41,18,0,16,1,4,s*61);
                            for(int j=at;j<vertices.Count;j++){
                                var p=vertices[j];p.X=41*s+(p.X-41*s)*.43f;vertices[j]=p;
                            }
                        }break;
                    case "pedal":
                        Axle("Spindle",0,0,0,100,0,6,-73);
                        Axle("Pedal body",0,0,0,69,9,14,38);
                        foreach(int s in Both){
                            Axle(SideName(s)+"bearing",s*29,0,0,9,6,9,s*53);
                            Tile(SideName(s)+"tread",0,0,s*36,78,14,19,0);Scatter(0,0,s*43);
                            Tile(SideName(s)+"end plate",s*36,0,0,7,12,68,0);Scatter(27*s,0,0);
                        }break;
                    case "chain":
                        int row=parts.Count;
                        for(int i=0;i<8;i++)CrossWheel("Rollers",i*12-42,0,0,37,2,5,0);
                        JoinFrom(row);
                        row=parts.Count;
                        for(int i=0;i<8;i++)CrossWheel("Pins",i*12-42,0,0,81,0,2,-65);
                        JoinFrom(row);
                        foreach(int s in Both){
                            row=parts.Count;
                            for(int i=0;i<4;i++){Tile(SideName(s)+"inner plates",24*i-36,0,s*22,20,18,6,0);Scatter(0,0,s*35);}
                            JoinFrom(row);
                            row=parts.Count;
                            for(int i=0;i<3;i++){Tile(SideName(s)+"outer plates",24*i-24,0,s*32,20,18,6,0);Scatter(0,0,s*65);}
                            JoinFrom(row);
                        }break;
                    case "truck":
                        Axle("Axle",0,0,0,100,0,4,-64);
                        Axle("Hanger",0,0,0,72,4,9,0);Scatter(0,-43,0);
                        Tile("Baseplate",0,31,11,54,6,79,60);
                        Post("Kingpin",0,11,19,58,0,4,95);
                        Post("Upper bushing",0,22,19,11,4,10,36);
                        Post("Lower bushing",0,-6,19,11,4,10,-69);break;
                    case "wind":
                        Post("Tower",0,-36,0,88,0,4,-58);
                        Tile("Nacelle",1,11,0,17,9,9,43,.9f);
                        Axle("Generator",2,10,0,10,0,3,47);
                        Axle("Drive shaft",-7,11,0,16,0,1,-45);
                        Axle("Rotor hub",-14,11,0,7,1,4,-68);
                        for(int i=0;i<3;i++){
                            int j=vertices.Count,id=parts.Count;
                            Tile("Blade "+(i+1),0,26,0,2,47,6,32,.23f,1);
                            TurnBank(j,id,i*2.0943951f,new Vector3(-14,11,0));
                        }break;
                    case "scope":
                        Ring("Optical tube",43,-46,34,17,19);
                        Ring("Primary mirror",69,28,32,4,17);
                        Ring("Secondary mirror",-23,-32,-30,0,3);
                        Ring("Instrument bay",89,34,50,0,18);
                        Ring("Sun shade",-69,-50,-46,17,20);
                        foreach(int s in Both){
                            Tile(SideName(s)+"solar array",0,0,s*34,51,1,29,0);Scatter(0,0,s*33);
                        }break;
                    case "sat":
                        Tile("Service module",0,0,0,65,18,22,-39);
                        Tile("Instrument deck",0,11,0,84,4,29,29);
                        Post("Antenna hub",0,17,0,8,0,4,42);
                        Tile("Reflector",0,23,0,51,5,16,67,1.38f,0,24);
                        foreach(int s in Both){
                            Tile(SideName(s)+"array",0,0,s*31,81,.9f,36,0);Scatter(0,0,s*33);
                            Post(SideName(s)+"aerial",32*s,20,8,16,0,.8f,39);
                        }break;
                    case "yacht":
                        Tile("Hull",0,0,0,69,31,54,-16,1.43f,0,22);
                        Tile("Deck",0,17,0,98,3,77,21,1,0,22);
                        Post("Mast",-11,85,0,141,0,2,53);
                        Tile("Boom",12,33,0,46,3,3,0);Scatter(30,11,0);
                        Tile("Mainsail",13,91,0,45,112,1,0,.047f,-21);Scatter(0,0,47);
                        Tile("Keel",2,-33,0,11,42,4,-47,.93f);
                        Tile("Rudder",42,-17,0,9,39,3,0);Scatter(36,-21,0);break;
                    case "sub":
                        Profile("Pressure hull",0,-39,0,37,0,33,21,26,28,-28,28,-36,18);
                        Ring("Outer skin",0,-26,24,29,34);Scatter(0,42,0);
                        Profile("Bow",-52,-49,0,-40,0,-32,29,-26,29,-26,34,-39,32,-46,18);
                        Profile("Stern",48,24,29,38,7,46,7,46,11,33,27,24,34);
                        Tile("Sail",-9,44,0,15,28,9,69,.67f);
                        Rotor("Propulsor",48,77,7,22,7,3,.34f);
                        foreach(int s in Both){
                            Tile(SideName(s)+"fin",32,0,s*31,9,2,36,0);Scatter(0,0,s*32);
                        }break;
                    case "green":
                        Tile("Floor rail",0,1,0,100,3,91,-43);
                        foreach(int s in Both){
                            Tile(SideName(s)+"glazing",0,34,s*43,89,62,1,0);Scatter(0,0,s*42);
                            foreach(int j in Both)Post(SideName(s)+(j<0?"front post":"rear post"),46*j,35,s*43,65,0,2,27,8);
                            int start=vertices.Count,index=parts.Count;
                            Tile(SideName(s)+"roof pane",0,0,0,99,2,48,0);Scatter(0,39,s*26);
                            TurnBank(start,index,s*.46f,new Vector3(0,77,s*21));
                        }
                        Axle("Ridge beam",0,89,0,99,0,2,0);Scatter(0,67,0);break;
                    default:throw new InvalidOperationException("Missing everyday study.");
                }
            }
        }
    }
}
