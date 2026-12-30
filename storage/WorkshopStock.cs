using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Storage
{
    internal sealed class WorkshopStock : PersonalRecord
    {
        internal static readonly string[] Categories={"Material","Offcut","Fixing","Tool"};
        internal static readonly string[] Units={"pieces","metres","millimetres","sheets","kg","litres","boxes"};
        public sealed class Line
        {
            public string Category {get;set;}
            public string Name {get;set;}
            public string Location {get;set;}
            public string Detail {get;set;}
            public string Unit {get;set;}
            public decimal Quantity {get;set;}
            public decimal Minimum {get;set;}
            internal bool Low {get{return Quantity<=Minimum;}}
            internal string Amount {get{return Quantity.ToString("0.###",CultureInfo.InvariantCulture)+" "+(Quantity==1 && Unit=="boxes"?"box":Quantity==1 && Unit!="kg"?Unit.TrimEnd('s'):Unit);}}
            internal string Summary {get{return Name+" · "+Amount+(Detail==""?"":" · "+Detail)+(Location==""?"":" · "+Location);}}
            public override string ToString(){return (Low?"Low   ·   ":"")+Category+"    "+Summary;}
        }
        public List<Line> Items {get;set;}
        public WorkshopStock(){Items=new List<Line>();}
        internal static bool Counts(string unit){return unit=="pieces" || unit=="sheets" || unit=="boxes";}
        internal static bool AmountValid(decimal n,string unit)
        {
            return n>=0 && n<=1000000 && Math.Round(n,Counts(unit)?0:3)==n;
        }
        internal static bool Same(Line a,Line b)
        {
            return a.Category==b.Category && a.Unit==b.Unit &&
                String.Equals(a.Name,b.Name,StringComparison.OrdinalIgnoreCase) &&
                String.Equals(a.Location,b.Location,StringComparison.OrdinalIgnoreCase) &&
                String.Equals(a.Detail,b.Detail,StringComparison.OrdinalIgnoreCase);
        }
        internal override void Check()
        {
            Ensure(Items!=null && Items.Count<=600);
            foreach(var line in Items)
                Ensure(line!=null && Categories.Contains(line.Category) && Units.Contains(line.Unit) && ValidText(line.Name,80) &&
                    !String.IsNullOrWhiteSpace(line.Name) && ValidText(line.Location,75) && ValidText(line.Detail,80) &&
                    AmountValid(line.Quantity,line.Unit) && AmountValid(line.Minimum,line.Unit));
        }
        internal static Line Draft(string request)
        {
            var match=Regex.Match(request,@"^(?:add|log|record) (?<qty>[0-9]{1,7}(?:\.[0-9]{1,3})?|(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)[ -](?:one|two|three|four|five|six|seven|eight|nine)|(?:a|one) hundred|[a-z]+) (?:(?<unit>metres?|millimetres?|sheets?|pieces?|boxes|box|kg|kilograms?|litres?|mm|m) (?:of )?)?(?<name>.{1,80}?)(?: (?:in|at) (?<location>.{1,75}?))? (?:to|in) (?:my |the )?(?:workshop )?(?:inventory|stock)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!match.Success)return null;
            string raw=match.Groups["qty"].Value.ToLowerInvariant(),unit=match.Groups["unit"].Value.ToLowerInvariant();
            if(unit=="")unit="pieces";
            else if(unit=="mm")unit="millimetres";
            else if(unit=="m")unit="metres";
            else if(unit.StartsWith("kilogram",StringComparison.Ordinal))unit="kg";
            else if(unit=="box")unit="boxes";
            else if(!unit.EndsWith("s",StringComparison.Ordinal) && unit!="kg")unit+="s";
            decimal count;
            if(!Decimal.TryParse(raw,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out count))
            {
                int n;if(!LocalIntents.TrySpokenNumber(raw,out n))return null;count=n;
            }
            if(!AmountValid(count,unit))return null;
            string name=match.Groups["name"].Value, category=Regex.IsMatch(name,@"\boff[ -]?cuts?\b",RegexOptions.IgnoreCase)?"Offcut":
                Regex.IsMatch(name,@"\b(?:bolts?|screws?|washers?|rivets?|nuts?|fixings?)\b",RegexOptions.IgnoreCase)?"Fixing":
                Regex.IsMatch(name,@"\b(?:hammers?|tools?|drills?|saws?|clamps?|spanners?|files?|vices?)\b",RegexOptions.IgnoreCase)?"Tool":"Material";
            return new Line{Name=name,Location=match.Groups["location"].Value,Category=category,Detail="",Unit=unit,Quantity=count};
        }
        internal IEnumerable<Line> Search(string query)
        {
            var parts=StockKey(query).Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)
                .Where(t=>t!="my" && t!="the" && t!="is" && t!="are" && t!="of").ToArray();
            bool low=parts.Contains("low");
            foreach(var row in Items)
            {
                if(low && !row.Low)continue;
                string name=StockKey(row.Category+" "+row.Name+" "+row.Location+" "+row.Detail+" "+row.Unit);
                var words=name.Split(' ');
                if(parts.All(t=>t=="low" || t=="stock" || words.Any(w=>w==t || (t.Length>2 && w.TrimEnd('s')==t.TrimEnd('s')))))yield return row;
            }
        }
        private static string StockKey(string value)
        {
            return Regex.Replace(StoryShelf.Key(value).Replace("aluminum","aluminium"),@"\bm ([0-9]+)\b","m$1");
        }
    }
}
