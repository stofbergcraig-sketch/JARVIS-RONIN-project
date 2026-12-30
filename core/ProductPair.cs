using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Numeric series are paired by a common definition, never by guessing
    // a unit or scraping figures from a search excerpt. Keep dates with data.
    internal sealed class ProductPair
    {
        internal sealed class Entry
        {
            internal readonly string Name,Note,Url,Date;
            internal readonly double[] Values;
            internal Entry(string name,string note,string url,string date,params double[] values)
            {
                Name=ScenePlan.Clean(name,68);
                Note=ScenePlan.Clean(note,240);
                Url=url;Date=ScenePlan.Clean(date,64);
                Values=values;
            }
        }
        private const string AsAt="Checked 19 Dec 2026";
        private const string PiTest="https://www.raspberrypi.com/news/benchmarking-raspberry-pi-5/";
        private const string Pi4="https://pip-assets.raspberrypi.com/categories/545-raspberry-pi-4-model-b/documents/RP-008344-DS-7-raspberry-pi-4-product-brief.pdf?disposition=inline#page=3";
        private const string Pi5="https://www.raspberrypi.com/products/raspberry-pi-5/";
        private static Entry Pi(bool higher)
        {
            return higher ? new Entry("Raspberry Pi 5","Four Cortex-A76 cores. For sustained workloads, allow for cooling and a 5 A supply.",
                    Pi5,AsAt,764,1604,2.4,5)
                :new Entry("Raspberry Pi 4 Model B","Four Cortex-A72 cores. Check the board revision before applying the current clock specification.",
                    Pi4,AsAt,340,723,1.8,3);
        }
        private static Entry Bearing(string num,string region,double bore,double outer,double width,double dynamicRating,double rpm)
        {
            var url=region.Length==0?"https://www.skf.com/productcatalogue?designation="+num+"&language=EN&location=":
                "https://www.skf.com/"+region+"/products/rolling-bearings/ball-bearings/deep-groove-ball-bearings/productid-"+num;
            return new Entry("SKF "+num,"Single row, deep groove. "+bore+" mm bore, "+outer+" mm outside diameter and "+width+" mm width.",
                url,AsAt,bore,outer,width,dynamicRating,rpm);
        }
        private static readonly Dictionary<string,Entry> Bearings=new []{
            Bearing("6203","uk",17,40,12,9.95,24000),Bearing("6204","hr",20,47,14,13.5,20000),
            Bearing("6205","dk",25,52,15,14.8,18000),Bearing("6206","",30,62,16,20.3,15000)
        }.ToDictionary(e=>e.Name.Substring(4));
        internal readonly Entry Left,Right;
        internal readonly string Note;
        private readonly string title;
        private readonly List<Tuple<string,string,string>> rows=new List<Tuple<string,string,string>>();
        private readonly bool computer;
        private void Measure(string name,string unit,string detail)
        {
            rows.Add(Tuple.Create(name,unit,detail));
        }
        internal ProductPair(Entry a,Entry b,string caption,string summary)
        {
            Left=a;Right=b;title=caption;Note=summary;
            computer=a.Url==Pi4||a.Url==Pi5;
        }
        private static string PiId(string q,bool partial)
        {
            var m=Regex.Match(q,@"^(?:(?:the )?(?<family>raspberry (?:pi|pie)|rpi|pi) ?)?(?<v>4|four|5|five)(?: model b)?$");
            if(!m.Success||(!partial && !m.Groups["family"].Success))return "";
            var v=m.Groups["v"].Value;
            bool five=v=="5"||v=="five";
            if(five && q.EndsWith("model b"))return "";
            return five?"5":"4";
        }
        private static string BearingId(string q)
        {
            var m=Regex.Match(q,@"^(?:the )?(?:skf ?)?(?:bearing )?(62 ?0[3-6])(?: bearing)?$");
            return m.Groups[1].Value.Replace(" ","");
        }
        internal static ProductPair Lookup(string left,string right)
        {
            string a=PiId(left,false),b=PiId(right,a!="");
            if(a!="" && b!="" && a!=b)
            {
                var pair=new ProductPair(Pi(a=="5"),Pi(b=="5"),"Raspberry Pi "+a+" and Pi "+b,
                    "Pi 5 leads on CPU performance. Pi 4 asks less of the power supply. Neither result predicts the speed of your own project.");
                pair.Measure("Single core","points","Single-core Geekbench 6.2 scores. Raspberry Pi reports an average of 340 on Pi 4 and 764 on Pi 5 with 4 KB pages.");
                pair.Measure("Multi-core","points","The multi-core scores were 723 on Pi 4 and 1,604 on Pi 5. That measures a mix of CPU workloads, not a particular app.");
                pair.Measure("CPU clock","GHz","These are current board specifications. An early Pi 4 can have a different clock. Clock speed alone does not measure throughput.");
                pair.Measure("Suggested supply","A","Both use 5 volt USB-C power. The amperage is supply capacity, not constant consumption. Pi 5 can limit peripheral power on a smaller adapter.");
                return pair;
            }
            a=BearingId(left);b=BearingId(right);
            if(a=="" || b=="" || a==b || (!left.Contains("skf")&&!right.Contains("skf")&&!left.Contains("bearing")&&!right.Contains("bearing")))return null;
            var bigger=Bearings[String.CompareOrdinal(a,b)>0?a:b];
            var other=Bearings[String.CompareOrdinal(a,b)>0?b:a];
            var pair2=new ProductPair(Bearings[a],Bearings[b],"SKF "+a+" and "+b,
                bigger.Name+" has the higher dynamic rating, but "+other.Name+" has the higher limiting speed. The bores differ, so these are not interchangeable.");
            pair2.Measure("Bore","mm","Match the shaft diameter first. The bearing with the larger bore needs a different seat.");
            pair2.Measure("Outside diameter","mm","These are outer ring diameters. The housing bore and tolerance both matter.");
            pair2.Measure("Width","mm","The width sets the axial space the bearing needs.");
            pair2.Measure("Dynamic rating","kN","This catalogue rating is used in bearing life calculations. It is not a safe operating load.");
            pair2.Measure("Limiting speed","r/min","The catalogue speed limit depends on the exact variant. Check lubrication, seals and operating conditions.");
            return pair2;
        }
        internal ScenePlan Show()
        {
            var entries=new List<StudioPart>{new StudioPart("left",Left.Name,Left.Note),new StudioPart("right",Right.Name,Right.Note)};
            var beats=new List<SceneBeat>{new SceneBeat(rows.Count==0?"Reference notes":"The trade-off",Note,8)};
            if(computer)entries.Add(new StudioPart("test","Geekbench 6.2","Vendor benchmarks published 20 Oct 2023, Pi 5 at 4 KB pages. Results vary with the workload."));
            var measures=new List<object>();
            for(int i=0;i<rows.Count;i++)
            {
                string id="metric"+i;
                var row=rows[i];
                double a=Left.Values[i],b=Right.Values[i];
                double diff=Math.Abs(a-b);
                var detail=string.Format(CultureInfo.GetCultureInfo("en-GB"),"{0:N2} {1} apart. {2}",diff,row.Item2,row.Item3);
                entries.Add(new StudioPart(id,row.Item1,detail));
                beats.Add(new SceneBeat(row.Item1,row.Item3,7,selection:id));
                measures.Add(new {id,label=row.Item1,unit=row.Item2,a,b,bench=computer && i<2});
            }
            if(rows.Count==0)
                foreach(var item in entries)beats.Add(new SceneBeat(item.Name,item.Purpose,9,selection:item.Id,speech:""));
            var data=SceneAsset.Json("data",new{
                series=measures,summary=Note,books=new[]{Left,Right}.Select((x,i)=>new{
                    id=i==0?"left":"right",name=x.Name,note=x.Note,date=x.Date,source=new Uri(x.Url).IdnHost}),
                test=computer?"Geekbench 6.2  ·  20 Oct 2023  ·  Pi 5 at 4 KB pages":""
            });
            var plan=new ScenePlan("comparison",title,rows.Count==0?"Public reference extracts":"Specifications checked 19 December 2026",
                rows.Count==0?"Open both sources to check context":"Linear scales · each row starts at zero",entries.Select(e=>e.Id),new[]{data},beats.ToArray())
                .Describe(entries).Cite("left",Left.Url).Cite("right",Right.Url);
            if(computer)plan.Cite("test",PiTest);
            return plan;
        }
    }
}
