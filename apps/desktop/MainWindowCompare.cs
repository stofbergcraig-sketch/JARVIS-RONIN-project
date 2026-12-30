using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private ProductPair recentPair;
        private TopicSearch.Product lastProduct,priorProduct;
        private DateTime lastProductAt;
        private void RememberReference(TopicSearch.Product product)
        {
            if(product==null)return;
            var now=DateTime.UtcNow;
            if(now-lastProductAt>TimeSpan.FromMinutes(20))priorProduct=lastProduct=null;
            if(lastProduct!=product){priorProduct=lastProduct;lastProduct=product;}
            lastProductAt=now;
        }
        private static ProductPair.Entry ReferenceEntry(TopicSearch.Product product)
        {
            return new ProductPair.Entry(product.Name,product.Specification,product.Url,"Checked 19 Dec 2026");
        }
        private bool CompareCommand(string text,string q,CommandSource source)
        {
            if(q.Length>200)return false;
            var active=studio!=null && !studio.IsDisposed && studio.Ready && studio.Plan.Kind=="comparison";
            if(active)
            {
                if(Regex.IsMatch(q,@"^(?:show me |what are |show |see |check )?(?:the )?(?:sources|citations|references|benchmarks)$"))
                {
                    studio.Action("pause");studio.Action("inspect");return true;
                }
                if(Regex.IsMatch(q,@"^(?:(?:what(?:'s| is) )?(?:the )?(?:trade[- ]?offs?|difference|bottom line)|which (?:is|one is|would you choose|one would you choose)(?: better| faster| best)?)$"))
                {
                    studio.Action("pause");ReportLocalReply(studio.Plan.Beats[0].Caption,source);return true;
                }
                var pick=Regex.Match(q,@"^(?:explain|show(?: me)?|compare|what about|highlight|zoom in on|look at) (?:the )?(?<key>[a-z -]{2,32})(?: scores?| numbers?)?$");
                if(pick.Success)
                {
                    var wanted=pick.Groups["key"].Value.Replace("-"," ").Trim();
                    var point=studio.Plan.Inventory.Values.FirstOrDefault(p=>p.Name.Replace("-"," ").Equals(wanted,StringComparison.OrdinalIgnoreCase));
                    if(point!=null)
                    {
                        int index=Array.FindIndex(studio.Plan.Beats,b=>b.Selection==point.Id);
                        if(index>0)studio.Timeline.Seek(index,0,false);
                        else studio.Action("pause");
                        ReportLocalReply(point.Purpose,source);return true;
                    }
                }
            }
            var phrase=Regex.Replace(q,@"^(?:please )?(?:(?:could|can|would|will) you (?:please )?)?","");
            ProductPair pair=null;
            if(Regex.IsMatch(phrase,@"^(?:compare|show me|put) (?:the|these|those)(?: last)? (?:two |2 )?(?:products|references|boards|bearings)(?: side by side)?$"))
            {
                if(core.HasComparisonAttachment)return false;
                if(active && recentPair!=null)pair=recentPair;
                else if(priorProduct!=null && DateTime.UtcNow-lastProductAt<TimeSpan.FromMinutes(20))
                {
                    pair=ProductPair.Lookup(priorProduct.Name.ToLowerInvariant(),lastProduct.Name.ToLowerInvariant()) ??
                        new ProductPair(ReferenceEntry(priorProduct),ReferenceEntry(lastProduct),"Recent references",
                            "These are the last two product cards. They have different specifications, so there is no common benchmark.");
                }
                else if(recentPair!=null && studio!=null && !studio.IsDisposed)pair=recentPair;
                if(pair==null)
                {
                    ReportLocalReply("Which two products? Try “Compare the Raspberry Pi 4 and Pi 5” or name two SKF bearings.",source);
                    return true;
                }
            }
            else
            {
                var m=Regex.Match(phrase,@"^(?:compare|show(?: off| me)?|put|(?:show me |give me )?a comparison (?:of|between)|what(?:'s| is) the difference between) (?<left>.+?) (?:and|vs\.?|versus|with|against|to) (?<right>.+?)(?: side by side)?(?<web> online| using public sources)?$");
                if(!m.Success)return false;
                string a=m.Groups["left"].Value,b=m.Groups["right"].Value;
                pair=ProductPair.Lookup(a,b);
                if(pair==null)
                {
                    if(!phrase.StartsWith("compare "))return false;
                    if(m.Groups["web"].Success && (!VisualRequest.PublicSubject(a)||!VisualRequest.PublicSubject(b)))
                    {ReportLocalReply("Keep private information local. I can compare attached files here.",source);return true;}
                    if(core.HasComparisonAttachment || !VisualRequest.PublicSubject(a)||!VisualRequest.PublicSubject(b))return false;
                    if(m.Groups["web"].Success)
                    {
                        ComparePublic(a,b,text,source);return true;
                    }
                    if(!Regex.IsMatch(a+" "+b,@"\b(?:pi|raspberry|skf|bearing|ipad|iphone|macbook|intel|nvidia|geforce|rtx|amd|ryzen|laptop|pixel|samsung|radeon|processor|products?)\b"))
                        return false;
                    ReportLocalReply("I don't have matching benchmark data. Say “Compare "+a+" and "+b+" online” for two public references.",source);
                    return true;
                }
            }
            Append("You",text,ink);
            ++studioGeneration;
            ShowPair(pair,source);
            return true;
        }
        private void ShowPair(ProductPair pair,CommandSource source)
        {
            var plan=pair.Show();
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Studio · cited comparison"));
            ShowStudio(plan,source);
            if(studio!=null && !studio.IsDisposed && studio.Plan==plan)
            {
                recentPair=pair;
                Append(HermesTheme.AssistantName,pair.Note,ink);
            }
        }
        private static async Task<ProductPair.Entry> PublicEntry(string subject,CancellationToken token)
        {
            // Never pair a plausible-looking search result with a different product.
            var results=await new TopicSearch{Topic=subject}.Read(token);
            var page=results.FirstOrDefault(p=>p.Article && p.title.Length<=68 &&
                String.Equals(p.title,subject,StringComparison.OrdinalIgnoreCase) && TopicSearch.ReadOnlyLink(p.Link)!=null);
            if(page==null)throw new InvalidDataException();
            string text=TopicSearch.CleanSnippet(page.extract,224);
            if(text.Length==0)throw new InvalidDataException();
            if(text.EndsWith("…",StringComparison.Ordinal))
            {
                int sentence=text.LastIndexOf(". ",StringComparison.Ordinal);
                int word=text.LastIndexOf(' ');
                if(sentence>64)text=text.Substring(0,sentence+1);
                else if(word>30)text=text.Substring(0,word).TrimEnd(',',':')+"…";
            }
            return new ProductPair.Entry(page.title,text,page.Link,"Wikipedia · "+page.CheckedUtc.ToString("d MMM yyyy HH:mm 'UTC'",CultureInfo.InvariantCulture));
        }
        private async void ComparePublic(string left,string right,string text,CommandSource source)
        {
            if(!VisualRequest.PublicSubject(left)||!VisualRequest.PublicSubject(right))return;
            EndResearch();
            Append("You",text,ink);
            var generation=++studioGeneration;
            if(studio!=null && !studio.IsDisposed)studio.Action("pause");
            ShowState("Looking up both references on Wikipedia…");
            using(var work=new CancellationTokenSource(TimeSpan.FromSeconds(19)))
            {
                topicWork=work;
                try
                {
                    var a=await PublicEntry(left,work.Token);
                    await Task.Delay(400,work.Token);
                    var b=await PublicEntry(right,work.Token);
                    if(closing || IsDisposed || generation!=studioGeneration || topicWork!=work || work.IsCancellationRequested)return;
                    if(a.Url==b.Url)throw new InvalidDataException();
                    ShowPair(new ProductPair(a,b,"Public references",
                        "I've put both descriptions side by side. I can't verify a common performance test for these two."),source);
                }
                catch(Exception ex)
                {
                    if(!SearchFailure(ex))throw;
                    if(!closing && !IsDisposed && generation==studioGeneration && topicWork==work)
                        ReportLocalReply("I couldn't verify both titles. Try the exact product names, or compare two local spec sheets.",source);
                }
                finally
                {
                    if(topicWork==work)topicWork=null;
                    if(!closing && !IsDisposed)UpdateActions();
                }
            }
        }
    }
}
