using System;
using System.Numerics;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            // Unit coordinates are scaled by Study. Keep each shell closed and
            // give each part its own travel vector for the native animation.
            private void Scatter(float x,float y,float z)
            {
                travel[travel.Count-1]=new Vector3(x,y,z);
            }
            private void CrossWheel(string name,float x,float y,float z,float w,float inner,float radius,float dz)
            {
                int start=vertices.Count;
                Axle(name,0,0,0,w,inner,radius,0,32);
                for(int i=start;i<vertices.Count;i++)
                {
                    var p=vertices[i];
                    vertices[i]=new Vector3(x-p.Z,y+p.Y,z+p.X);
                }
                Scatter(0,0,dz);
            }
            private void VehicleStudy(string k)
            {
                switch(k)
                {
                    case "cockpit":case "seat":case "carseat":
                        bool twin=k=="cockpit";
                        Tile(twin?"Flight deck floor":"Seat base",0,0,0,100,5,100,-56);
                        if(twin){
                            Tile("Centre console",-10,17,0,70,28,20,45);
                            Tile("Instrument panel",-39,29,0,12,52,94,50,.91f,-6);Scatter(-42,35,0);
                        }
                        foreach(int s in twin?new[]{-1,1}:new[]{0}){
                            float z=s*30,w=twin?32:85;
                            string side=s==0?"":s<0?"Left ":"Right ";
                            for(int j=-1;j<=1;j+=2)
                                Tile(side+"runner "+j,14,6,z+w*.37f*j,66,7,4,-27);
                            Tile(side+"cushion",14,15,z,66,11,w,16);
                            Tile(side+"backrest",44,48,z,8,55,w,34,.87f,4);
                            if(k=="carseat")Tile("Head restraint",47,84,0,10,16,46,65);
                            else for(int j=-1;j<=1;j+=2)
                            {
                                Tile(side+"armrest "+j,17,32,z+w*.54f*j,49,5,4,0);
                                Scatter(0,26,22*j);
                            }
                        }break;
                    case "door":case "cardoor":
                        float height=k=="door"?190:83;
                        Tile("Outer panel",0,0,-31,100,height*.58f,12,0);Scatter(0,0,-51);
                        for(int s=-1;s<=1;s+=2)
                            Tile("Post "+s,46*s,height*.21f,0,7,height,37,39);
                        Tile("Header",0,height*.69f,0,86,5,35,76);
                        Tile("Window",0,height*.48f,0,85,height*.36f,5,60);
                        Tile("Interior trim",0,0,24,85,height*.55f,11,0);Scatter(0,0,52);
                        Tile("Door handle",22,12,36,28,4,11,0);Scatter(0,0,76);
                        break;
                    case "tank":case "wingtank":case "hood":
                        bool hood=k=="hood";float h=hood?3:k=="wingtank"?23:42;
                        Tile(hood?"Bonnet skin":"Upper shell",0,h,0,100,2,100,59);
                        foreach(int s in new[]{-1,1}){
                            Tile("End "+s,49*s,h/2,0,2,h,100,0);Scatter(31*s,0,0);
                            Tile("Side "+s,0,h/2,49*s,96,h,2,0);Scatter(0,0,35*s);
                        }
                        for(int i=-1;i<=1;i++)Tile((hood?"Brace ":"Baffle ")+(i+2),i*27,h/2,0,2,h-1,93,-18-i*14);
                        if(!hood){
                            Tile("Lower shell",0,-1,0,100,2,100,-52);
                            Tile("Filler neck",37,h+6,23,12,10,12,79,1,0,20);
                            Tile("Access cover",14,h+2,-14,19,2,19,90,1,0,24);
                        }break;
                    case "spar":case "pylon":
                        float depth=k=="spar"?44:76;
                        Tile("Web",0,0,0,100,2*depth,8,0);
                        foreach(int s in new[]{-1,1}){
                            Tile("Cap "+s,0,s*(depth+2),0,100,4,48,s*58);
                            if(k=="pylon"){Tile("Fairing "+s,0,0,34*s,100,135,4,0,.69f,9);Scatter(0,0,62*s);}
                        }
                        for(int i=-2;i<=2;i++){Tile("Stiffener "+(3+i),i*18,0,11,1,depth*2,14,29);Scatter(0,0,48);}
                        break;
                    case "rod":
                        Axle("Big end",-34,0,0,30,32,48,-80);
                        Axle("Journal bush",-34,0,0,30,28,32,-49);
                        Tile("Shank",0,0,0,38,15,18,42);
                        Axle("Small end",31,0,0,24,15,26,42);
                        Axle("Pin bush",31,0,0,24,12,15,78);break;
                    case "valve":
                        Profile("Valve head",-69,-50,0,-32,0,-32,9,-45,47,-50,47);
                        Ring("Stem",0,-32,50,0,7);Ring("Guide",27,-24,4,7,13);
                        Ring("Retainer",76,39,44,7,26);Ring("Valve seat",-42,-44,-40,45,50);
                        for(int i=0;i<6;i++)Ring("Spring turn "+(i+1),8+5*i,6+5*i,8+5*i,19,24);break;
                    case "injector":
                        Profile("Nozzle",-71,-50,2,-22,3,-22,19,-32,19,-50,6);
                        Ring("Needle",-32,-49,8,0,2);Ring("Actuator",0,-22,31,4,43);
                        Ring("Fuel feed",68,31,50,21,34);Tile("Connector",18,53,0,20,18,34,68);break;
                    case "manifold":
                        Tile("Head flange",0,31,0,100,7,39,56);
                        for(int i=0;i<4;i++)Tile("Runner "+(i+1),24*i-36,0,0,10,55,22,11+i*6,1,0,20);
                        Axle("Collector",0,-39,0,98,9,12,-66);
                        Axle("Outlet",47,-39,0,6,10,21,53);break;
                    case "wheelhub":
                        Ring("Hub sleeve",0,-50,50,11,16);Ring("Flange",-83,-39,-26,16,50);
                        Ring("Inner race",-48,-26,25,16,23);Ring("Bearing sleeve",40,-24,24,24,35);
                        Ring("Retaining nut",80,29,47,16,27,6);break;
                    case "caliper":
                        Tile("Bridge",0,38,0,100,24,90,67);
                        for(int i=-1;i<=1;i+=2){
                            Tile("Jaw "+i,40*i,0,0,17,53,90,24);Scatter(41*i,0,0);
                            Tile("Pad "+i,i*13,0,0,6,43,78,-37);Scatter(i*24,-37,0);}
                        Axle("Piston",-24,0,0,16,0,21,-76);break;
                    case "arm":
                        foreach(int s in new[]{-1,1}){
                            Tile("Arm "+s,0,0,s*17,72,9,9,0,1,0,8);
                            for(int i=vertices.Count-16;i<vertices.Count;i++){
                                var p=vertices[i];p.Z-=s*.4f*p.X;vertices[i]=p;}
                            Scatter(0,0,s*42);
                            Axle("Bush "+s,-42,0,32*s,12,5,13,-38);
                        }
                        Axle("Ball joint",42,0,0,12,0,11,46);break;
                    case "rack":
                        Ring("Housing",0,-31,31,14,33);Ring("Rack bar",-63,-42,42,0,14);
                        Tile("Pinion shaft",-19,45,0,3,29,27,67,1,0,16);
                        for(int s=-1;s<=1;s+=2)Axle("Tie rod "+s,46*s,0,0,8,0,9,88*s);break;
                    case "pipe":
                        Ring("Tube",0,-50,50,31,34);Ring("Mount flange",-52,-49,-45,34,49);
                        Ring("Sleeve",41,9,21,34,38);Ring("Clamp",62,12,17,38,44);Ring("Tip",92,32,50,34,41);break;
                    case "cat":
                        Ring("Heat shield",0,-29,29,43,46);Ring("Core",59,-28,28,0,41);
                        Profile("Inlet",-78,-50,12,-29,41,-29,45,-50,16);
                        Profile("Outlet",81,29,41,50,12,50,16,29,45);break;
                    case "tyre":
                        Ring("Tread",0,-42,42,46,50);Ring("Steel belts",36,-40,40,44,46);
                        foreach(int i in new[]{-1,1}){
                            Axle("Sidewall "+i,46*i,0,0,8,31,49,61*i);
                            Axle("Bead "+i,46*i,0,0,7,28,31,88*i);
                        }break;
                    case "lampunit":
                        Profile("Reflector",-47,-25,6,34,44,34,47,-25,9);
                        Ring("Bulb socket",-83,-50,-25,0,11);
                        Ring("Bulb",0,-25,-4,0,5);Ring("Lens",62,36,40,0,49);
                        Ring("Bezel",90,33,47,49,52);break;
                    default:throw new InvalidOperationException("Missing vehicle study.");
                }
            }
        }
    }
}
