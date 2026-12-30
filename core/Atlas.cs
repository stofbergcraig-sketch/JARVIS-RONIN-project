using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed class Place
    {
        internal readonly string Kind,Id,Name,Alias,Code,Country,Area,Zone,Region,Source;
        internal readonly double Latitude,Longitude;
        internal readonly int Size;
        internal bool Airport {get{return Kind=="A";}}
        internal bool Nation {get{return Kind=="C";}}
        internal bool Constituent {get{return Kind=="R";}}
        internal bool Capital {get{return Kind=="K";}}
        internal bool City {get{return Capital||Kind=="P";}}
        internal string Label {get{return Airport ? Id : Name;}}
        internal string Qualifier {get{return Nation?"Country":Area!="" && Area!=Name && Area!=Country ? Area+", "+Country:Country;}}
        internal string Link
        {
            get{
                if(Airport)return "https://ourairports.com/airports/"+Alias+"/";
                return "https://www.geonames.org/"+Source+"/";
            }
        }
        internal Place(string[] p,string[] info)
        {
            Kind=p[0]; Id=p[1]; Name=p[2];Alias=p[3]; Code=p[4]; Country=info[2];
            Latitude=double.Parse(p[5],CultureInfo.InvariantCulture);
            Longitude=double.Parse(p[6],CultureInfo.InvariantCulture);
            Size=int.Parse(p[7],CultureInfo.InvariantCulture);
            Area=p[8];Zone=p[9];Region=p[10];Source=Nation?info[4]:Id;
        }
        internal double Distance(Place target)
        {
            const double rad=Math.PI/180;
            double y=Math.Sin((target.Latitude-Latitude)*rad/2),x=Math.Sin((target.Longitude-Longitude)*rad/2);
            double h=y*y+Math.Cos(Latitude*rad)*Math.Cos(target.Latitude*rad)*x*x;
            return 12742*Math.Asin(Math.Min(1,Math.Sqrt(Math.Max(0,h))));
        }
        internal bool Matches(string input)
        {
            return (Region!="" && Atlas.Key(Region)==input) || (Area!="" && Atlas.Key(Area)==input) ||
                Atlas.Key(Country)==input || Atlas.Key(Code)==input || Atlas.Key(Name)==input;
        }
    }

    // One lazy gazetteer. No geolocation, file paths or network lookup. The
    // baked country outlines are fetched individually only for the chosen map.
    internal sealed class Atlas
    {
        private static readonly Lazy<Atlas> loaded=new Lazy<Atlas>(()=>new Atlas());
        // Everyday questions need just the small country index. Opening a map
        // would otherwise load every city and airport on the first voice turn.
        private static readonly Lazy<Dictionary<string,string>> capitals =
            new Lazy<Dictionary<string,string>>(ReadCapitals);

        private static Dictionary<string,string> ReadCapitals()
        {
            var result = new Dictionary<string,string>(StringComparer.Ordinal);
            using (var stream = Open("Atlas"))
            using (var book = new ZipArchive(stream,ZipArchiveMode.Read))
            foreach (var row in Read(book,"names.tsv"))
            {
                // Only the single, unambiguous cases. Multiple seats, disputed
                // or transitional capitals need more context than this table.
                if (row.Length < 4 || String.IsNullOrWhiteSpace(row[3]) ||
                    Regex.IsMatch(row[0], @"\A(?:ZA|BO|SZ|IL|PS|LK|ID|MY|NL|SD|YE|BJ|CI|KZ|NR|CH|GQ)\z"))
                    continue;
                string country = row[2], city = row[0]=="US" ? "Washington, D.C." : row[3];
                if (row[0]=="US" || row[0]=="GB" || row[0]=="AE" || row[0]=="PH")
                    country = "the " + country;
                result[Key(row[2])] = "The capital of " + country + " is " + city +
                    (city.EndsWith(".",StringComparison.Ordinal) ? "" : ".");
            }
            return result;
        }

        internal static string CapitalAnswer(string country)
        {
            string answer;
            return capitals.Value.TryGetValue(Common(Key(country)),out answer) ? answer : null;
        }

        private static readonly Lazy<HashSet<string>> countryNames=new Lazy<HashSet<string>>(()=>{
            var names=new HashSet<string>(StringComparer.Ordinal) { "england","scotland","wales","northern ireland" };
            using(var stream=Open("Atlas"))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
            foreach(var row in Read(zip,"names.tsv"))
                if(row[0]!="AN" && row[0]!="CS")names.Add(Key(row[2]));
            return names;
        });
        internal static bool NamedCountry(string value)
        {
            string key=Key(value);
            return countryNames.Value.Contains(Common(key)) ||
                (key.StartsWith("the ",StringComparison.Ordinal) && countryNames.Value.Contains(Common(key.Substring(4))));
        }
        // Reuse the installed GeoNames snapshot, without starting the renderer or
        // treating the most populous match as proof of a unique country.
        private static readonly Lazy<Dictionary<string,string>> cityCountries=
            new Lazy<Dictionary<string,string>>(()=> {
                var byName=new Dictionary<string,string>(StringComparer.Ordinal);
                using(var stream=Open("Atlas"))
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
                {
                    var countries=Read(zip,"names.tsv").ToDictionary(r=>r[0],r=>r[2]);
                    foreach(var row in Read(zip,"places.tsv"))
                    {
                        if(row[0]!="P" && row[0]!="K")continue;
                        string name=Key(row[2]),nation,existing;
                        if(name.Length<3 || !countries.TryGetValue(row[4],out nation))continue;
                        if(byName.TryGetValue(name,out existing) && existing!=nation)nation="";
                        byName[name]=nation;
                    }
                }
                return byName;
            });
        internal static string CityCountry(string city)
        {
            string match;
            if(!cityCountries.Value.TryGetValue(Key(city),out match))return null;
            return match.Length==0?"I found that name in more than one country. Which region do you mean?":match+".";
        }
        internal static Atlas Book { get{return loaded.Value;} }
        private readonly Dictionary<string,List<Place>> match=new Dictionary<string,List<Place>>(StringComparer.Ordinal);
        private readonly Dictionary<string,string[]> nations=new Dictionary<string,string[]>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> zones=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly List<Place> places=new List<Place>();
        internal int Count{get{return places.Count;}}
        private static Stream Open(string name)
        {
            var stream=typeof(Atlas).Assembly.GetManifestResourceStream("Ronin."+name);
            if(stream==null)throw new InvalidDataException("Offline atlas asset missing.");
            return stream;
        }
        private static IEnumerable<string[]> Read(ZipArchive book,string file)
        {
            var part=book.GetEntry(file);
            if(part==null || part.Length>6000000)throw new InvalidDataException("Atlas index missing.");
            using(var line=new StreamReader(part.Open(),Encoding.UTF8))
            {
                string s;
                while((s=line.ReadLine())!=null)yield return s.Split('\t');
            }
        }
        private Atlas()
        {
            using(var stream=Open("Atlas"))
            using(var book=new ZipArchive(stream,ZipArchiveMode.Read))
            {
                foreach(var r in Read(book,"zones.tsv"))zones.Add(r[0],r[1]);
                foreach(var r in Read(book,"names.tsv"))nations.Add(r[0],r);
                foreach(var r in Read(book,"places.tsv"))
                {
                    var place=new Place(r,nations[r[4]]);
                    places.Add(place);
                    Index(place.Name,place);
                    if(place.Alias.Length>0)Index(place.Alias,place);
                    if(place.Nation||place.Airport)Index(place.Id,place);
                    if(place.Nation)Index(nations[place.Code][1],place);
                    if(place.Airport && place.Name.EndsWith(" Airport",StringComparison.Ordinal))
                    {
                        var simple=place.Name.Replace(" International Airport","").Replace(" Airport","");
                        if(simple!=place.Area)Index(simple,place);
                        else Index(place.Area+" airport",place);
                    }
                }
            }
            // Natural Earth map-unit labels supplement regions in a parent
            // country's polygon. A marker is not a fabricated national border.
            // See docs/ATLAS.md for the pinned public-domain source and scales.
            Point("CC","-12.159615","96.830147");
            Point("CX","-10.490789","105.672590");
            Point("SJ","78.778287","18.080737");
            Point("BQ","17.543800","-63.133400");
            Point("TK","-8.561824","-172.486290");
            Point("YT","-12.774755","45.151319");
            Point("RE","-21.113488","55.535699");
            Point("MQ","14.711979","-61.055657");
            Point("GP","16.299332","-61.433565");
            Point("GF","3.999223","-53.068349");
            Point("GI","36.129426","-5.346700");
            Point("BV","-54.415335","3.414486");
            Point("UM","19.285663","166.644535"); // Wake Atoll, one of the group
            Point("GB","52.609810","-1.402032","England","6269131");
            Point("GB","56.792374","-4.045025","Scotland","2638360");
            Point("GB","52.135859","-3.643798","Wales","2634895");
            Point("GB","54.655506","-6.466325","Northern Ireland","2641364");
        }
        private void Point(string code,string lat,string lon,string name=null,string id=null)
        {
            var info=nations[code];
            if(name==null && places.Any(p=>p.Nation && p.Code==code))return;
            var point=new Place(new[]{name==null?"C":"R",id??code,name??info[2].Trim(),"",code,lat,lon,"0",
                name==null?info[3]:"",name==null?"":"Europe/London",""},info);
            places.Add(point);
            Index(point.Name,point);
            if(name==null){Index(code,point);Index(info[1],point);}
        }
        internal IEnumerable<Place> Countries {get{return places.Where(p=>p.Nation);}}
        private void Index(string s,Place place)
        {
            string k=Key(s);
            if(k=="")return;
            List<Place> group;
            if(!match.TryGetValue(k,out group))match.Add(k,group=new List<Place>());
            if(!group.Contains(place))group.Add(place);
        }
        internal static string Key(string value)
        {
            if(string.IsNullOrWhiteSpace(value))return "";
            bool gap=false;
            var result=new StringBuilder();
            foreach(char c in value.Normalize(NormalizationForm.FormD))
            {
                if(char.IsLetterOrDigit(c))
                {
                    if(gap && result.Length>0)result.Append(' ');
                    result.Append(char.ToLowerInvariant(c));gap=false;
                }
                else if(c==' '||c=='-'||c==','||c=='/')gap=true;
            }
            return result.ToString();
        }
        private static string Common(string input)
        {
            switch(input)
            {
                case "uk":case "great britain":case "britain":return "united kingdom";
                case "us":case "america":case "usa":case "united states of america":return "united states";
                case "nyc":return "new york city";
                case "uae":return "united arab emirates";
                case "holland":return "netherlands";
                case "vatican city":case "holy see":return "vatican";
                case "palestine":case "state of palestine":return "palestinian territory";
                case "turkiye":return "turkey";
                case "czech republic":return "czechia";
                case "macedonia":return "north macedonia";
                case "cote divoire":case "cote d ivoire":return "ivory coast";
                case "cape verde":return "cabo verde";
                case "burma":return "myanmar";
                case "swaziland":return "eswatini";
                case "east timor":return "timor leste";
                case "the gambia":return "gambia";
                case "the bahamas":return "bahamas";
                case "svalbard":return "svalbard and jan mayen";
                case "caribbean netherlands":return "bonaire saint eustatius and saba";
                case "congo brazzaville":case "republic of congo":return "republic of the congo";
                case "congo kinshasa":case "dr congo":case "drc":case "democratic republic of congo":return "democratic republic of the congo";
                case "st lucia":return "saint lucia";
                case "st kitts and nevis":return "saint kitts and nevis";
                case "st vincent and the grenadines":return "saint vincent and the grenadines";
                default:return input;
            }
        }
        private List<Place> Look(string term)
        {
            List<Place> list;
            return match.TryGetValue(Common(term),out list)?list:null;
        }
        internal Place[] Find(string input,bool airport=false,bool country=false)
        {
            string key=Key(input);
            if(key.Length<2 || key.Length>95)return new Place[0];
            string city=key;
            var found=Look(key);
            if(found==null && key.EndsWith(" airport",StringComparison.Ordinal)){
                airport=true;city=key.Substring(0,key.Length-8);found=Look(city);
            }
            if(found==null)
            {
                for(int i=key.LastIndexOf(' ');i>0;i=key.LastIndexOf(' ',i-1))
                {
                    city=key.Substring(0,i);
                    var candidates=Look(city);
                    if(candidates==null)continue;
                    string area=Common(key.Substring(i+1));
                    if(area.StartsWith("in ",StringComparison.Ordinal))area=Common(area.Substring(3));
                    var any=candidates.Where(p=>p.Matches(area)||Key(nations[p.Code][1])==area ||
                        Key(p.Qualifier)==area).ToList();
                    if(any.Count!=0){found=any;break;}
                }
            }
            if(found==null)return new Place[0];
            var results=found.Where(p=>(!airport||p.Airport)&&(!country||p.Nation||p.Constituent)).ToArray();
            // A three-letter airport request may coincide with a country code.
            // Prefer exact words for ordinary places. Never silently pick an airfield by population.
            if(results.Any(p=>p.City && Key(p.Name)==city) && !airport)
                results=results.Where(p=>!p.Airport).ToArray();
            if(!airport && results.Any(p=>(p.Nation||p.Constituent) && Key(p.Name)==Common(city)))
                results=results.Where(p=>(p.Nation||p.Constituent) && Key(p.Name)==Common(city)).ToArray();
            if(results.Length>1 && results.Any(p=>p.Airport&&Key(p.Id)==city))
                results=results.Where(p=>p.Airport&&Key(p.Id)==city).ToArray();
            results=results.OrderByDescending(p=>p.Size).ToArray();
            if(results.Length<2)return results;
            var first=results[0];
            if(first.City && first.Size>300000 && first.Size>8L*results[1].Size)
                return new[]{first};
            return results;
        }
        internal Place[] Nearby(Place anchor)
        {
            if(anchor.Nation)
                return places.Where(p=>p.Code==anchor.Code&&p.City)
                    .OrderByDescending(p=>p.Capital).ThenByDescending(p=>p.Size).Take(4).ToArray();
            var options=places.Where(p=>p.City && p!=anchor && p.Size>=100000 &&
                Math.Abs(p.Latitude-anchor.Latitude)<12)
                .Select(p=>new {point=p,km=anchor.Distance(p)})
                .Where(x=>x.km>95 && x.km<1250)
                .OrderByDescending(x=>x.point.Size/(x.km+60)).Take(100);
            var result=new List<Place>();
            foreach(var item in options)
            {
                if(result.All(p=>item.point.Distance(p)>160))result.Add(item.point);
                if(result.Count>=3)break;
            }
            return result.ToArray();
        }
        internal DateTimeOffset? Local(Place point,DateTimeOffset instant)
        {
            string windows;
            if(!zones.TryGetValue(point.Zone,out windows))return null;
            try{return TimeZoneInfo.ConvertTime(instant,TimeZoneInfo.FindSystemTimeZoneById(windows));}
            catch(TimeZoneNotFoundException){return null;}
            catch(InvalidTimeZoneException){return null;}
        }
        internal static SceneAsset Relief(bool small)
        {
            using(var source=Open(small?"SmallEarth":"Earth"))
            using(var data=new MemoryStream())
            {
                source.CopyTo(data);
                return new SceneAsset(small?"small":"relief","image/jpeg",data.ToArray());
            }
        }
        internal static SceneAsset Outline(string code)
        {
            if(!Regex.IsMatch(code,@"\A[A-Z]{2}\z"))return null;
            using(var source=Open("Atlas"))
            using(var zip=new ZipArchive(source,ZipArchiveMode.Read))
            {
                var entry=zip.GetEntry(code+".json");
                if(entry==null || entry.Length>4000000)return null;
                using(var stream=entry.Open())
                using(var data=new MemoryStream())
                {
                    stream.CopyTo(data);
                    return new SceneAsset("region-"+code.ToLowerInvariant(),"application/json",data.ToArray());
                }
            }
        }
    }
}
