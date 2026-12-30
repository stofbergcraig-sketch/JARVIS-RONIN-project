using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;

namespace Hermes.Core
{
    internal sealed class InstalledBrain
    {
        internal string Name, Digest;
        internal bool Vision, Tools, Completion;
        internal long Size, ResidentBytes, VideoBytes;
        internal int MaxContext, ActiveContext;
        internal bool Warm { get { return ResidentBytes > 0; } }
        internal InstalledBrain Copy() { return (InstalledBrain)MemberwiseClone(); }
    }

    // The list and ps responses are live. Only cache descriptors for an exact
    // local content digest. Never persist a Modelfile, template or system prompt.
    internal sealed class LocalCatalogue : ConversationProtocol
    {
        private static readonly string[] Approved = {
            GemmaConversationProvider.FastModel, GemmaConversationProvider.Model, GemmaConversationProvider.SmallModel
        };
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, InstalledBrain> Profiles = new Dictionary<string, InstalledBrain>();
        private readonly IProviderTransport transport;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 20 };
        internal Action<string,long> Measured { get; set; }
        internal LocalCatalogue(IProviderTransport transport) { this.transport = transport; }

        internal List<InstalledBrain> Inspect(CancellationToken caller, bool allowStart)
        {
            using (var budget=CancellationTokenSource.CreateLinkedTokenSource(caller))
            {
                budget.CancelAfter(allowStart ? 20000 : 5500);
                try
                {
                    var token=budget.Token;
                    var tags=ListInstalled(token, allowStart);
                    var group=tags.GroupBy(NameOf,StringComparer.OrdinalIgnoreCase);
                    var local=new List<InstalledBrain>();
                    foreach(var set in group)
                    {
                        if (!Approved.Contains(set.Key) || set.Count()!=1) continue;
                        var item=set.First();
                        if (Remote(item)) continue;
                        var name=set.Key;
                        var digest=Value(item,"digest") as string;
                        long bytes=Number(item,"size");
                        if (bytes<1 || digest==null || digest.Length!=64 || !digest.All(Uri.IsHexDigit)) continue;
                        InstalledBrain brain=null;
                        bool actual = transport is ProviderHttpTransport;
                        if (actual) lock (Gate) Profiles.TryGetValue(name,out brain);
                        if (brain==null || brain.Digest!=digest)
                        {
                            var show=Request("show",json.Serialize(new {model=name,verbose=false}),token);
                            if (Remote(show) || !(Value(show,"capabilities") is object[])) continue;
                            var capabilities=(object[])Value(show,"capabilities");
                            var info=Value(show,"model_info") as IDictionary<string,object>;
                            string architecture=info==null ? null : Value(info,"general.architecture") as string;
                            long limit=String.IsNullOrEmpty(architecture) ? 0 : Number(info,architecture+".context_length");
                            if (limit<1024 || limit>16777216 || !capabilities.Contains("completion")) continue;
                            brain=new InstalledBrain {Name=name, Digest=digest, Size=bytes, MaxContext=(int)limit,
                                Vision=capabilities.Contains("vision"), Tools=capabilities.Contains("tools"),Completion=true };
                            if (actual) lock (Gate) Profiles[name]=brain;
                        }
                        local.Add(brain.Copy());
                    }
                    foreach(var item in Entries(Request("ps",null,token)))
                    {
                        var name=NameOf(item);
                        if (Remote(item)) { local.RemoveAll(b=>b.Name==name); continue; }
                        var brain=local.FirstOrDefault(b=>b.Name==name && b.Digest==Value(item,"digest") as string);
                        if (brain==null) continue;
                        brain.ResidentBytes=Number(item,"size");
                        brain.VideoBytes=Number(item,"size_vram");
                        brain.ActiveContext=(int)Math.Min(brain.MaxContext,Number(item,"context_length"));
                    }
                    return local;
                }
                catch (Exception ex)
                {
                    caller.ThrowIfCancellationRequested();
                    if (budget.IsCancellationRequested)
                        throw new ProviderException(ProviderFailure.Timeout,"The local model check took too long. Windows commands still work.");
                    // WebException inherits InvalidOperationException. Preserve
                    // transport failures for the caller's connection backoff.
                    if (ex is WebException) throw;
                    if (ex is InvalidOperationException || ex is ArgumentException) throw Invalid();
                    throw;
                }
            }
        }

        private IDictionary<string,object>[] ListInstalled(CancellationToken token,bool allowStart)
        {
            try { return Entries(Request("tags",null,token)); }
            catch(WebException ex)
            {
                token.ThrowIfCancellationRequested();
                if (!allowStart || ex.Status!=WebExceptionStatus.ConnectFailure || !(transport is ProviderHttpTransport)
                    || !Hermes.Platform.LocalChatHost.EnsureStarted(token)) throw;
                for(int attempt=0;;attempt++)
                {
                    if (token.WaitHandle.WaitOne(200)) token.ThrowIfCancellationRequested();
                    try { return Entries(Request("tags",null,token)); }
                    catch(WebException waiting)
                    {
                        if (attempt>=6 || waiting.Status!=WebExceptionStatus.ConnectFailure) throw;
                    }
                }
            }
        }

        private static IDictionary<string,object>[] Entries(IDictionary<string,object> result)
        {
            var items=Value(result,"models") as object[];
            if (items==null || items.Length>2048) throw Invalid();
            return items.OfType<IDictionary<string,object>>().ToArray();
        }
        private static string NameOf(IDictionary<string,object> item)
        {
            return Value(item,"model") as string ?? Value(item,"name") as string ?? "";
        }
        private static bool Remote(IDictionary<string,object> item)
        {
            return HasValue(item,"remote_host") || HasValue(item,"remote_model");
        }
        private static long Number(IDictionary<string,object> item,string key)
        {
            var value=Value(item,key);
            return value is long || value is int ? Math.Max(0L,Convert.ToInt64(value)) : 0L;
        }

        private IDictionary<string,object> Request(string endpoint,string body,CancellationToken token)
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            try { return transport.Exchange(new Uri("http://127.0.0.1:11434/api/"+endpoint),body,null,stream=>{
                using(var reader=CreateReader(stream))
                {
                    var buffer=new System.Text.StringBuilder();
                    int left=1048576;
                    string line;
                    while ((line=ReadLine(reader,ref left,1048576,token))!=null) buffer.AppendLine(line);
                    return Decode(json,buffer.ToString());
                }
            },token); }
            finally { if(Measured!=null) Measured(endpoint,clock.ElapsedMilliseconds); }
        }
    }
}
