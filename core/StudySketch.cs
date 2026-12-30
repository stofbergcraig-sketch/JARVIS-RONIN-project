using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace Hermes.Core
{
    // A low-cost dimensional preview of the three editable FreeCAD templates.
    // Sketches never feed measurements, cut lists, STEP or GIF exports.
    internal sealed class StudySketch
    {
        private readonly List<StudyPart> parts=new List<StudyPart>();
        private readonly CadDesign spec;
        private StudySketch(CadDesign design){spec=design;}
        internal static decimal[] Limits(string parameter,CadDesign design)
        {
            switch(parameter)
            {
                case "Width":return design.Kind=="bracket"?new[]{50m,360m}:new[]{8m,60m};
                case "Height":return new[]{45m,350m};
                case "Length":return new[]{25m,300m};
                case "Thickness":return design.Kind=="pulley"?new[]{2m,12m}:new[]{3m,design.Kind=="bracket"?30m:16m};
                case "Spacing":return new[]{15m,320m};
                case "Hole":return new[]{4m,16m};
                case "Bore":return new[]{5m,design.Kind=="pulley"?20m:14m};
                case "FaceWidth":return new[]{5m,18m};
                case "Diameter":return new[]{48m,220m};
                case "Bolts":return new[]{2m,4m};
                default:throw new InvalidDataException("Parameter unavailable.");
            }
        }
        private float Value(string key){return (float)spec.Dimensions[key];}
        private void Block(string title,float x,float y,float z,float w,float h,float d)
        {
            var points=new Vector3[8];
            for(int i=0;i<8;i++)points[i]=new Vector3(x+(i%2)*w,y+((i/2)%2)*h,z+(i/4)*d);
            parts.Add(new StudyPart("box"+parts.Count,title,spec.Finish,points,
                new[]{0,2,3,0,3,1,4,5,7,4,7,6,0,1,5,0,5,4,2,6,7,2,7,3,0,4,6,0,6,2,1,3,7,1,7,5},Vector3.Zero));
        }
        private void Ring(string title,string finish,float x,float y,float z,float outside,float inside,float depth,bool upright=false,int teeth=0)
        {
            int steps=teeth>0?teeth*4:60;
            var points=new Vector3[steps*4];
            var faces=new List<int>();
            for(int i=0;i<steps;i++)
            {
                double phase=i*2*Math.PI/steps;
                float c=(float)Math.Cos(phase),s=(float)Math.Sin(phase);
                for(int j=0;j<4;j++)
                {
                    float radius=j<2?outside-(teeth>0 && (i%4==0 || i%4==3)?4.5f:0):inside;
                    float h=(j==1 || j==2)?depth:0;
                    points[4*i+j]=upright ? new Vector3(x+c*radius,y+h,z+s*radius) : new Vector3(x+c*radius,y+s*radius,z+h);
                    int a=4*i+j,b=4*i+(j+1)%4;
                    int a2=(a+4)%points.Length,b2=(b+4)%points.Length;
                    faces.AddRange(new[]{a,a2,b,a2,b2,b});
                }
            }
            parts.Add(new StudyPart("ring"+parts.Count,title,finish,points,faces.ToArray(),Vector3.Zero));
        }
        private void Draw()
        {
            float t=Value("Thickness");
            if(spec.Kind=="bracket")
            {
                float w=Value("Width"),h=Value("Height"),r=Value("Hole"),a=Value("Spacing")/2;
                Block("Back",-w/2,0,0,w,t,h);
                Block("Foot",-w/2,t,0,w,Value("Length")-t,t);
                foreach(float fraction in Value("Bolts")==4?new[]{.25f,.75f}:new[]{.5f})
                    foreach(float x in new[]{-a,a})
                    {
                        float z=t+(h-t)*fraction;
                        Ring("Washer","brass",x,t,z,r,r/2,1.6f,true);
                        Ring("Bolt head","titanium",x,t+1.6f,z,.85f*r,0,r*.65f,true);
                        Ring("Shank","titanium",x,-8,z,r/2-.35f,0,t+9.6f,true);
                    }
            }
            else if(spec.Kind=="pulley")
            {
                float r=Value("Diameter")/2,b=Value("Bore")/2,w=Value("Width");
                Ring("Drum",spec.Finish,0,0,-w/2,r,b+3,w);
                Ring("Lower rim","titanium",0,0,-w/2-t,r+6,b+3,t);
                Ring("Upper rim","titanium",0,0,w/2,r+6,b+3,t);
                Ring("Bush","brass",0,0,-w/2-t,b+2.9f,b,w+2*t);
            }
            else
            {
                float f=Value("FaceWidth"),b=Value("Bore")/2,top=2*f+12;
                Block("Base",-86,-48,-t,186,96,t);
                Block("Rear wall",-86,42,0,186,6,top);
                foreach(float x in new float[]{-54,0,54})Ring("Shaft","graphite",x,0,-t-10,b-.1f,0,top+2*t+20);
                Ring("Input pinion","brass",-54,0,4,20,b,f,false,18);
                Ring("Counter gear","titanium",0,0,4,38,b,f,false,36);
                Ring("Intermediate pinion","brass",0,0,f+8,20,b,f,false,18);
                Ring("Driven gear","titanium",54,0,f+8,38,b,f,false,36);
            }
        }
        internal static WorkshopStudy Make(CadDesign design)
        {
            if(design.Kind=="step")throw new InvalidDataException("STEP imports have no editable parameters.");
            design.Check();
            var builder=new StudySketch(design);builder.Draw();
            return new WorkshopStudy(design.Title,"Dimension preview",design,builder.parts.ToArray(),true);
        }
    }
}
