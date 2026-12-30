using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace Hermes.Core
{
    internal static class WorkshopSchedule
    {
        internal static string PartKey(int n){return "P"+(n+1).ToString("00",CultureInfo.InvariantCulture);}
        private static string Cell(string text)
        {
            text=new string((text??"").Where(c=>!char.IsControl(c)).ToArray()).Trim();
            if(text.Length>0 && "=+-@".IndexOf(text[0])>=0)text="'"+text;
            return "\""+text.Replace("\"","\"\"")+"\"";
        }
        internal static string Method(WorkshopStudy study,StudyPart p)
        {
            if(!study.Parametric)return "Approximate mesh bounds only. Check source units, geometry and stock";
            var d=study.Design.Dimensions;
            string bore=d.ContainsKey("Bore")?d["Bore"].ToString("0.###",CultureInfo.InvariantCulture):"";
            switch(study.Design.Kind)
            {
                case "bracket":
                    if(p.Id=="mount")return "L section envelope only. Develop bend allowance separately";
                    return "Purchased hardware envelope. Confirm actual size, thread and fit";
                case "pulley":return p.Id=="bush"?"Sleeve with "+bore+" mm bore. Check fit":
                    "Disc blank. Bush opening "+(d["Bore"]+6).ToString("0.###",CultureInfo.InvariantCulture)+" mm";
                case "gearbox":
                    if(p.Id=="front" || p.Id=="rear")return "Wall plate";
                    if(p.Id=="base" || p.Id=="lid")return "Plate envelope before bores and seats";
                    if(p.Id=="input" || p.Id=="output" || p.Id=="transfer")return "Round bar envelope";
                    return "Round gear blank with "+bore+" mm bore. Tooth geometry illustrative";
            }
            return "Review";
        }
        // Keep these dimensions aligned with ronin_cad.py. A tessellated circle
        // can miss both extremes, and a gear blank spans the full tip circle.
        internal static Vector3 Envelope(WorkshopStudy study,int item=-1)
        {
            var spec=study.Design;
            var p=item<0?null:study.Parts[item];
            if(!study.Parametric)return p==null?study.Size:p.Size;
            var d=spec.Dimensions;
            float t=(float)d["Thickness"];
            if(spec.Kind=="bracket")
            {
                float w=(float)d["Width"],h=(float)d["Height"],length=(float)d["Length"],hole=(float)d["Hole"];
                float boltLength=t+9.6f+.65f*hole;
                if(p==null)return new Vector3(w,Math.Max(length+8,boltLength),h);
                if(p.Id=="mount")return new Vector3(w,length,h);
                if(p.Id.StartsWith("washer",StringComparison.Ordinal))return new Vector3(2*hole,1.6f,2*hole);
                if(p.Id.StartsWith("bolt",StringComparison.Ordinal))return new Vector3(1.7f*hole,boltLength,1.7f*hole);
            }
            if(spec.Kind=="pulley")
            {
                float width=(float)d["Width"],diam=(float)d["Diameter"];
                if(p==null)return new Vector3(diam+12,diam+12,width+2*t);
                if(p.Id=="bush")return new Vector3((float)d["Bore"]+5.8f,(float)d["Bore"]+5.8f,width+2*t);
                if(p.Id=="drum")return new Vector3(diam,diam,width);
                if(p.Id=="lower" || p.Id=="upper")return new Vector3(diam+12,diam+12,t);
            }
            if(spec.Kind=="gearbox")
            {
                float face=(float)d["FaceWidth"],height=2*face+12,shaft=height+2*t+20;
                if(p==null)return new Vector3(186,96,shaft);
                if(p.Id=="base" || p.Id=="lid")return new Vector3(186,96,t);
                if(p.Id=="front" || p.Id=="rear")return new Vector3(186,6,height);
                if(p.Id=="input" || p.Id=="output" || p.Id=="transfer")
                    return new Vector3((float)d["Bore"]-.2f,(float)d["Bore"]-.2f,shaft);
                if(p.Id=="inpinion" || p.Id=="outpinion")return new Vector3(40,40,face);
                if(p.Id=="counter" || p.Id=="driven")return new Vector3(76,76,face);
            }
            throw new System.IO.InvalidDataException("Unrecognised template component.");
        }
        internal static string Cuts(WorkshopStudy study)
        {
            var csv=new StringBuilder("Ref,Part,Qty,Envelope X (mm),Envelope Y (mm),Envelope Z (mm),Appearance only,Preparation (no allowance),Dimension basis\r\n");
            int index=0;
            foreach(var p in study.Parts)
            {
                var size=Envelope(study,index);
                csv.Append(PartKey(index++)).Append(',').Append(Cell(p.Name)).Append(",1,")
                    .Append(WorkshopStudy.Length(size.X)).Append(',').Append(WorkshopStudy.Length(size.Y)).Append(',')
                    .Append(WorkshopStudy.Length(size.Z)).Append(',').Append(Cell(p.Finish)).Append(',')
                    .Append(Cell(Method(study,p))).Append(',').Append(study.Parametric?"Nominal template":"Approximate mesh").Append("\r\n");
            }
            return csv.ToString();
        }
        internal static string Instructions(WorkshopStudy study)
        {
            var doc=new StringBuilder();
            doc.AppendLine(study.Name.ToUpperInvariant()+"   /   RONIN WORKSHOP")
                .AppendLine("Assembly study   ·   Dimensions in millimetres   ·   Not approved for manufacture")
                .AppendLine().AppendLine((study.Parametric?"Nominal overall envelope    ":"Approximate mesh envelope    ")+WorkshopStudy.Extent(Envelope(study)))
                .AppendLine("Source    "+study.Stamp);
            var spec=study.Design;
            if(spec!=null && spec.Dimensions.Count!=0)doc.AppendLine("Model settings    "+spec.Details);
            doc.AppendLine().AppendLine("PARTS    /    X × Y × Z    /    "+(study.Parametric?"Nominal envelopes, excluding allowances":"Approximate mesh bounds only"));
            if(spec!=null && spec.Kind=="gearbox")doc.AppendLine("Gear sizes refer to round blanks at the tooth tip diameter. The projected tooth spans vary with angle.");
            for(int i=0;i<study.Parts.Length;i++)
            {
                var p=study.Parts[i];
                doc.AppendLine(PartKey(i)+"    "+p.Name+"    "+WorkshopStudy.Extent(Envelope(study,i)));
            }
            doc.AppendLine().AppendLine("ASSEMBLY SEQUENCE    /    Model review only");
            if(spec!=null && spec.Kind=="bracket")
            {
                var d=spec.Dimensions;
                doc.AppendLine("1. Set P01 upright with the foot extending towards +Y. Check the back and foot thickness.")
                   .AppendLine("2. Check the horizontal centre spacing of "+d["Spacing"].ToString("0.###",CultureInfo.InvariantCulture)+" mm. The model uses "+d["Bolts"]+" holes of diameter "+d["Hole"].ToString("0.###",CultureInfo.InvariantCulture)+" mm.");
                for(int i=1;i+1<study.Parts.Length;i+=2)
                {
                    decimal x=d["Spacing"]*(i%4==1?-.5m:.5m);
                    decimal z=d["Thickness"]+(d["Height"]-d["Thickness"])*(d["Bolts"]==2?.5m:i<5?.25m:.75m);
                    doc.AppendLine((3+(i-1)/2)+". Centre washer "+PartKey(i)+" and fastener "+PartKey(i+1)+" at X "+x.ToString("0.#####",CultureInfo.InvariantCulture)+", Z "+z.ToString("0.#####",CultureInfo.InvariantCulture)+" on the +Y face.");
                }
                doc.AppendLine("Check that the washers seat flat. The model omits threads, anchors, bend radius and load calculations.");
            }
            else if(spec!=null && spec.Kind=="pulley")
            {
                doc.AppendLine("1. Align the lower flange P02 with the lower face of drum P01. Keep the central openings concentric.")
                    .AppendLine("2. Place upper flange P03 on the opposite face and check the clear belt width of "+spec.Dimensions["Width"].ToString("0.###",CultureInfo.InvariantCulture)+" mm.")
                    .AppendLine("3. Align bush P04 through all three openings. Its ends align with the outer flange faces.")
                    .AppendLine("4. Check bore, bush fit, retention and run-out before considering a real shaft. No fastening method is specified.");
            }
            else if(spec!=null && spec.Kind=="gearbox")
            {
                doc.AppendLine("1. Identify the three axes in P01. Their centres run from X −54 through 0 to +54 at Y 0.")
                    .AppendLine("2. Align shafts P05, P06 and P07 in order. Seat input pinion P08 opposite counter gear P09 on the lower stage.")
                    .AppendLine("3. Align intermediate pinion P10 on P06 opposite output gear P11 on P07 on the upper stage.")
                    .AppendLine("4. Fit walls P03 and P04, then locate the three upper shaft ends in cover P02. Check both gear pairs in the viewer.")
                    .AppendLine("The nominal reduction is 4 to 1. Bearings, retention, lubrication, strength and usable tolerances need a separate design review.");
            }
            else
            {
                doc.AppendLine("The source contains geometry only. This is a dry-fit inspection sequence. Confirm the actual order against the supplier drawing.");
                var datum=study.Parts.OrderByDescending(p=>p.Size.LengthSquared()).First();
                doc.AppendLine("1. Orient "+datum.Name+" as the reference part with Z up. Use the three views for orientation.");
                int step=2;
                foreach(var p in study.Parts.Where(p=>p!=datum))
                    doc.AppendLine((step++)+". Align "+p.Name+" with its model position. Its envelope centre from the reference centre is "+
                        WorkshopStudy.Extent(p.Mid-datum.Mid)+" (X, Y, Z). Check the contacting faces and the insertion path.");
            }
            doc.AppendLine().AppendLine("BEFORE CUTTING")
               .AppendLine("Use the assembled axes. Check the original geometry, units, stock form and grain direction. Sizes are rounded to 0.001 mm.")
               .AppendLine("Confirm actual material and grade separately. Display colours are finishes only. Add kerf, workholding, bend and machining allowances as appropriate.")
               .AppendLine("Mesh distances are approximate. Confirm dimensions against the design and obtain engineering approval for real loads or moving parts.");
            return doc.ToString();
        }
    }
}
