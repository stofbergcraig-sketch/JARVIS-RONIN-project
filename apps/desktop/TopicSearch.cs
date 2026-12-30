using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Hermes.Core;

namespace Hermes.Desktop
{
    // Only explicit online research requests can send a query. Page text never enters command dispatch.
    internal sealed partial class TopicSearch
    {
        internal string Topic;
        internal bool Browser, Present;
        private const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private static readonly Regex Request=new Regex(
            @"\A(?:(?<web>google|search (?:on )?(?:the )?(?:web|internet|google|online)(?: for)?)|"+
            @"(?:do (?:some )?(?:online )?research (?:on|about)|research(?: (?:the topic of|on))?|look up|"+
            @"show off what you know about|show off (?:your )?(?:online )?research(?: skills| abilities)?[,:.]? (?:on|about|with|for|into)|show off (?:a |the )?topic (?:of|on|about))) +(?<q>.+)\z",Flags);

        internal static TopicSearch Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength ||
                Regex.IsMatch(text,@"[\p{C}]")) return null;
            var phrase=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd(' ','.','?','!'));
            var publicRequest=PublicRequest(phrase);
            if (publicRequest!=null) return publicRequest;
            var m=Request.Match(phrase);
            if (!m.Success) return null;
            var topic=m.Groups["q"].Value.Trim();
            if (!PublicQuery.Safe(topic)) return null;
            if (!m.Groups["web"].Success && topic.Equals("aluminum",StringComparison.OrdinalIgnoreCase)) topic="aluminium";
            if (!m.Groups["web"].Success && WantsRelease(topic)) return new TopicSearch { Topic=topic, Extended=true, Blender=true };
            return new TopicSearch { Topic=topic, Browser=m.Groups["web"].Success, Present=phrase.StartsWith("show off ",StringComparison.OrdinalIgnoreCase) };
        }

        internal string WebUrl { get { return "https://www.google.com/search?q="+Uri.EscapeDataString(SearchTerms); } }

        internal sealed class Page
        {
            public string title {get;set;} public string extract {get;set;} public string pageimage {get;set;}
            public int index {get;set;}
            public Thumb thumbnail {get;set;}
            internal string SourceUrl, Kind, Detail, Status;
            internal DateTime CheckedUtc;
            internal bool Article { get { return String.IsNullOrEmpty(SourceUrl); } }
            public string Link { get { return SourceUrl ?? "https://en.wikipedia.org/wiki/"+Uri.EscapeDataString(title.Replace(' ','_')); } }
            public string Credit { get { return "https://en.wikipedia.org/wiki/File:"+Uri.EscapeDataString(pageimage.Replace(' ','_')); } }
        }
        internal sealed class Thumb { public string source {get;set;} public int width {get;set;} public int height {get;set;} }
        internal sealed class Batch { public Page[] pages {get;set;} }
        internal sealed class Response { public Batch query {get;set;} }

        internal static bool SafeThumbnail(Page page)
        {
            Uri uri;
            var thumb=page.thumbnail;
            return thumb!=null && thumb.width>0 && thumb.height>0 && thumb.width<=2048 && thumb.height<=2048 &&
                !String.IsNullOrWhiteSpace(page.pageimage) && Uri.TryCreate(thumb.source,UriKind.Absolute,out uri)
                && uri.Scheme=="https" && uri.IsDefaultPort && (uri.Host=="upload.wikimedia.org" || uri.Host=="thumb.wikimedia.org") && uri.UserInfo==""
                && uri.AbsolutePath.StartsWith("/wikipedia/commons/",StringComparison.Ordinal)
                && Regex.IsMatch(uri.AbsolutePath,@"\.(?:jpe?g|png)$",Flags);
        }

        internal static string Summary(string text)
        {
            string s=Regex.Replace(text??"",@"[\s\p{C}]+"," ").Trim();
            if(s.Length<=340) return s;
            int end=s.LastIndexOf(". ",338,StringComparison.Ordinal);
            return end>45 ? s.Substring(0,end+1) : s.Substring(0,Math.Max(1,s.LastIndexOf(' ',336)))+"…";
        }

        internal static List<Page> Decode(string json)
        {
            var data=new JavaScriptSerializer{MaxJsonLength=131072,RecursionLimit=14}.Deserialize<Response>(json);
            if (data==null || data.query==null || data.query.pages==null) return new List<Page>();
            var list=data.query.pages.Where(p=>p!=null && !String.IsNullOrWhiteSpace(p.title) &&
                p.title.Length<=160 && !String.IsNullOrWhiteSpace(p.extract)).OrderBy(p=>p.index).Take(5).ToList();
            foreach(var page in list) { page.extract=Summary(page.extract); page.CheckedUtc=DateTime.UtcNow; }
            return list;
        }

        private static HttpClient Client()
        {
            var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false, UseCookies=false,UseDefaultCredentials=false})
                { MaxResponseContentBufferSize=2097152,Timeout=TimeSpan.FromSeconds(9) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("RoninDesktop/0.61.3 (Windows; interactive topic research)");
            return client;
        }

        internal sealed class RateLimit : IOException {}
        private static DateTime retryAfter;
        private static readonly object limitGate=new object();
        internal async Task<List<Page>> Read(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Extended) return await Sources(token).ConfigureAwait(false);
            return await Articles(token).ConfigureAwait(false);
        }

        private async Task<List<Page>> Articles(CancellationToken token)
        {
            lock(limitGate) if(DateTime.UtcNow<retryAfter) throw new RateLimit();
            string url="https://en.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&generator=search&gsrsearch="+
                Uri.EscapeDataString(Topic)+"&gsrlimit=5&prop=extracts%7Cpageimages&exintro=1&explaintext=1&exlimit=5&exchars=600&piprop=thumbnail%7Cname&pithumbsize="+(Present?"960":"500")+"&pilimit=5";
            using(var client=Client())
            using(var response=await client.GetAsync(url,token).ConfigureAwait(false))
            {
                if((int)response.StatusCode==429)
                {
                    var delay=response.Headers.RetryAfter;
                    lock(limitGate) retryAfter=delay!=null && delay.Date.HasValue ? delay.Date.Value.UtcDateTime :
                        DateTime.UtcNow.Add(delay!=null && delay.Delta.HasValue ? delay.Delta.Value : TimeSpan.FromMinutes(1));
                    throw new RateLimit();
                }
                response.EnsureSuccessStatusCode();
                return Decode(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }

        internal static async Task<Bitmap> Picture(Page page,CancellationToken token)
        {
            if(!SafeThumbnail(page)) return null;
            using(var client=Client())
            using(var response=await client.GetAsync(page.thumbnail.source,token).ConfigureAwait(false))
            {
                if(!response.IsSuccessStatusCode) return null;
                var type=response.Content.Headers.ContentType;
                if(type==null || (type.MediaType!="image/jpeg" && type.MediaType!="image/png")) return null;
                using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var image=Image.FromStream(stream,false,false))
                {
                    if(image.Width>2048 || image.Height>2048) return null;
                    token.ThrowIfCancellationRequested();
                    return new Bitmap(image);
                }
            }
        }
    }
}
