using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // One structured fact may answer several phrasings. Match only the requested
    // relation and an exact, unique subject. No fuzzy matching of names or years.
    // Data and attribution are embedded. See docs/OFFLINE-SOURCES.md.
    internal static class ReferenceShelf
    {
        private static IEnumerable<string[]> Read()
        {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Ronin.Reference"))
            {
                if(stream==null)yield break;
                using(var reader=new StreamReader(stream))
                {
                    string line;
                    while((line=reader.ReadLine())!=null)
                    {
                        var r=line.Split('\t');
                        if(r.Length!=6 || r[1]=="" || r[2]=="")throw new InvalidDataException("Malformed reference row.");
                        yield return r;
                    }
                }
            }
        }

        private static string Canon(string text)
        {
            return Atlas.Key(text.Replace('–','-').Replace('‐','-').Replace('‑','-')).Replace(" ","");
        }
        private sealed class Table
        {
            private readonly Dictionary<string,string[]> index=new Dictionary<string,string[]>(StringComparer.Ordinal);
            private readonly Dictionary<string,List<string[]>> byPerson=new Dictionary<string,List<string[]>>(StringComparer.Ordinal);
            internal Table(string topic)
            {
                foreach(var r in Read().Where(r=>r[0]==topic))
                {
                    switch(topic)
                    {
                        case "champion": Put(r[1],r);Person(r[2],r);break;
                        case "race":Put(r[1]+r[2],r);break;
                        case "prize":
                            Put(r[1]+r[2],r);
                            foreach(string name in r.Skip(3))Person(name,r);
                            break;
                        case "element":
                            Put(r[1],r);Put(r[2],r);Put(r[3],r);break;
                        case "airport":
                            Put("iata "+r[1],r);Put(r[2],r);
                            if(r[4]!="")Put("icao "+r[4],r);
                            Put(AirportSuffix.Replace(r[2],""),r);
                            if(r[1]=="LHR")Put("Heathrow",r);
                            if(r[1]=="LGW")Put("Gatwick",r);
                            if(r[1]=="STN")Put("Stansted",r);
                            if(r[1]=="CDG")Put("Charles de Gaulle",r);
                            break;
                        case "book":case "art":
                            // A title is a literal, even when it begins with "What's".
                            Put(r[1],r);Person(r[2],r);
                            Put("alias "+Article.Replace(r[1],""),r);
                            string expanded=OfflineKnowledge.Key(r[1]);
                            if(expanded!=r[1]){Put(expanded,r);Put("alias "+Article.Replace(expanded,""),r);}
                            break;
                        default:Put(r[1],r);break;
                    }
                }
            }
            private void Put(string key,string[] r)
            {
                string k=Canon(key);
                if(k.Length==0)return;
                string[] previous;
                if(index.TryGetValue(k,out previous) && previous!=r)index[k]=null;
                else index[k]=r;
            }
            private void Person(string name,string[] r)
            {
                if(name=="")return;
                string k=Canon(name);
                List<string[]> group;
                if(!byPerson.TryGetValue(k,out group))byPerson.Add(k,group=new List<string[]>());
                group.Add(r);
            }
            internal IEnumerable<string[]> Person(string key)
            {
                List<string[]> group;
                if(byPerson.TryGetValue(Canon(key),out group))return group;
                return new string[0][];
            }
            internal string[] Get(string key)
            {
                string[] r;
                return index.TryGetValue(Canon(key),out r)?r:null;
            }
        }
        private static readonly Regex AirportSuffix=new Regex(@"(?: international)? airport$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Regex Article=new Regex(@"^(?:the|an?) ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Lazy<Table> Elements=new Lazy<Table>(()=>new Table("element"));
        private static readonly Lazy<Table> Prizes=new Lazy<Table>(()=>new Table("prize"));
        private static readonly Lazy<Table> Titles=new Lazy<Table>(()=>new Table("champion"));
        private static readonly Lazy<Table> Races=new Lazy<Table>(()=>new Table("race"));
        private static readonly Lazy<Table> Books=new Lazy<Table>(()=>new Table("book"));
        private static readonly Lazy<Table> Art=new Lazy<Table>(()=>new Table("art"));
        private static readonly Lazy<Table> Airports=new Lazy<Table>(()=>new Table("airport"));
        private static readonly Lazy<Table> Planets=new Lazy<Table>(()=>new Table("planet"));

        private static string Join(IEnumerable<string> words)
        {
            var a=words.Where(x=>!String.IsNullOrEmpty(x)).Distinct().ToArray();
            return a.Length<2?string.Join("",a):string.Join(", ",a.Take(a.Length-1))+" and "+a.Last();
        }
        private static string PrizeName(string subject)
        {
            switch(subject)
            {
                case "economics":return "Prize in Economic Sciences";
                case "peace":return "Nobel Peace Prize";
                case "medicine":return "Nobel Prize in Physiology or Medicine";
                default:return "Nobel Prize in "+char.ToUpperInvariant(subject[0])+subject.Substring(1);
            }
        }

        // Generate cards on quiz demand. Don't load thousands of book or space
        // records into everyday chat, and don't dominate a quiz with star IDs.
        internal static IEnumerable<OfflineKnowledge.Card> Quiz()
        {
            foreach(var r in Read())
            {
                string labels,q,answer;
                switch(r[0])
                {
                    case "book":
                        labels="literature books";q="Who wrote "+r[1]+"?";answer=r[2];break;
                    case "art":
                        labels="art paintings";q="Who painted "+r[1]+" in the National Gallery of Art collection?";answer=r[2];break;
                    case "element":
                        labels="science chemistry periodic table";q="What is the atomic number of "+r[1]+"?";answer=r[3];break;
                    case "race":
                        labels="sports formula 1 motorsport";q="Who won the "+r[2]+" "+r[1]+"?";answer=r[3];break;
                    case "champion":
                        labels="sports formula 1 motorsport";q="Who was the F1 world champion in "+r[1]+"?";answer=r[2];break;
                    case "airport":
                        if(r[5]!="large")continue;
                        labels="geography aviation airports";q="Which airport uses the IATA code "+r[1]+"?";answer=r[2];break;
                    case "prize":
                        labels="history nobel prizes "+r[1]+(r[1]=="physics"||r[1]=="chemistry"?" science":"");
                        q="Who won the "+PrizeName(r[1])+" in "+r[2]+"?";answer=Join(r.Skip(3));break;
                    default:continue;
                }
                yield return new OfflineKnowledge.Card(labels,q,answer);
            }
        }

        private static readonly Regex Chemical=new Regex(
            @"^(?:(?:(?:what|which) (?:is |are )?|give me |tell me |name )?(?:the )?(?<p>(?:chemical |atomic |element )?symbol|atomic number|standard state|element (?:type|category)) (?:for|of) (?<e>.+?)|"+
            @"(?:what is )?(?<e>.+?)'s (?<p>(?:chemical )?symbol|atomic number|standard state)|"+
            @"(?:which|what|name the) (?:chemical )?element (?:is |uses |has |has the )?(?:the )?(?:atomic number |number |symbol |chemical symbol )?(?<e>.+?)(?: on the periodic table)?|"+
            @"what (?:does|is) (?<e>[a-z]{1,2}) (?:stand for on the periodic table|the symbol for|on the periodic table)|"+
            @"how many (?<p>protons|electrons) (?:does (?:a neutral atom of |an? (?:atom of )?)?(?<e>[a-z]+)(?: atom)? (?:have|contain)|are (?:there )?in (?:an? (?:neutral )?(?:atom of )?)?(?<e>[a-z]+)(?: atom)?)|"+
            @"(?:how many|what number of) (?<p>protons) (?:in|for) (?<e>[a-z]+))$");
        private static string[] Element(string value)
        {
            if(value=="aluminum")value="aluminium";
            if(value=="cesium")value="caesium";
            if(value=="sulphur")value="sulfur";
            return Elements.Value.Get(value);
        }
        private static string Chemistry(Match m)
        {
            var r=Element(m.Groups["e"].Value);
            if(r==null)return null;
            string p=m.Groups["p"].Value;
            if(p.EndsWith("symbol",StringComparison.Ordinal))return r[2];
            switch(p)
            {
                case "atomic number":return r[3];
                case "element type":case "element category":return r[4];
                case "standard state":return r[5];
                case "electrons":return "A neutral atom of "+r[1].ToLowerInvariant()+" has "+r[3]+" "+(r[3]=="1"?"electron":"electrons");
                case "protons":return r[3]+(r[3]=="1"?" proton":" protons");
                default:return r[1];
            }
        }

        private static readonly Regex Author=new Regex(@"^(?:(?:who (?:wrote|authored|penned)|who (?:is|was) (?:the )?author of|(?:name |tell me )?(?:the )?(?:writer|author) of) (?<title>.+)|who (?:is|was) (?<title>.+?) (?:written )?by|(?<title>.+?) (?:was )?written by (?:who|whom))$");
        private static readonly Regex Artist=new Regex(@"^(?:who painted|who (?:is|was) the (?:painter|artist) (?:of|behind)|name the artist of) (?:the painting )?(?<title>.+?)(?: in the national gallery of art collection)?$");
        private static readonly Regex Works=new Regex(@"^(?:(?:what|which) (?<kind>books|novels|paintings) did (?<name>.+?) (?:write|paint)|(?:name|list|show me|give me) (?:some )?(?<kind>books|paintings) by (?<name>.+)|what did (?<name>.+) (?<kind>write|paint))$");
        private static string Work(string key,out string source)
        {
            source="book";
            var m=Author.Match(key);
            if(!m.Success){source="art";m=Artist.Match(key);}
            if(m.Success)
            {
                string title=m.Groups["title"].Value.Trim(' ','“','”','"','\'');
                var shelf=(source=="book"?Books:Art).Value;
                var r=shelf.Get(title);
                if(r==null)
                {
                    title=Regex.Replace(title,@"^the (?:novel|book|play) ","");
                    r=shelf.Get(title)??shelf.Get("alias "+title);
                }
                if(r!=null)return r[2];
            }
            m=Works.Match(key);
            if(!m.Success)return null;
            source=m.Groups["kind"].Value.StartsWith("paint",StringComparison.Ordinal)?"art":"book";
            string response=Join((source=="book"?Books:Art).Value.Person(m.Groups["name"].Value)
                .OrderBy(r=>int.Parse(r[3])).Take(7).Select(r=>"“"+r[1]+"”"));
            return response==""?null:"The local catalogue includes "+response;
        }
        private static readonly Regex Prize=new Regex(
            @"^(?:who (?:received|won|was awarded|got)|name the winner of|who (?:is|was) the winner of) (?:the )?(?:(?:in )?(?<year>\d{4}) )?"+
            @"(?:nobel (?:prize (?:in |for )?)?(?<subject>physics|chemistry|economics|(?:physiology (?:or|and) )?medicine|peace|literature)(?: prize)?|(?<subject>physics|chemistry|economics|medicine|literature|peace) nobel(?: prize)?|(?<subject>prize in economic sciences))(?:(?: in| for| of)? (?<year>\d{4}))?$");
        private static readonly Regex PersonPrize=new Regex(
            @"^(?:(?:when|what year|which year|in what year|in which year) did (?<name>.+?) (?:win|receive|get) (?:a |the )?nobel(?: prize)?|(?:what|which) nobel(?: prizes?)? did (?<name>.+?) (?:win|receive|get))$");
        private static string Nobel(string key)
        {
            var m=Prize.Match(key);
            if(m.Success && m.Groups["year"].Captures.Count==1)
            {
                string topic=m.Groups["subject"].Value;
                if(topic.StartsWith("physiology",StringComparison.Ordinal))topic="medicine";
                if(topic=="prize in economic sciences")topic="economics";
                var r=Prizes.Value.Get(topic+m.Groups["year"].Value);
                return r==null?null:Join(r.Skip(3));
            }
            m=PersonPrize.Match(key);
            if(!m.Success)return null;
            string prizes=Join(Prizes.Value.Person(m.Groups["name"].Value).Where(r=>r[1]!="economics")
                .OrderBy(r=>r[2]).Select(r=>PrizeName(r[1])+" in "+r[2]));
            return prizes==""?null:prizes;
        }

        private static readonly Regex Winner=new Regex(
            @"^(?:who (?:won|was|became)|which (?:driver|team) won|name) (?:the )?(?:(?<y>\d{4}) )?(?:formula (?:one|1)|f1)"+
            @"(?: (?<constructor>constructors?'?)| drivers?'?)?(?: world)?(?: champion(?:ship)?| title)?(?:(?: in| for| of)? (?<y>\d{4}))?$");
        private static readonly Regex GrandPrix=new Regex(
            @"^(?:who won|which driver won|who was the winner of|(?<team>which (?:constructor|team) won)|(?<track>(?:which|what) (?:circuit|track) hosted|where was)) (?:the )?(?:(?<y>\d{4}) )?(?:(?:formula (?:one|1)|f1) )?(?<gp>[\p{L}0-9 '.-]{2,34}?) (?:grand prix|gp)(?<suffix> west)?(?:(?: in| for| of)? (?<y>\d{4}))?(?: held)?$");
        private static readonly Regex TitlesWon=new Regex(
            @"^(?:when|what years?|which years?|in (?:what|which) years?) did (?<name>.+?) win (?:the )?(?:formula (?:one|1)|f1)(?: drivers?'?)?(?: world)? (?:title|championship)$");
        private static string Racing(string key)
        {
            var m=Winner.Match(key);
            if(m.Success && m.Groups["y"].Captures.Count==1)
            {
                var r=Titles.Value.Get(m.Groups["y"].Value);
                return r==null?null:m.Groups["constructor"].Success?r[3]:r[2];
            }
            m=GrandPrix.Match(key);
            if(m.Success && m.Groups["y"].Captures.Count==1)
            {
                string name=m.Groups["gp"].Value;
                if(name=="britain"||name=="great britain"||name=="uk")name="british";
                else if(name=="italy")name="italian";
                else if(name=="australia")name="australian";
                else if(name=="usa"||name=="us")name="united states";
                else if(name=="belgium")name="belgian";
                else if(name=="spain")name="spanish";
                var r=Races.Value.Get(name+" grand prix"+m.Groups["suffix"].Value+m.Groups["y"].Value);
                return r==null?null:m.Groups["track"].Success?r[5]:m.Groups["team"].Success?r[4]:r[3];
            }
            m=TitlesWon.Match(key);
            if(!m.Success)return null;
            var years=Join(Titles.Value.Person(m.Groups["name"].Value).Select(r=>r[1]));
            return years==""?null:"Through the 2025 season, "+years;
        }
        private static readonly Regex Airport=new Regex(
            @"^(?:(?:what|which|name the) airport (?:uses |has |is |does )?(?:the )?(?:iata |icao |airport )?(?:code )?(?<id>[a-z ]{3,7})(?: (?:refer to|stand for))?|"+
            @"(?:what is |give me |tell me )?(?:the )?(?<code>icao |iata )?(?:airport )?code (?:of|for) (?<name>.+?)|"+
            @"(?<city>(?:what|which) city does|where is) (?<place>.+?) (?:airport(?: located)?|serve)|(?<city>(?:what|which) city does) (?<place>.+?) airport serve)$");
        private static string[] AirportRecord(string place,bool codesOnly=false)
        {
            string k=Canon(place);
            var match=k.Length==3?Airports.Value.Get("iata "+k):k.Length==4?Airports.Value.Get("icao "+k):null;
            if(codesOnly)return match;
            string shortened=AirportSuffix.Replace(place,"");
            return match??Airports.Value.Get(place)??Airports.Value.Get(shortened)??
                (shortened==place?null:AirportRecord(shortened,true));
        }
        private static string Flight(string key)
        {
            var m=Airport.Match(key);
            if(!m.Success)return null;
            if(m.Groups["id"].Success)
            {
                var item=AirportRecord(m.Groups["id"].Value,true);
                return item==null?null:item[2];
            }
            bool city=m.Groups["city"].Success;
            string name=m.Groups[city?"place":"name"].Value;
            // A plain request for a code without any airport context is not enough.
            if(!city && !Regex.IsMatch(key,@"\b(?:iata|icao|airport)\b"))return null;
            var r=AirportRecord(name);
            return r==null?null:city?r[3]:m.Groups["code"].Value=="icao "?r[4]:r[1];
        }
        private static readonly Regex Exoplanet=new Regex(
            @"^(?:(?<what>when|how|in what year|in which year|what year) was (?:the (?:exoplanet|planet) )?(?<planet>.+?) discovered|(?:what|which) (?:host )?star does (?<planet>.+?) orbit|(?:which|what) (?<what>method) was used to discover (?<planet>.+))$");
        private static string Space(string key)
        {
            var m=Exoplanet.Match(key);
            if(!m.Success)return null;
            var r=Planets.Value.Get(m.Groups["planet"].Value);
            string prop=m.Groups["what"].Value;
            return r==null?null:prop==""?r[2]:prop=="how"||prop=="method"?r[4]:r[3];
        }

        private static readonly Regex Multi=new Regex(@"^(?:(?:(?:give|tell|show) me |list |share |name )?(?:(?<n>one|two|three|four|five|[1-5]|a) )?(?:(?:interesting|fun|quick|cool|unusual) )?facts? (?:about|on) |tell me about |what do you know about |explain )(?<topic>.+?)$");
        private static string[] Facts(string topic,out string source)
        {
            source="element";
            var name=Regex.Replace(topic,@"^(?:the )?(?:chemical )?element ","");
            // Short words like "he", "as" and "in" can be symbols, but only
            // interpret them that way if the question explicitly says element.
            string[] r=(name!=topic || name.Length>2)?Element(name):null;
            if(r!=null)return new[]{r[1]+" has the chemical symbol "+r[2]+".","Its atomic number is "+r[3]+".",
                "Its periodic table classification is "+r[4].ToLowerInvariant()+".",
                "At standard conditions, its state is "+r[5].ToLowerInvariant()+"."};
            source="planet";
            // Most free-form subjects aren't planets. Only consult this index
            // for a catalogue designation or for an explicit planetary question.
            r=(Regex.IsMatch(topic,@"\d|\b(?:exo)?planet\b| [b-z]$"))?
                Planets.Value.Get(Regex.Replace(topic,@"^(?:the )?(?:exo)?planet ","")):null;
            if(r!=null)return new[]{r[1]+" orbits "+r[2]+".","Its discovery is listed for "+r[3]+".","The recorded detection method was "+r[4].ToLowerInvariant()+"."};
            source="airport";
            if(topic.EndsWith(" airport",StringComparison.Ordinal) || Regex.IsMatch(topic,@"^airport [a-z]{3,4}$"))
            {
                name=Regex.Replace(topic,@"^airport ","");
                r=AirportRecord(name);
                if(r!=null)
                {
                    var facts=new List<string>{r[2]+" serves "+r[3]+".","Its IATA code is "+r[1]+"."};
                    if(r[4]!="")facts.Add("Its ICAO code is "+r[4]+".");
                    return facts.ToArray();
                }
            }
            source="race";
            var gp=Regex.Match(topic,@"^(?:the )?(\d{4}) (.+) (?:gp|grand prix)$");
            if(gp.Success)
            {
                r=Races.Value.Get(gp.Groups[2].Value+" grand prix"+gp.Groups[1].Value);
                if(r!=null)return new[]{r[3]+" won the "+r[2]+" "+r[1]+".","The winning constructor was "+r[4]+".","The race was held at "+r[5]+"."};
            }
            return null;
        }
        private static string Format(string value)
        {
            return String.IsNullOrWhiteSpace(value)?null:value.TrimEnd('.')+".";
        }
        private static string Exact(string key,out string source)
        {
            source=null;
            if(key.Length>150 || key.IndexOfAny(new[]{'\\','/','@','\r','\n','\t',';'})>=0)return null;
            // Avoid checking the full dictionary for unrelated conversation.
            if(key.Contains("wrote")||key.Contains("author")||key.Contains("written")||key.EndsWith(" by",StringComparison.Ordinal)||
                key.Contains("paint")||key.Contains("writer")||key.Contains("books")||key.Contains("penned")||
                key.Contains("artist")||key.EndsWith(" write",StringComparison.Ordinal)||key.Contains("novels"))
            {
                string result=Work(key,out source);
                if(!string.IsNullOrEmpty(result))return Format(result);
            }
            if(key.Contains("nobel")||key.Contains("prize in economic"))
            {
                source="prize";
                string result=Nobel(key);
                if(!string.IsNullOrEmpty(result))return Format(result);
            }
            if(key.Contains("element")||key.Contains("symbol")||key.Contains("atomic")||key.Contains("protons")||
               key.Contains("electrons")||key.Contains("standard state")||key.Contains("periodic table"))
            {
                var m=Chemical.Match(key);
                if(m.Success){source="element";return Format(Chemistry(m));}
            }
            if(key.Contains("airport")||key.Contains("iata")||key.Contains("icao"))
            {
                source="airport";
                string flight=Flight(key);
                if(!string.IsNullOrEmpty(flight))return Format(flight);
            }
            if(key.Contains("grand prix")||key.Contains("f1")||key.Contains("formula ")||key.Contains(" gp"))
            {
                source="race";
                string winner=Racing(key);
                if(!string.IsNullOrEmpty(winner))return Format(winner);
            }
            if(key.Contains(" discover")||key.EndsWith(" orbit",StringComparison.Ordinal))
            {source="planet";return Format(Space(key));}
            var m2=Multi.Match(key);
            if(!m2.Success)return null;
            var facts=Facts(m2.Groups["topic"].Value,out source);
            if(facts==null)return null;
            int count=m2.Groups["n"].Success?OfflineKnowledge.Count(m2.Groups["n"].Value):Math.Min(3,facts.Length);
            string prefix=count>facts.Length?"I have "+facts.Length+" verified details. ":"";
            return prefix+string.Join(" ",facts.Take(count));
        }

        internal static string InContext(string key,string answer)
        {
            if(!Author.IsMatch(key) || answer.Length>50)return answer;
            string source;
            if(Exact(key,out source)!=answer || source!="book")return answer;
            return "The author is "+answer;
        }

        internal static string Find(string key)
        {
            string ignored;
            return Exact(key,out ignored);
        }
        private static string Credit(string topic)
        {
            switch(topic)
            {
                case "book":return "Project Gutenberg’s catalogue metadata";
                case "art":return "the National Gallery of Art’s collection data";
                case "race":return "F1DB’s race and championship results through 2025";
                case "planet":return "the NASA Exoplanet Archive";
                case "prize":return "Nobel Prize open data through 2025";
                case "element":return "the PubChem periodic table";
                case "airport":return "OurAirports’ airport directory";
                default:return null;
            }
        }

        private static readonly Regex Cite=new Regex(@"^(?:source|sources|what is (?:the |your )?source(?: for (?:that|this))?|where (?:did you get|is) (?:that|this)(?: information)?(?: from)?|how do you know that)$");
        private static readonly Regex Expand=new Regex(@"^(?:tell me more|what else|give me more (?:details|facts)|say that again)$");
        private static readonly Regex Another=new Regex(@"^(?:and(?: what about)?|what about|how about)(?: in)? (?<topic>[\p{L}\d][\p{L}\d '.-]{0,67})$");

        // Resolve the same attribute for a new subject, always using the
        // original, exact question grammar and the same offline collection.
        // A bare "and ..." must never be replayed as a new command.
        private static string Substitute(string question,string source,string term)
        {
            if(source=="prize" || source=="race")
            {
                if(!Regex.IsMatch(term,@"^\d{4}$") || Regex.Matches(question,@"\b\d{4}\b").Count!=1)return null;
                return Regex.Replace(question,@"\b\d{4}\b",term);
            }
            var multi=Multi.Match(question);
            Group target=multi.Success?multi.Groups["topic"]:null;
            if(target==null)
            {
                switch(source)
                {
                    case "element":target=Chemical.Match(question).Groups["e"];break;
                    case "planet":target=Exoplanet.Match(question).Groups["planet"];break;
                    case "airport":
                        var m=Airport.Match(question);
                        target=m.Groups["id"].Success?m.Groups["id"]:m.Groups["place"].Success?m.Groups["place"]:m.Groups["name"];
                        break;
                    case "book":target=Author.Match(question).Groups["title"];break;
                    case "art":target=Artist.Match(question).Groups["title"];break;
                }
            }
            if(target==null || !target.Success)return null;
            if(source=="element" && term.Length<=2 && !Regex.IsMatch(question,@"\belement\b|\batomic number \d+$"))return null;
            return question.Substring(0,target.Index)+term+question.Substring(target.Index+target.Length);
        }

        private static string Continued(string key,ref string question,string source,string last)
        {
            if(Cite.IsMatch(key))
            {
                string credit=Credit(source);
                return credit==null?null:"That came from my offline copy of "+credit+".";
            }
            if(key=="say that again")return last;
            string collection;
            var match=Another.Match(key);
            if(match.Success)
            {
                string replacement=Substitute(question,source,match.Groups["topic"].Value);
                if(replacement==null)return null;
                var result=Exact(replacement,out collection);
                if(result==null || collection!=source)return null;
                question=replacement;
                return result;
            }
            if(!Expand.IsMatch(key))return null;
            var multi=Multi.Match(question);
            if(multi.Success)
            {
                var options=Facts(multi.Groups["topic"].Value,out collection);
                if(options!=null)
                {
                    var original=Exact(question,out collection);
                    string next=string.Join(" ",options.Where(f=>!original.Contains(f) && !last.Contains(f)));
                    return next.Length==0?"That covers the details in my offline reference for this subject.":next;
                }
            }
            if(source=="element")
            {
                var m=Chemical.Match(question);
                if(m.Success)
                {
                    var info=Facts("element "+m.Groups["e"].Value,out collection);
                    if(info!=null)return string.Join(" ",info);
                }
            }
            return null;
        }

        internal static string FollowUp(string key,ConversationMessage[] history)
        {
            if(history==null||history.Length<2||key.Length>150)return null;
            key=OfflineLexicon.Question(key);
            if(!Cite.IsMatch(key)&&!Expand.IsMatch(key)&&!Another.IsMatch(key))return null;
            // Reconstruct at most five local turns. The assistant's earlier
            // reply must match the offline answer at every step. Stop at any
            // private ledger entry, command, changed subject or missing turn.
            string question=null,source=null,answer=null;
            int start=history.Length-2;
            for(;start>=0 && start>=history.Length-10;start-=2)
            {
                var user=history[start];var reply=history[start+1];
                if(user.Role!="user"||reply.Role!="assistant"||!String.IsNullOrEmpty(user.LedgerScope)||
                    !String.IsNullOrEmpty(reply.LedgerScope)||user.Text.Length>190)return null;
                string previous=OfflineLexicon.Question(OfflineKnowledge.Key(IntentRouter.CommandText(user.Text)));
                if(Cite.IsMatch(previous)||Expand.IsMatch(previous)||Another.IsMatch(previous))continue;
                answer=Exact(previous,out source);
                if(answer==null || (answer!=reply.Text && InContext(previous,answer)!=reply.Text))return null;
                question=previous;
                break;
            }
            if(question==null)return null;
            for(int i=start+2;i<history.Length;i+=2)
            {
                string turn=OfflineLexicon.Question(OfflineKnowledge.Key(IntentRouter.CommandText(history[i].Text)));
                answer=Continued(turn,ref question,source,answer);
                if(answer==null||answer!=history[i+1].Text)return null;
            }
            return Continued(key,ref question,source,answer);
        }
    }
}
