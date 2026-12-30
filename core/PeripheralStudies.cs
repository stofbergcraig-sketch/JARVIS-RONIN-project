using System;
using System.Numerics;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed partial class Demo
        {
            // Sweep a hollow arch, closing the two lips and capping each
            // ribbon at both ends. The split buttons follow the palm rest
            // but open around the wheel. Dimensions are in normalised space.
            private void MouseArch(string name,int side,Vector3 direction,params float[] stations)
            {
                int count=side==0?22:13;
                int loop=2*count;
                int first=vertices.Count;
                var part=new Part(name);parts.Add(part);travel.Add(direction);
                for(int i=0;i<stations.Length;i+=5)
                {
                    float x=stations[i],w=stations[i+1],low=stations[i+2],h=stations[i+3],gap=stations[i+4];
                    int b=vertices.Count;
                    double edge=Math.PI*.5,split=Math.Asin(gap/w);
                    double from=side==1?split:-edge,to=side==-1?-split:edge;
                    for(int j=0;j<loop;j++)
                    {
                        int inner=j<count?0:1,k=inner==0?j:loop-j-1;
                        double t=from+(to-from)*k/(count-1);
                        float y=low+(h-2.1f*inner)*(float)Math.Pow(Math.Max(0,Math.Cos(t)),.81);
                        float z=(w-2.24f*inner)*(float)Math.Sin(t);
                        vertices.Add(new Vector3(x,y,z));
                    }
                    if(i==0)continue;
                    for(int j=0;j<loop;j++){
                        int a=b+j,c=b+(j+1)%loop;
                        Quad(part,a-loop,a,c,c-loop);
                    }
                }
                int last=vertices.Count-loop;
                for(int a=0;a<count-1;a++)
                {
                    int b=loop-a-1;
                    Quad(part,first+a,first+a+1,first+b-1,first+b);
                    Quad(part,last+b,last+b-1,last+a+1,last+a);
                }
            }

            private void MouseModel(float ratio)
            {
                BodyLine("Base",new Vector3(0,-32,0),-50,2,4.2f,9,0,-48,1,5,24,0,
                    -41,0,5,39,0,-30,0,5,47,0,-19,0,5,48,0,-4,0,5,45,0,
                    9,0,5,42,0,25,0,5,43,0,39,0,5,41,0,47,.7f,5,34,0,50,2,4.6f,22,0);
                MouseArch("Palm shell",0,new Vector3(-26,46,0),
                    -50,10,4,5,0,-48,25,4,16,0,-43,37,4,28,0,-36,46,4,39,0,-28,49,4,46,0,
                    -21,50,4,50,0,-13,49,4,51,0,-4,46,4,49,0,3,44,4,45,0,7.3f,42,4,42,0);
                int feet=parts.Count;
                foreach(int side in Both)foreach(int end in Both)
                    Tile("Glide pads",34*end,-.6f,23*side,12,1.2f,17,0,1,0,14);
                JoinFrom(feet);Scatter(0,-47,0);
                Tile("Optical sensor board",9,7.2f,0,59,3.2f,56,-18,1,0,8,.22f);
                Post("Tracking lens",1,3.5f,0,4,0,7.2f,-25);
                Tile("Sensor chip",1,11.2f,0,11,4.3f,22,0);Scatter(0,7,-28);
                Tile("Battery",-31,13.7f,0,18.4f,17,40,0,.95f);Scatter(-45,7,0);
                Tile("Radio module",-12.7f,11.4f,0,9,4.8f,17,0);Scatter(-23,9,21);
                Tile("Centre spine",24,13.8f,0,36,9.6f,10,0);Scatter(13,10,10);
                foreach(int side in Both)
                {
                    string prefix=SideName(side);
                    Tile(prefix+"switch",31,16.55f,side*19,13,15.5f,12,0,.94f);
                    Scatter(12,13,side*30);
                    Tile(prefix+"switch plunger",31,25.08f,side*19,6.6f,1.56f,7,0,.92f);
                    Scatter(16,25,side*36);
                    MouseArch(prefix+"button",side,new Vector3(21,47,side*25),
                        7.77f,42,4,41.7f,.8f,12,42,4,39,1,17,42.7f,4,36.2f,7,
                        24,43,4,33,7,32,43,4,28.9f,7,37,42,4,26.6f,6.8f,
                        41,40,4,24.2f,1.4f,46,36,4,20.8f,1,48.7f,29,4,15.4f,1,49.56f,24,4,8.3f,1,50,20,4,3.5f,1);
                }
                int first=vertices.Count;
                Revolve("Scroll wheel",new Vector3(23,70,0),Vector3.Zero,64,1.02f,
                    -5.7f,3,5.7f,3,5.7f,10.6f,4.1f,12.4f,-4.1f,12.4f,-5.7f,10.6f);
                Axle("Wheel spindle",0,0,0,23,0,2.95f,0,16);Scatter(39,33,0);
                Axle("Encoder",-9,0,0,4.5f,3,7.5f,0,14);Scatter(29,15,-23);
                for(int i=first;i<vertices.Count;i++){
                    var p=vertices[i];vertices[i]=new Vector3(26-p.Z*ratio,31.5f+p.Y,p.X);
                }
            }

            private void TypingBoard()
            {
                // Tenkeyless layout. A negative width is a gap. Key units
                // keep the stagger, modifier widths and the inverted T intact.
                float[][] rows={
                    new float[]{1,-1,1,1,1,1,-.5f,1,1,1,1,-.5f,1,1,1,1,-.5f,1,1,1},
                    new float[]{1,1,1,1,1,1,1,1,1,1,1,1,1,2,-.5f,1,1,1},
                    new float[]{1.5f,1,1,1,1,1,1,1,1,1,1,1,1,1.5f,-.5f,1,1,1},
                    new float[]{1.75f,1,1,1,1,1,1,1,1,1,1,1,2.25f},
                    new float[]{2.25f,1,1,1,1,1,1,1,1,1,1,2.75f,-1.5f,1},
                    new float[]{1.25f,1.25f,1.25f,6.25f,1.25f,1.25f,1.25f,1.25f,-.5f,1,1,1}
                };
                string[] names={"Function keys","Number row","Upper letter row","Home row","Lower letter row","Modifier keys"};
                Tile("Lower shell",0,0,0,100,5,100,-30,1,0,8,.042f);
                int group=parts.Count;
                foreach(int s in Both)foreach(int e in Both)
                    Tile("Feet",s*43,-3.4f,e*43,6,1.8f,8,-41,1,0,8,.2f);
                JoinFrom(group);
                Tile("Printed circuit board",0,3.2f,0,96,1.3f,95,-13);
                Tile("Switch plate",0,5.2f,0,97,1.4f,96,0,1,0,8,.035f);
                Tile("USB socket",-34,3.7f,-48.3f,3.9f,2.3f,3.1f,0);Scatter(-2,4,-23);
                var accents=new System.Collections.Generic.List<Vector3>();
                for(int layer=0;layer<2;layer++)
                {
                    for(int r=0;r<rows.Length;r++)
                    {
                        int start=parts.Count;
                        float x=-9.25f,z=r==0?-41.4f:r*15.58f-36.35f;
                        foreach(float width in rows[r])
                        {
                            if(width>0)
                            {
                                float centre=(x+width/2)*5.16f;
                                if(layer==0)Tile("Switches "+(r+1),centre,7.9f,z,3.41f,4,9.85f,12+r*.78f,.96f);
                                else if(width>5 || (r==0 && x< -9) || (r==3 && width>2) || (r>=4 && x>6))
                                    accents.Add(new Vector3(centre,width,z));
                                else Tile(names[r],centre,12.17f,z,(width-.058f)*5.16f,4.5f,14.61f,32+r*3,.83f,0,8,.14f);
                            }
                            x+=Math.Abs(width);
                        }
                        JoinFrom(start);
                    }
                }
                foreach(string name in new[]{"Escape key","Enter key","Space bar","Arrow keys"})
                {
                    group=parts.Count;
                    foreach(var key in accents)
                    {
                        string role=key.Y>5?"Space bar":key.Y>2?"Enter key":key.Z<0?"Escape key":"Arrow keys";
                        if(role!=name)continue;
                        Tile(name,key.X,12.17f,key.Z,(key.Y-.058f)*5.16f,4.5f,14.61f,47,.88f,0,8,.1f);
                    }
                    JoinFrom(group);
                }
                int rails=parts.Count;
                foreach(int s in Both)Tile("Space bar stabilisers",-12.255f+s*11.5f,7.9f,41.55f,1.82f,4,6.4f,24);
                JoinFrom(rails);
            }
        }
    }
}
