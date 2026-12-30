using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Immutable references to named public places. A location is never
    // inferred from a desktop, account, network or device.
    internal sealed class GeoJourney
    {
        internal Place From,To;
        internal string Mode;
        internal bool Weather,Live;
        internal string Missing;
        internal Place[] Options;
        private Place[] second;
        internal bool Route {get{return Mode=="route"||Mode=="flight";}}
        internal bool Ready {get{return Missing==null&&Options==null;}}
        internal string Prompt
        {
            get{
                if(Missing!=null)return "I can't locate that in the offline atlas. Try a city and country, or an airport code.";
                if(Options==null)return "";
                return "Which "+Options[0].Label+"? "+String.Join(", ",Options.Select(p=>p.Qualifier).Distinct().Take(3))+
                    (Options.Length>3?", or another region?":"?");
            }
        }
        private void Continue()
        {
            if(second==null)return;
            if(second.Length>1)Options=second;
            else To=second[0];
            second=null;
        }
        internal bool Answer(string words)
        {
            if(Options==null || words.Length>64)return false;
            var pick=Atlas.Key(Regex.Replace(words,@"^(?:the one in|in|i meant|the) ",""));
            var index=Array.IndexOf(new[]{"first","second","third"},pick.Replace(" one",""));
            var matches=index>=0? Options.Skip(index).Take(1).ToArray():
                Options.Where(p=>p.Matches(pick)||Atlas.Key(p.Qualifier)==pick).ToArray();
            if(matches.Length!=1)return false;
            Options=null;
            if(From!=null)To=matches[0];
            else {From=matches[0];Continue();}
            return true;
        }
        private static bool Valid(string q)
        {
            return q.Length<=90 && Regex.IsMatch(q,@"^[\p{L}\p{M}][\p{M}\p{L} .,'’-]+$") &&
                !Regex.IsMatch(q,@"\b(?:my|this|your|our|that|next|tonight|tomorrow|yesterday|today|me|app|screen|files?|folder|notes?|desktop|project|train|here|home|location|ip address|time settings|near me)\b");
        }
        private static Place[] Lookup(string q,string mode)
        {
            var term=Regex.Replace(q,@"^(?:(?:the )?(?:city|country) of |the )|(?: on (?:earth|the globe|a globe|the map)| in 3d)$","").Trim();
            var matches=Atlas.Book.Find(term,country:mode=="country");
            if(mode!="flight"&&mode!="route"&&mode!="airport"&&term.Length<=3)
                matches=matches.Where(p=>!p.Airport).ToArray();
            return matches;
        }
        internal static GeoJourney Parse(string phrase,Place previous=null)
        {
            if(phrase.Length>240)return null;
            string q=Regex.Replace(phrase.Trim().TrimEnd('.', '?', '!').ToLowerInvariant(),@"^(?:please )?(?:(?:could|can|would|will) you (?:please )?)?","");
            if(q.Contains("&"))q=Regex.Replace(q,@" *& *"," and ");
            if(Regex.IsMatch(q,@"^(?:(?:show(?: off| me)?|open|launch|spin|display|bring up|take me to) )?(?:the |an? )?(?:3d |interactive )?(?:globe|world map|atlas|planet earth|earth globe|earth in 3d)$")||
                q=="show me earth"||q=="show off earth")return new GeoJourney{Mode="globe"};
            q=Regex.Replace(q,@"^(?:find|show(?: me)?|display) (.+?) on (?:the )?(?:globe|world map|map)$","globe $1");
            q=Regex.Replace(q,@"^(?:open|show(?: me)?|launch|display) (?:the )?(?:globe|world map|atlas) (?:at|on|for|in|of|and (?:show|highlight|zoom in on|fly to)) (.+)$","globe $1");
            if(previous!=null && Regex.IsMatch(q,@"^(?:highlight|show me|light up|show) (?:that|this|the|its) country$"))
                return new GeoJourney{Mode="country",From=Atlas.Book.Find(previous.Country,country:true).FirstOrDefault(),Missing=Atlas.Book.Find(previous.Country,country:true).Length==0?"country":null};
            if(previous!=null && Regex.IsMatch(q,@"^(?:what(?:'s| is) |show (?:me )?|check )?(?:the )?(?:current )?weather (?:like )?(?:there|in that city)(?: now| right now)?$"))
                return new GeoJourney{Mode="place",From=previous,Weather=true};
            var route=Regex.Match(q,@"^(?:(?:show off|show me|show|plot|map|visuali[sz]e|trace|take me on|let's see|track) )?(?:an? |the )?(?<live>live |current |real[- ]time )?(?<mode>flight|route|path|trip|journey|arc|distance|fly|take me|how far is it|how far) (?:from )?(?<a>.+?) to (?<b>.+)$");
            if(!route.Success)route=Regex.Match(q,@"^(?<mode>compare|show off|show me|how far apart are|(?:show me )?(?:the )?distance between) (?<a>.+?) (?:and|vs\.?|versus) (?<b>.+)$");
            if(!route.Success)route=Regex.Match(q,@"^(?<mode>how far) is (?<a>.+?) from (?<b>.+)$");
            if(!route.Success && Regex.IsMatch(q,@"^(?:track|locate|where is|show me) (?:a |the |my )?(?:live |current )?(?:flight(?: [a-z0-9 -]{2,24})?|[a-z]{2,3} ?[0-9]{2,4})(?: now| live)?$"))
                return new GeoJourney{Live=true,Mode="untracked"};
            var request=new GeoJourney();
            Place[] first;
            if(route.Success)
            {
                string kind=route.Groups["mode"].Value;
                bool comparison=kind=="compare"||kind.StartsWith("show");
                request.Mode=comparison?"compare":(kind=="flight"||kind=="fly")?"flight":"route";
                string a=route.Groups["a"].Value,b=route.Groups["b"].Value;
                request.Live=route.Groups["live"].Success || q.StartsWith("track ") || b.EndsWith(" live");
                if(b.EndsWith(" live"))b=b.Substring(0,b.Length-5).Trim();
                if(!Valid(a)||!Valid(b))return null;
                first=Lookup(a,request.Mode);
                var dest=Lookup(b,request.Mode);
                if(first.Length==0 || dest.Length==0)
                    return comparison || kind.Contains("distance") || kind=="how far"?null:new GeoJourney{Missing="endpoint"};
                request.second=dest;
            }
            else
            {
                var m=Regex.Match(q,@"^(?<verb>take me to|show off|show me|show|fly to|zoom (?:in )?(?:to|on)|visit|highlight|locate|where is|find on the globe|go to|pin|globe|put a pin in|take us to) (?<place>.+)$");
                if(!m.Success)return null;
                string verb=m.Groups["verb"].Value,name=m.Groups["place"].Value;
                bool explicitGlobe=Regex.IsMatch(verb,@"^(?:take me to|fly to|globe|take us to|find on the globe|put a pin in)$") || name.EndsWith(" on the globe");
                if(name.StartsWith("how ") || name.StartsWith("a ") || name.StartsWith("your ") || name.StartsWith("an "))return null;
                if(previous!=null && name=="there")return new GeoJourney{From=previous,Mode="place"};
                request.Weather=Regex.IsMatch(name,@"\b(?:current )?weather\b");
                if(request.Weather)name=Regex.Replace(name,@"^(?:the )?(?:current )?weather (?:in|at|for) |(?:,? (?:and |with |including )(?:the |its )?(?:current )?weather(?: there)?)$","").Trim();
                bool country=name.StartsWith("the country of ") || name.StartsWith("country of ");
                if(!Valid(name))return null;
                if(verb=="show" && !country && !Atlas.NamedCountry(name))return null;
                request.Mode=country?"country":name.Contains("airport")?"airport":"place";
                first=Lookup(name,request.Mode);
                if(verb=="show" && !country && !name.EndsWith(" on the globe") && !first.Any(p=>p.Nation||p.Constituent))return null;
                if(first.Length==0)return explicitGlobe?new GeoJourney{Missing="place"}:null;
            }
            if(first.Length==1){request.From=first[0];request.Continue();}
            else request.Options=first;
            return request;
        }
        internal static string Km(double distance)
        {
            return distance.ToString(distance>=10?"N0":"N1",CultureInfo.GetCultureInfo("en-GB"))+" km";
        }
        internal static string Clock(Place p,DateTimeOffset now)
        {
            var time=Atlas.Book.Local(p,now);
            return time.HasValue ? time.Value.ToString("HH:mm 'on' d MMMM",CultureInfo.GetCultureInfo("en-GB")) : "";
        }
        private static string Note(Place p)
        {
            if(p.Constituent)return p.Name+", United Kingdom. The marker identifies the constituent country within the UK outline.";
            if(p.Nation)return p.Name+" is outlined on the map."+(p.Area!=""?" The atlas lists "+p.Area+" as its capital.":"");
            if(p.Airport)return p.Name+", "+p.Country+". The pin marks the airport reference point.";
            string nation=Regex.IsMatch(p.Country,@"^(?:United (?:Kingdom|Arab Emirates|States)|Netherlands|Philippines|Bahamas|Maldives|Dominican Republic|Gambia|Czech Republic)") ? "the "+p.Country:p.Country;
            string region=p.Capital ? p.Name+" is the capital of "+nation : p.Name+", "+p.Qualifier;
            // Beats and inspector notes can be replayed hours later. The placard
            // owns the live clock. Explicit time questions sample it on demand.
            return region+".";
        }
        internal Place[] Markers {get;private set;}
        internal ScenePlan Scene()
        {
            if(!Ready)throw new InvalidOperationException("Resolve a place first.");
            bool world=From==null;
            var pins=new List<Place>();
            if(!world)
            {
                pins.Add(From);
                if(To!=null)pins.Add(To);
                else pins.AddRange(Atlas.Book.Nearby(From));
            }
            Markers=pins.ToArray();
            var assets=new List<SceneAsset>{Atlas.Relief(false),Atlas.Relief(true)};
            var data=new List<object>();
            var labels=new List<StudioPart>();
            var steps=new List<SceneBeat>();
            string title=world?"Planet Earth":To==null?(From.Airport?From.Id+" · "+From.Country:From.Name):From.Label+"  "+(Mode=="compare"?"and":"to")+"  "+To.Label;
            if(title.Length>98)title=Mode=="flight"?"Illustrative flight":"Geographic comparison";
            int primary=To==null?1:2;
            var codes=new List<string>();
            foreach(var code in pins.Take(primary).Select(p=>p.Code).Distinct())
            {
                var asset=Atlas.Outline(code);
                if(asset!=null){assets.Add(asset);codes.Add(code.ToLowerInvariant());}
            }
            for(int i=0;i<pins.Count;i++)
            {
                var point=pins[i];
                string id="pin"+i,detail=Note(point);
                if(point.Nation&&!codes.Contains(point.Code.ToLowerInvariant()))
                    detail=point.Name+" · "+(point.Code=="UM"?"the pin marks Wake Atoll in this island group.":"map marker only at this scale.");
                string distance=i==0?"":Km(From.Distance(point));
                data.Add(new {id,name=point.Name,label=point.Label,cc=point.Code.ToLowerInvariant(),region=point.Qualifier,
                    country=point.Country,lat=point.Latitude,lon=point.Longitude,zone=point.Zone,
                    kind=point.Kind,distance,detail});
                labels.Add(new StudioPart(id,point.Name,detail));
            }
            double length=To==null?0:From.Distance(To);
            if(world)steps.Add(new SceneBeat("Earth","Turn the globe, or name a city. The day and night boundary follows the time on this PC.",8,44,pitch:19));
            else if(To==null)
            {
                var card=labels[0];
                steps.Add(new SceneBeat(card.Name,card.Purpose,6,From.Longitude,selection:card.Id,pitch:Clamp(From.Latitude),zoom:1.08,speech:Weather?"":null));
                bool outlined=From.Nation && codes.Contains(From.Code.ToLowerInvariant());
                string more=outlined?"Country outlines follow Natural Earth. The pin marks a map label position.":
                    pins.Count>1?"The map also marks "+pins[1].Name+", about "+Km(From.Distance(pins[1]))+" away by great circle.":
                    "The pin marks the atlas location. The map shows regional terrain.";
                steps.Add(new SceneBeat(outlined?"Country outline":"Regional view",more,6,From.Longitude,selection:card.Id,pitch:Clamp(From.Latitude),zoom:ToZoom(From),speech:Weather?"":null));
            }
            else
            {
                string method=From.Nation||To.Nation?"between map label positions":"between reference points";
                string distance=Km(length)+" by great circle "+method+", using a mean Earth radius of 6,371 km.";
                string flight=Live?"I don't have live tracking for this journey. This is an illustrative route.":"Illustrative route. No live aircraft positions.";
                steps.Add(new SceneBeat(Mode=="compare"?"Geographic comparison":"Illustrative route",
                    (Route?flight+" ":"")+distance,6,From.Longitude,selection:"pin0",pitch:Clamp(From.Latitude),zoom:1.1));
                steps.Add(new SceneBeat(labels[0].Name,labels[0].Purpose,5,From.Longitude,selection:"pin0",pitch:Clamp(From.Latitude),zoom:1.6));
                if(Route && length>.1)steps.Add(new SceneBeat("Great-circle path","The trace follows the shorter arc on a sphere. It gives no departure time or actual flight track.",
                    Math.Min(17,Math.Max(7,length/1000)),To.Longitude,pitch:Clamp(To.Latitude),zoom:1.25));
                steps.Add(new SceneBeat(labels[1].Name,labels[1].Purpose,6,To.Longitude,selection:"pin1",pitch:Clamp(To.Latitude),zoom:1.45));
            }
            var countries=Atlas.Book.Countries.OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase)
                .Select(p=>new[]{p.Code,p.Name}).ToArray();
            assets.Add(SceneAsset.Json("data",new {mode=Mode,live=Live,marks=data,outlines=codes,km=length,countries}));
            var plan=new ScenePlan("earth",title,"Natural Earth · GeoNames · offline atlas",
                pins.Any(p=>p.Airport)?"OurAirports · illustrative only":"Relief and borders · 1:50m",labels.Select(p=>p.Id),assets,steps.ToArray()).Describe(labels);
            for(int i=0;i<pins.Count;i++)plan.Cite(labels[i].Id,pins[i].Link);
            return plan;
        }
        private static double Clamp(double lat){return Math.Min(89,Math.Max(-89,lat));}
        private static double ToZoom(Place point){return point.Nation?1.43:2.25;}
    }
}
