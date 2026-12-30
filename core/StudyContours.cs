using System;
using System.Numerics;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            // Piecewise sections along the longitudinal axis. Each station
            // contains x, bottom, top, half-width and lateral centre. Share
            // the seam vertices and cap both ends for watertight CAD solids.
            private void BodyLine(string label,Vector3 movement,params float[] stations)
            {
                int start=vertices.Count;
                const int n=12;
                var section=new Part(label);
                parts.Add(section);travel.Add(movement);
                for(int index=0;index<stations.Length;index+=5)
                {
                    float x=stations[index],bottom=stations[index+1],top=stations[index+2];
                    float centre=stations[index+4],width=stations[index+3],h=top-bottom;
                    if(width<=0||h<=0||(index!=0&&x<=stations[index-5]))
                        throw new ArgumentException("Inverted contour station.");
                    // Cambered upper surface and a flatter underbody.
                    float[] y={1,.976f,.88f,.59f,.19f,.027f,0,.027f,.19f,.59f,.88f,.976f};
                    float[] z={0,.69f,.93f,1,.99f,.87f,0,-.87f,-.99f,-1,-.93f,-.69f};
                    int b=vertices.Count;
                    for(int i=0;i<n;i++)vertices.Add(new Vector3(x,bottom+y[i]*h,centre+width*z[i]));
                    if(index==0)continue;
                    for(int i=0;i<n;i++){
                        int a=b+i,c=b+(i+1)%n;
                        Quad(section,a-n,a,c,c-n);
                    }
                }
                int end=vertices.Count-n;
                for(int j=1;j<n-1;j++)
                {
                    section.Faces.Add(new Triangle(start,start+j+1,start+j));
                    section.Faces.Add(new Triangle(end,end+j,end+j+1));
                    faces+=2;
                }
            }

            private void RoadWheel(string place,int end,int side,float ratio)
            {
                float x=end*31,z=side*44;
                int first=vertices.Count;
                // Axial sections share a hub. The bead and sidewall turn
                // into a tread with two narrow circumferential grooves.
                Revolve(place+"tyre",new Vector3(0,0,side*45),Vector3.Zero,36,0,
                    -6,10.8f,6,10.8f,6,14.2f,5,16.3f,4,16.8f,2.3f,16.8f,2.2f,16.3f,1.8f,16.3f,1.7f,16.8f,
                    -1.7f,16.8f,-1.8f,16.3f,-2.2f,16.3f,-2.3f,16.8f,-4,16.8f,-5,16.3f,-6,14.2f);
                int rim=parts.Count;
                Axle(place+"wheel",0,0,0,11.6f,9.7f,10.75f,0,32);Scatter(0,0,side*29);
                for(int j=0;j<5;j++){
                    float phase=j*(float)Math.PI*.4f;
                    Bar("Spoke",new Vector3(side*4,2.65f*(float)Math.Cos(phase),2.65f*(float)Math.Sin(phase)),
                        new Vector3(side*5f,9.4f*(float)Math.Cos(phase+.25f),9.4f*(float)Math.Sin(phase+.25f)),
                        1.6f,2.1f,Vector3.Zero,.72f);
                }
                JoinFrom(rim);
                Axle(place+"hub",0,0,0,12,0,2.4f,0,18);Scatter(0,0,side*15);
                Axle(place+"brake disc",side*.9f,0,0,1.15f,2.48f,8.35f,0,24);Scatter(0,-16,side*12);
                for(int j=first;j<vertices.Count;j++)
                {
                    var v=vertices[j];
                    vertices[j]=new Vector3(x-v.Z*ratio,16.8f+v.Y,z+v.X);
                }
            }

            private void BodyEnd(int end,float ratio)
            {
                string name=end<0?"Front ":"Rear ";
                float radius=17.8f*ratio;
                int wings=parts.Count;
                foreach(int side in Both)
                {
                    // Longitudinal stations wrap the wheel opening. Trace the
                    // arch in angle steps so even wide variants keep clearance.
                    int count=12;
                    float[] profile=new float[(count+5)*5];
                    int i=end<0?profile.Length-5:0;
                    Action<float,float,float,float,float> point=(x,low,high,half,centre)=>{
                        profile[i]=x*end;profile[i+1]=low;profile[i+2]=high;
                        profile[i+3]=half;profile[i+4]=centre*side;i+=5*end;
                    };
                    point(Math.Min(20.7f,30-radius),12,43,6.2f,41.7f);
                    point(30.68f-radius,10,43,7.8f,41.35f);
                    for(int n=0;n<=count;n++)
                    {
                        double phase=Math.PI*n/count;
                        float x=31-radius*(float)Math.Cos(phase);
                        float top=43-(end<0? .54f : .35f)*Math.Max(0,x-28);
                        point(x,16.5f+18.55f*(float)Math.Sin(phase),top,7.87f,41.84f);
                    }
                    point(31.32f+radius,10.6f,end<0?35.4f:38.7f,7.5f,41.2f);
                    point(46,12,end<0?31.2f:35.5f,8.3f,36.85f);
                    BodyLine(name+"wheel arches",new Vector3(12*end,17,0),profile);
                }
                JoinFrom(wings);
                var motion=new Vector3(26*end,1,0);
                if(end==1)
                    BodyLine(name+"bumper",motion,42.3f,10,33,41,0,46,10,34,46,0,
                        48.5f,11,33,42,0,49.8f,12.5f,32.8f,33,0);
                else
                    BodyLine(name+"bumper",motion,-49.8f,11,31.5f,30,0,-48.3f,10,32,41,0,
                        -46,9,32.5f,45,0,-42.5f,10,32.5f,41,0);
            }

            private void TrimPanel()
            {
                int group=parts.Count;
                // Disjoint trim pieces travel as one kit. Leave the lamps
                // and both bumpers individually selectable.
                for(int i=0;i<5;i++)Tile("Grille and trim",-49.9f,16.5f+i*2.7f,0,.2f,1.55f,44-i,0);
                BodyLine("Lower intake",Vector3.Zero,-49.97f,10.7f,13.5f,30,0,-49.5f,10.3f,13.8f,36,0);
                BodyLine("Plate holder",Vector3.Zero,49.84f,20,28,16,0,50,20.4f,27.6f,14,0);
                BodyLine("Valance",Vector3.Zero,47.85f,8.4f,14.2f,38,0,49.87f,9.6f,14.1f,32,0);
                JoinFrom(group);Scatter(0,-21,0);
            }

            private void Saloon(bool electric,float ratio)
            {
                // The wheelbase is defined along x. Correct the wheels for the
                // two independent named dimensions so a tyre stays circular.
                BodyLine("Floor pan",new Vector3(0,-15,0),-46,9,13,25,0,-34,8,13,31,0,
                    -20,8,13,43,0,19,8,13,43,0,32,8,13,31,0,46,11,15,25,0);
                BodyLine("Passenger cell",new Vector3(0,3,0),-23,13,39,39,0,-17,13,44,44,0,
                    7,13,44,44,0,20,13,43,41,0,23,13,40,33,0);
                BodyLine("Glazing",new Vector3(0,38,0),-23,42,44,38,0,-15,42,54,40,0,
                    -7,42,63,37,0,3,42,65,36,0,14,42,63,37,0,21,42,54,39,0,31,42,44,36,0);
                BodyLine("Roof",new Vector3(0,57,0),-9,60.45f,61.7f,26,0,-5,62,65.3f,31,0,
                    4,63.7f,66.6f,32.5f,0,13,62,64.7f,30,0,18,56.8f,59.6f,26,0);
                BodyLine("Bonnet",new Vector3(-23,28,0),-48,31,34,31,0,-42,34,38,41,0,
                    -31,35,42,47,0,-23,36,44,44,0,-21,40,44,38,0);
                BodyLine("Boot lid",new Vector3(24,27,0),21,36,42,38,0,32,35,45,46,0,
                    41,35,44,45,0,48,32,40,38,0);
                foreach(int s in Both)
                {
                    var end=s<0?"Front ":"Rear ";
                    BodyEnd(s,ratio);
                    Tile(end+"crossmember",s*31,17,0,3,4,73,-34);
                    for(int j=-1;j<=1;j+=2)RoadWheel(end+(j<0?"left ":"right "),s,j,ratio);
                    string side=SideName(s);
                    // Sills, door cuts and pillars interrupt the continuous
                    // line of the glasshouse, even at small viewing sizes.
                    BodyLine(side+"sill",new Vector3(0,-8,18*s),-22,8,13,3,45*s,
                        -16,8,14,4,46*s,17,8,14,4,46*s,22,8,13,3,45*s);
                    BodyLine(side+"front door",new Vector3(-5,6,s*30),-22,15,42,2,43*s,
                        -15,14,44,2.7f,46*s,-1,14,44,2.5f,46*s);
                    BodyLine(side+"rear door",new Vector3(7,8,s*32),-.4f,14,44,2.5f,46*s,16,14,44,2.4f,46*s,
                        21,19,42,2,43*s);
                    Bar(side+"centre pillar",new Vector3(-.7f,44,41*s),new Vector3(1,63,33*s),2,2,
                        new Vector3(0,22,12*s));
                    BodyLine(side+"mirror",new Vector3(-10,21,s*35),-17,45,46,1.6f,s*45,-16,45,49,3.5f,s*46,
                        -14,45,49,3.2f,s*46);
                    BodyLine(side+"headlamp",new Vector3(-27,13,s*11),-49,28,32,6,s*28,-46,30.6f,35,8,s*35,
                        -42,31,36,4,s*38);
                    BodyLine(side+"tail lamp",new Vector3(24,14,s*10),44,33,39,5,s*41,
                        47,32,38,10,s*34,49.92f,31.7f,37,10,s*28);
                }
                TrimPanel();
                if(electric){
                    int module=parts.Count;
                    for(int j=-2;j<=2;j++)Tile("Battery pack",j*9.6f,6,0,9.2f,3.4f,62,-39);
                    JoinFrom(module);
                    CrossWheel("Rear drive unit",32,23,0,33,0,9,0);Scatter(15,-26,0);
                    Tile("Power inverter",-34,24,0,16,9,38,-20);Scatter(-18,-25,0);
                    Tile("Charging module",-34,32,0,9,4,35,-12);Scatter(-29,-14,0);
                }
                else{
                    Tile("Engine",-33,23,0,14,15,32,-12,.88f);Scatter(-16,-20,0);
                    int covers=parts.Count;
                    for(int j=-1;j<=1;j+=2)Tile("Rocker covers",-33,32,j*8,14,3,10,0);
                    JoinFrom(covers);Scatter(-24,-8,0);
                    Tile("Fuel tank",35,24,0,14,12,48,0,.9f);Scatter(23,-23,0);
                    Axle("Exhaust",4,5,24,89,1.1f,1.6f,0,16);Scatter(0,-38,15);
                    Axle("Silencer",34,5,24,15,1.7f,3.3f,0,20);Scatter(15,-44,17);
                }
            }

            // Sweep a shallow, rounded leading edge out from the fuselage.
            // Orient the closed section to either side and preserve
            // the triangle winding. This also keeps the wing tips level.
            private void Foil(string label,int side,Vector3 movement,params float[] stations)
            {
                int b=vertices.Count;
                BodyLine(label,movement,stations);
                for(int i=b;i<vertices.Count;i++){
                    Vector3 v=vertices[i];
                    vertices[i]=new Vector3(v.Z,v.Y,-v.X);
                    if(side==1)vertices[i]=new Vector3(v.Z,v.Y,v.X);
                }
                if(side==1){
                    var p=parts[parts.Count-1];
                    for(int i=0;i<p.Faces.Count;i++){
                        var t=p.Faces[i];
                        p.Faces[i]=new Triangle(t.A,t.C,t.B);
                    }
                }
            }
            private void WingEngine(int side)
            {
                string label=side<0?"Port ":"Starboard ";
                int start=vertices.Count;
                Profile(label+"nacelle",0,-5,2.64f,-3.8f,2.6f,3.6f,2.45f,5,2.35f,5,2.63f,2.8f,3.14f,
                    -2,3.45f,-4.5f,3.21f,-5,2.92f);
                Scatter(-10,-15,side*8);
                int face=parts.Count;
                Axle(label+"fan disk",-4.4f,0,0,.8f,0,.68f,0,18);
                for(int j=0;j<12;j++){
                    float a=j*(float)Math.PI/6;
                    Bar("Fan blade",new Vector3(-4.4f,.75f*(float)Math.Cos(a),.75f*(float)Math.Sin(a)),
                        new Vector3(-4.06f,2.45f*(float)Math.Cos(a+.22f),2.45f*(float)Math.Sin(a+.22f)),
                        .32f,.21f,Vector3.Zero,1.6f);
                }
                JoinFrom(face);Scatter(-21,-17,side*6);
                Profile(label+"core",0,-3.5f,0,4,0,6,.95f,3,1.56f,-2,1.73f,-3,1.6f);
                Scatter(4,-19,side*11);
                Profile(label+"exhaust nozzle",0,2,1.66f,5,1.33f,5,1.63f,3,1.93f,2,1.96f);
                Scatter(14,-21,side*8);
                for(int j=start;j<vertices.Count;j++)vertices[j]+=new Vector3(-6.7f,-7.2f,17.5f*side);
            }
            private void PassengerAircraft()
            {
                Profile("Nose cone",-15,-50,0,-36,0,-36,5,-40,4.98f,-43,4.52f,-46.8f,3.42f,
                    -48.7f,2.27f,-49.65f,1.24f,-50,.41f);
                Ring("Cabin skin",0,-36,29,4.6f,5);
                Tile("Cabin floor",-3,-1,0,64,.4f,8,-13);
                Profile("Tail cone",18,29,0,50,0,50,.35f,47,1.45f,42,2.45f,35,4.3f,29,5);
                Tile("Vertical fin",38,8.8f,0,15,13,1.05f,22,.38f,6);
                Tile("Rudder",46.8f,8.7f,0,2.2f,12,.67f,0,.7f,.88f);Scatter(21,22,0);
                for(int s=-1;s<=1;s+=2)
                {
                    string side=s<0?"Port ":"Starboard ";
                    int panes=parts.Count;
                    for(int i=0;i<21;i++){
                        float x=-32+2.82f*i;
                        Tile(side+"windows",x,.9f,4.92f*s,1.12f,1.43f,.33f,0,1,0,8,.45f);
                    }
                    JoinFrom(panes);Scatter(0,5.8f,s*8);
                    Bar(side+"cockpit glass",new Vector3(-47.6f,2.84f,s*.5f),new Vector3(-43.3f,2.73f,s*3.72f),
                        1.55f,.47f,new Vector3(-13,8,s*7));
                    Tile(side+"cabin door",-34.2f,.42f,4.87f*s,2.54f,5.32f,.5f,0,1,0,8,.28f);
                    Scatter(-5,-1,11*s);
                    Foil(side+"wing",s,new Vector3(0,6,s*18),
                        3.3f,-2.4f,.06f,10,-4.7f, 15,-1.71f,.51f,7.7f,-.35f,
                        33,-.1f,1.35f,4.88f,7.4f, 49.8f,1.54f,2.32f,2.14f,15);
                    Foil(side+"flap",s,new Vector3(8,-7,s*21),
                        6,-2.14f,-1.5f,1.7f,7.64f, 14,-1.68f,-1,1.5f,9.14f, 29,-.2f,.38f,1.06f,12.43f);
                    Foil(side+"aileron",s,new Vector3(9,3,s*27),
                        29.4f,-.22f,.41f,.9f,12.44f,35,.2f,.71f,.81f,13.65f,
                        46,1.24f,1.68f,.59f,16.99f);
                    Tile(side+"winglet",15.93f,4,49.6f*s,4.15f,4.66f,.72f,0,.51f,2);Scatter(0,17,s*23);
                    Foil(side+"tailplane",s,new Vector3(15,10,s*14),
                        1.4f,.32f,1.35f,5.39f,37.1f,8,.88f,1.7f,4.12f,40,17.3f,1.69f,2.19f,1.66f,44.67f);
                    Foil(side+"elevator",s,new Vector3(26,12,s*16),
                        2,.4f,.95f,1,43.66f,8,.86f,1.39f,.89f,45.26f,16.21f,1.58f,1.99f,.45f,46.99f);
                    Tile(side+"pylon",-4,-2.5f,17.5f*s,8.54f,4,1.22f,0,.77f,2);Scatter(0,-7,s*11);
                    WingEngine(s);
                }
            }
        }
    }
}
