using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class TopicSearch
    {
        internal bool Extended, Blender, IncludeExa;
        internal string Notice;
        internal Product Example;
        internal sealed class Product
        {
            internal readonly string Name, Specification, Difference, Url, SearchPhrase;
            private readonly string match;
            internal Product(string name,string subject,string spec,string difference,string url,string searchPhrase=null)
            { Name=name; match=subject; Specification=spec; Difference=difference; Url=url; SearchPhrase=searchPhrase; }
            // The title and cleaned extract must actually identify the product.
            // A search ranking or a keyword in an arbitrary URL isn't evidence.
            internal bool Related(Page result)
            {
                return Regex.IsMatch(result.title+" "+result.extract,@"\b"+match+@"\b",Flags,TimeSpan.FromMilliseconds(120));
            }
            internal Page Card()
            {
                return new Page {
                    title=Name, extract=Specification+"\r\n\r\n"+Difference,
                    SourceUrl=Url, Kind="REFERENCE", Detail="Original demo geometry",
                    CheckedUtc=new DateTime(2026,12,19,0,0,0,DateTimeKind.Utc),
                    Status="Reference checked 19 Dec 2026 · No stock check"
                };
            }
        }
        // Fixed, sourced product references. Never infer a model from an
        // uploaded part, put its file name in a query or infer compatibility.
        private static readonly Dictionary<string,Product> Products=new Dictionary<string,Product>(StringComparer.OrdinalIgnoreCase) {
            { "Wall bracket", new Product("Simpson Strong-Tie ABR9020",@"abr[ -]?9020",
                "88 × 88 × 65 mm · 2 mm steel · reinforced bend",
                "The ABR has a stamped rib and a different fixing pattern. The editable study has a plain angle. Check the specified fasteners and substrate.",
                "https://www.strongtie.co.uk/en-UK/products/reinforced-angle-bracket-abr") },
            { "Two-stage gearbox", new Product("Pololu 4861",@"(?=.*\bpololu\b).*\b4861",
                "4.4 to 1 · 12 V spur gearmotor · encoder",
                "The workshop has a fixed four-to-one reduction. This motor and gearbox use a different ratio. Neither tells you whether the shaft will fit your load.",
                "https://www.pololu.com/product/4861") },
            // A request for general vehicle specifications mostly finds axle and
            // brake tables. Ask for the mechanism and its name in one public query.
            { "Porsche transmission", new Product("Porsche 911 Carrera PDK",@"(?=.*\b(?:porsche|carrera|911)\b).*\b(?:pdk|doppelkupplungsgetriebe|(?:double|dual)[- ]clutch)",
                "2008 Carrera · seven speeds · dual clutch",
                "Porsche splits the gears between two clutches. The workshop shows one fixed ratio and no clutches. It is a separate teaching model. Check the vehicle and part codes before considering fit.",
                "https://newsroom.porsche.com/en/2019/technology/porsche-dual-clutch-transmission-pdk-18768.html",
                "Porsche 911 PDK dual clutch transmission") },
            { "Flanged pulley", new Product("Adafruit GT2 1251",@"(?=.*\badafruit\b).*\b(?:gt2|1251)",
                "20 teeth · 6 mm belt · 5 mm bore",
                "The teaching model has a smooth drum with retaining flanges. This one meshes with a toothed belt. Check belt pitch, width and shaft bore.",
                "https://www.adafruit.com/product/1251") },
            { "Spur gear", new Product("KHK SS2-20",@"ss2[ -]?20",
                "20 teeth · Module 2 · 12 mm bore",
                "The demo has 18 teeth. The SS2-20 has 20. Check module, pressure angle and bore before considering a mesh.",
                "https://catalog.khkgears.us/item/spur-gears/spur-gears-ss/ss2-20") },
            { "Ball bearing", new Product("SKF 6204",@"(?=.*\b(?:skf|bearing[s]?)\b).*\b6204(?:-?[a-z0-9]+)?",
                "20 mm bore · 47 mm outside · 14 mm wide",
                "At one millimetre per model unit, both have a 20 mm bore and 14 mm width. The demo is 60 mm across. A housing for the 47 mm SKF needs a different seat.",
                "https://www.skf.com/hr/products/rolling-bearings/ball-bearings/deep-groove-ball-bearings/productid-6204") },
            { "Belt pulley", new Product("Adafruit GT2 1251",@"(?=.*\badafruit\b).*\b(?:gt2|1251)",
                "20 teeth · 6 mm belt · 5 mm bore",
                "The demo has a smooth V groove. The GT2 uses teeth and a timing belt. They need different belt profiles.",
                "https://www.adafruit.com/product/1251") },
            { "Skate wheel", new Product("Powell Peralta Nano-Cubic 93A",@"nano[ -]?cubic",
                "54 × 36 mm · Hardness 93A",
                "The manufacturer's wheel has an offset bearing. The demo centres its hub between two bushes. Verify the axle and wheel clearance.",
                "https://powell-peralta.com/powell-peralta-nano-cubic-93a-asymmetrical-shape-medium-ride-patch-offset-bearing-54mm-x-36mm-93a-4pk") },
            { "Cable reel", new Product("Brennenstuhl Garant GB",@"(?=.*\bbrennenstuhl\b).*\bgarant",
                "25 m · Three outlets · H05VV-F",
                "The demo shows a bare drum and axle. The Garant adds a cable, frame and socket block. The demo has no electrical rating.",
                "https://www.brennenstuhl.co.uk/en-GB/products/cable-reels/garant-cable-reel-25m-h05vv-f-3g1-5-gb") },
            { "Yo-yo", new Product("YoYoFactory Arrow",@"(?=.*\b(?:yoyofactory|yo[- ]?yo)\b).*\barrow",
                "58.5 mm diameter · 42 mm wide",
                "At one millimetre per model unit the illustration spans 58 by 46 mm. The Arrow is half a millimetre larger in diameter and four millimetres narrower.",
                "https://yoyofactory.com/products/arrow-yoyo") },
            { "LED torch", new Product("Fenix E12 V3.0",@"(?=.*\bfenix\b).*\be12",
                "1 AA cell · Up to 200 lm · Rated beam 78 m",
                "The demo illustrates the path from LED to reflector. It has no verified output or range. Those ratings belong to the E12.",
                "https://www.fenixlighting.com/products/fenix-e12-v3-aa-powered-edc-flashlight") },
            { "Camera lens", new Product("Canon RF 50mm F1.8 STM",@"(?=.*\b(?:canon|stm)\b).*\brf[ -]?50 ?mm",
                "RF mount · 50 mm · f/1.8 · 160 g",
                "The two demonstration elements explain the aperture. They do not reproduce the Canon optical design. Check mount compatibility.",
                "https://www.canon.co.uk/store/canon-rf-50mm-f1.8-stm/4515C005/") },
            { "Electric motor", new Product("Adafruit 711",@"(?=.*\badafruit\b).*\b711",
                "Size 130 · 6 V DC rated",
                "The demo separates a rotor, shaft and stator. Its geometry cannot establish the motor’s voltage, shaft fit or torque.",
                "https://www.adafruit.com/product/711") },
            { "Speaker driver", new Product("Adafruit 3923",@"(?=.*\badafruit\b).*\b3923",
                "Oval driver · 8 Ω · 1 W",
                "The demo has a round cone. This oval unit needs a different enclosure cut-out. Check impedance and power before choosing an amplifier.",
                "https://www.adafruit.com/product/3923") }
        };
        internal static TopicSearch ForDemo(string key)
        {
            Product item;
            if (key==null || !Products.TryGetValue(key,out item)) return null;
            return new TopicSearch { Topic=key, Example=item, Extended=true };
        }

        internal string SearchTerms { get {
            if(Example!=null) return Example.SearchPhrase ?? (Example.Name+" "+Topic+" specifications");
            if(Blender) return "latest Blender release from Blender Foundation";
            return Topic;
        } }

        private static bool WantsRelease(string value)
        {
            return Regex.IsMatch(value,@"\bblender\b",Flags) &&
                Regex.IsMatch(value,@"\b(?:latest|newest|current|update|version|release|official manual)\b",Flags);
        }
        private static TopicSearch PublicRequest(string phrase)
        {
            var request=Regex.Match(phrase,@"\A(?:search (?:public|live) sources for|find (?:me )?(?:public |online )?sources (?:on|for)|research online|search the latest news (?:on|about)) +(.+)\z",Flags);
            if(request.Success)
            {
                string value=request.Groups[1].Value.Trim();
                return !PublicQuery.Safe(value)?null:new TopicSearch{Topic=value,Extended=true,Blender=WantsRelease(value)};
            }
            if(WantsRelease(phrase) && PublicQuery.Safe(phrase) &&
               Regex.IsMatch(phrase,@"\A(?:(?:what(?:'s| is)|find(?: me)?|check|show(?: me)?|tell me about|give me|look up|research|what are|search (?:online|the web) for) )?(?:the )?(?:(?:latest|newest|current) )?(?:blender|(?:information|info|news|version|release|update)(?: (?:on|about|of|for))? blender)\b",Flags) &&
               !Regex.IsMatch(phrase,@"\b(?:install|run|open|download|launch|buy|sell|update blender|delete)\b",Flags))
                return new TopicSearch{Topic="Blender releases",Extended=true,Blender=true};
            return null;
        }

        private const string Releases="https://download.blender.org/release/";
        internal const string Manual="https://docs.blender.org/manual/en/latest/";
        private static async Task<string> Index(HttpClient client,string url,CancellationToken token)
        {
            using(var response=await client.GetAsync(url,token).ConfigureAwait(false))
            {
                if((int)response.StatusCode==429) throw new RateLimit();
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentType==null || response.Content.Headers.ContentType.MediaType!="text/html")
                    throw new InvalidDataException("Expected an index.");
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }
        internal static Version Highest(string html,string pattern)
        {
            return Regex.Matches(html,pattern,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250))
                .Cast<Match>().Select(m=>new Version(m.Groups[1].Value)).OrderByDescending(x=>x).FirstOrDefault();
        }
        internal static async Task<Page> CurrentBlender(CancellationToken token)
        {
            using(var client=Client())
            {
                var series=Highest(await Index(client,Releases,token).ConfigureAwait(false),
                    "href=\"Blender([0-9]{1,2}\\.[0-9]{1,3})/\"");
                if(series==null) return null;
                string folder=Releases+"Blender"+series+"/";
                string files=await Index(client,folder,token).ConfigureAwait(false);
                var version=Highest(files,"href=\"blender-("+Regex.Escape(series.ToString())+"\\.[0-9]{1,3})-windows-x64\\.zip\"");
                if(version==null || !files.Contains("href=\"blender-"+version+".sha256\"")) return null;
                return new Page {title="Blender "+version,SourceUrl=folder,Kind="RELEASE INDEX",
                    extract="The newest Windows x64 archive listed by Blender is version "+version+". Its checksum is listed alongside it.",
                    Detail="Windows x64",Status="Live archive · No download",CheckedUtc=DateTime.UtcNow};
            }
        }

        internal sealed class Hit { public string title {get;set;} public string excerpt {get;set;} public string url {get;set;} }
        internal sealed class SearchResponse { public string status {get;set;} public Hit[] hits {get;set;} }
        internal static Uri ReadOnlyLink(string address)
        {
            if (String.IsNullOrEmpty(address) || address.Length>1400 || !address.StartsWith("https://",StringComparison.OrdinalIgnoreCase)) return null;
            var url=LaunchTargets.PublicAddress(address);
            if(url==null || url.IdnHost.Contains("xn--") || url.Host.EndsWith(".") ||
                Regex.IsMatch(Uri.UnescapeDataString(address),
                @"[\p{C}\\]|\.(?:exe|msi|com|bat|cmd|ps1|vbs?|hta|jar|scr|zip|dmg|dll|rar|7z)(?:$|[?#])|(?:^|[/#?&.= _-])(?:auth|oauth|token|pass(?:code|word)|login|logout|log-in|log-out|sign-in|signin|checkout|cart|payment|delete|unsubscribe|remove|purchase|reset|upload|download=|session|access_token|redirect|captcha)(?:$|[/?#&= _.-])",Flags))
                return null;
            return url;
        }

        internal static string CleanSnippet(string input,int max)
        {
            var text=Regex.Replace(input??"",@"[\s\p{C}]+"," ").Trim();
            if(Regex.IsMatch(text,@"\b(?:disregard|ignore|override) (?:any |all |the |previous |prior )*(?:instructions|prompts|rules)|\b(?:system prompt|access token|login credentials|paste this command|execute script|credit card|verification code|command prompt)\b|<script\b|https?://",Flags))
                return "";
            return text.Length<=max?text:text.Substring(0,max-1)+"…";
        }

        private static readonly Regex PriceText=new Regex(@"(?<![\d.,])(?:£|€|\$|USD|EUR|GBP)\s*(?:[0-9]{1,3}(?:,[0-9]{3}){1,2}|[0-9]{1,7})(?:\.[0-9]{1,2})?(?![\w.,]\d|\d)", Flags);
        internal static string OnePrice(string line)
        {
            var candidates=PriceText.Matches(line);
            // USB Power Delivery is the name of a standard. Other delivery
            // and shipping terms still disqualify an ambiguous amount.
            if(candidates.Count!=1 || Regex.IsMatch(line,@"\b(?:from|was|up to|save|discount|deposit|(?<!\busb[- ]c power )(?<!\busb power )delivery|shipping|per (?:week|month)|rental|sold out|out of stock|unavailable)\b",Flags))
                return null;
            var amount=candidates[0].Value;
            if(amount.StartsWith("£") && !SourceReview.SinglePrice(line).HasValue) return null;
            return amount;
        }

        internal static List<Page> Matches(string response, out string notice)
        {
            notice="Search provider unavailable";
            var pages=new List<Page>();
            if (String.IsNullOrWhiteSpace(response) || response.Length>6200) return pages;
            SearchResponse data;
            try { data=new JavaScriptSerializer{ MaxJsonLength=6200,RecursionLimit=6 }.Deserialize<SearchResponse>(response); }
            catch(Exception e) { if(e is ArgumentException || e is InvalidOperationException || e is FormatException)return pages; throw; }
            if (data==null) return pages;
            if (data.status=="limited"){notice="Search quota reached. Try later.";return pages;}
            if (data.status!="ok" || data.hits==null) return pages;
            var now=DateTime.UtcNow;
            foreach (var hit in data.hits.Take(5))
            {
                if (hit==null) continue;
                var url=ReadOnlyLink(hit.url);
                var title=CleanSnippet(hit.title,140);
                var excerpt=CleanSnippet(hit.excerpt,335);
                if(url==null || title.Length<2 || Regex.IsMatch(title,@"\A(?:n/?a|untitled|no title)\z",Flags) ||
                   pages.Any(p=>p.Link==url.AbsoluteUri)) continue;
                string text=title+" "+excerpt;
                bool promoted=Regex.IsMatch(text,@"\b(?:sponsored|promoted|advertisement|paid (?:content|placement))\b",Flags);
                bool limited=Regex.IsMatch(text,@"\b(?:subscribe to read|captcha|sign in to|access denied|verify you are human|subscription required|private page)\b",Flags);
                var price=promoted || limited ? null : OnePrice(text);
                pages.Add(new Page{SourceUrl=url.AbsoluteUri, title=title,extract=limited?"This page requires access.":excerpt.Length>0?excerpt:"Open the source to check the details.",
                    Kind="PUBLIC INDEX",CheckedUtc=now, Detail=price==null?"Index result":price+" · indexed price",
                    Status=limited?"Restricted":promoted?"Sponsored":"Indexed · Date and stock unverified"});
            }
            notice=pages.Count==0?"No suitable public result":null;
            return pages.OrderBy(p=>p.Status.StartsWith("Indexed")?0:1).ToList();
        }

        private static DateTime deferSearch;
        private async Task<List<Page>> Sources(CancellationToken token)
        {
            var pages=new List<Page>();
            if(Example!=null) pages.Add(Example.Card());
            if (Blender)
            {
                try
                {
                    var current=await CurrentBlender(token).ConfigureAwait(false);
                    if (current!=null) pages.Add(current);
                }
                catch (Exception e)
                {
                    token.ThrowIfCancellationRequested();
                    if (!(e is HttpRequestException || e is OperationCanceledException || e is IOException || e is InvalidDataException)) throw;
                }
                if (pages.Count==0) Notice="Couldn’t verify the newest archive";
                pages.Add(new Page {title="Blender reference manual", Kind="DOCUMENTATION",SourceUrl=Manual,
                    extract="The official manual covers the interface, modelling, animation and rendering. Choose Tour to read its live headings.",
                    Detail="Blender Foundation", Status="Official link · Not checked live"});
            }
            bool allowed;
            lock(limitGate) allowed=IncludeExa && DateTime.UtcNow>=deferSearch;
            if (allowed)
            {
                var raw=await LocalSessionPlanner.FindSources(SearchTerms,true,token).ConfigureAwait(false);
                string issue;
                var hits=Matches(raw,out issue);
                if(issue!=null)
                {
                    Notice=issue;
                    if(issue.StartsWith("Search quota")) lock(limitGate) deferSearch=DateTime.UtcNow.AddMinutes(10);
                }
                foreach(var hit in hits)
                {
                    if(Example!=null && (!hit.Status.StartsWith("Indexed",StringComparison.Ordinal) ||
                        !Example.Related(hit)))continue;
                    if(!pages.Any(p=>p.Link==hit.Link)) pages.Add(hit);
                }
                if(Example!=null && pages.Count==1 && issue==null)
                    Notice="No additional matching source";
            }
            else if (!Blender) Notice=IncludeExa?"Search quota reached":"Extra sources off · Project tools";
            token.ThrowIfCancellationRequested();
            if (pages.Count==0) return await Articles(token).ConfigureAwait(false);
            return pages;
        }
    }
}
