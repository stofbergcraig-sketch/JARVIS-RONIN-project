using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Hermes.Platform;

namespace Hermes.Core
{
    internal enum ReplyTier { Direct, Instant, Balanced, Advanced, Agent, Expert }
    internal enum ReplyPreference { Automatic, Quick, InDepth, Economy }

    internal sealed class RoutePlan
    {
        internal readonly ReplyTier Tier;
        internal readonly string Reason, Model;
        internal readonly int Context;
        internal readonly bool ShortLease, Warm, Cpu;
        internal RoutePlan(ReplyTier tier,string reason,string model=null,int context=0,bool shortLease=false, bool warm=false,bool cpu=false)
        {
            Tier=tier; Model=model; Reason=reason; Context=context; ShortLease=shortLease; Warm=warm; Cpu=cpu;
        }
        internal string Description
        {
            get { return Tier.ToString() + (String.IsNullOrEmpty(Model) ? "" : " · " + Model) + " — " + Reason; }
        }
    }

    internal sealed class RouteBudget
    {
        internal int AvailableMiB, GpuMiB, Waiting, GpuLoad;
        internal RouteBudget(int ram, int gpu, int queue=0,int gpuLoad=-1)
        {
            AvailableMiB=ram; GpuMiB=gpu; Waiting=queue; GpuLoad=gpuLoad;
        }
        internal static RouteBudget Now()
        {
            return Read(false);
        }
        internal static RouteBudget Read(bool refreshGpu)
        {
            var ram=new WindowsMemory().Read();
            return new RouteBudget(ram==null ? -1 : (int)(ram.AvailableBytes>>20),
                NvidiaMetrics.FreeMiB(refreshGpu), LocalRouting.Waiting,NvidiaMetrics.GpuLoad);
        }

        // Driver accounting can trail process exit or the first generated word.
        // Resample for at most one second. Never relaunch work in this loop.
        internal static RouteBudget Settled(Func<RouteBudget> measure,Func<RouteBudget,bool> ready,CancellationToken token)
        {
            for (int attempt=0;;attempt++)
            {
                token.ThrowIfCancellationRequested();
                var now=measure();
                token.ThrowIfCancellationRequested();
                if (attempt>=5 || now.AvailableMiB<1300 || now.GpuMiB<0 || now.Waiting!=0 || ready(now)) return now;
                if (token.WaitHandle.WaitOne(200)) token.ThrowIfCancellationRequested();
            }
        }
    }

    // Classification never grants permission. Commands have already gone through
    // IntentRouter and LocalPolicy by the time a model can receive conversation.
    internal static class LocalRouting
    {
        // Pressure 5 measured 5,676 MiB for a cold CPU exchange. Keep
        // at least the live guard plus a margin. Do not treat memory from
        // a model that might be evicted as already available.
        internal const int ModelReserveMiB=4096, ColdCpuMiB=7200, ColdGpuHostMiB=4300, ColdVideoMiB=3600;
        internal const string MemoryAdvice = "I’m keeping memory free for Windows. Close a large app and try again. Offline questions and commands still work.";

        // The 4 GiB budget is for starting the model. A resident model with the
        // same context need not reserve its own weights a second time.
        internal static void CheckHeadroom(RouteBudget budget)
        {
            if (budget.AvailableMiB<0)
                throw new ProviderException(ProviderFailure.Unavailable,"I can’t verify available memory just now. Try again in a moment. Offline questions and commands still work.");
            if (budget.AvailableMiB<1300)
                throw new ProviderException(ProviderFailure.Unavailable,MemoryAdvice);
        }
        private const string Fast=GemmaConversationProvider.FastModel, Deep=GemmaConversationProvider.Model;
        private static readonly Regex HardCode=new Regex(
            @"\b(?:debug|refactor|audit|diagnose|rewrite|migrate|review)\b.{0,130}\b(?:deadlock|race condition|compiler|codebase|repository|concurrency|code|stack trace|pipeline)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Regex Complex=new Regex(
            @"\b(?:troubleshoot|trade[ -]?off|failure analysis|engineering analysis|tolerance stack|derive|root cause|synthesi[sz]e|failure mode|technical review)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        internal static ReplyTier Classify(IList<ConversationMessage> messages,bool file,bool deep)
        {
            if (file) return ReplyTier.Balanced;
            if (messages==null || messages.Count==0) return ReplyTier.Balanced;
            string last=messages[messages.Count-1].Text??"";
            if (HardCode.IsMatch(last)) return ReplyTier.Expert;
            if (deep || Complex.IsMatch(last) || GemmaConversationProvider.NeedsDepth(messages)) return ReplyTier.Advanced;
            return last.Length<=64 ? ReplyTier.Instant : ReplyTier.Balanced;
        }

        internal static RoutePlan Select(ReplyTier tier, ReplyPreference preference, IList<InstalledBrain> catalogue,
            RouteBudget budget, bool vision, int context, bool preload=false)
        {
            bool tools=tier==ReplyTier.Agent;
            bool strong=tier==ReplyTier.Advanced || tier==ReplyTier.Expert;
            CheckHeadroom(budget);
            bool pressure=budget.AvailableMiB>=0 && budget.AvailableMiB<ColdGpuHostMiB;
            bool gpuBusy=budget.GpuLoad>=85 || budget.GpuMiB>=0 && budget.GpuMiB<1600;
            // Older Qwen 2.5 3B remains visible in the local inventory for
            // comparison, but failed factual and correction checks. Do not
            // silently substitute that research model for ordinary chat.
            var capable=catalogue.Where(x=>(x.Name==Fast || x.Name==Deep) && x.Completion &&
                (!vision || x.Vision) && x.MaxContext>=context && (!tools || (x.Tools && x.Name==Fast))).ToArray();
            var fast=capable.FirstOrDefault(x=>x.Name==Fast);
            bool cpuReady=fast!=null && fast.Warm && fast.VideoBytes==0 && fast.ActiveContext>=context;
            bool gpuReady=capable.Any(x=>x.Warm && x.VideoBytes>0 && x.ActiveContext>=context);
            bool preferCpu=preference==ReplyPreference.Economy;
            if (!tools && !preload && !vision && (preferCpu || (!gpuReady &&
                (gpuBusy || cpuReady || budget.GpuMiB<ColdVideoMiB))))
            {
                // Keep the same validated model on CPU. Loading it afresh is
                // expensive, and turning off GPU layers can itself cause a reload.
                if (fast!=null && !IsCooling(Fast) && budget.AvailableMiB>=1300 &&
                    (cpuReady || budget.AvailableMiB>=ColdCpuMiB))
                {
                    string why=preferCpu ? "Economy. Local text on the CPU." :
                        cpuReady ? "Reusing the local CPU model." : "Leaving the graphics processor free.";
                    if (tier==ReplyTier.Expert) why="No authorised automatic Codex transfer. "+why;
                    return new RoutePlan(tier,why,Fast,context,true,cpuReady,true);
                }
                if(preferCpu) throw new ProviderException(ProviderFailure.Unavailable,
                    fast!=null && budget.AvailableMiB<ColdCpuMiB ? MemoryAdvice :
                    "Check that Qwen 3.5 4B is available in Ollama for Economy mode. Offline questions still work.");
            }
            // Only an unchanged, resident context can skip the cold-start
            // checks. A cold Gemma load previously left under 400 MiB here.
            var use=capable.Where(x=>x.Warm && x.VideoBytes>0 && x.ActiveContext>=context ||
                !gpuBusy && (x.Name==Deep ? budget.AvailableMiB>=9000 && budget.GpuMiB>=4400 :
                    budget.AvailableMiB>=ColdGpuHostMiB && (budget.GpuMiB>=ColdVideoMiB || budget.GpuMiB<0 && budget.AvailableMiB>=ColdCpuMiB))).ToArray();
            if (tools || preload)
            {
                if (budget.Waiting>0 || budget.GpuLoad>=85 || (pressure && !use.Any(b=>b.Name==Fast && b.Warm)) ||
                    (gpuBusy && !use.Any(b=>b.Name==Fast && b.VideoBytes>0)))
                    throw new ProviderException(ProviderFailure.Unavailable,"Local resources are busy. Windows commands still work.");
                use=use.Where(x=>x.Name==Fast).ToArray();
            }
            if (tools && budget.AvailableMiB<2300)
                throw new ProviderException(ProviderFailure.Unavailable,"The background planner needs more free memory.");
            bool preferHigh=preference==ReplyPreference.InDepth || preference==ReplyPreference.Automatic && strong;
            bool stable=preference==ReplyPreference.Automatic && (pressure || gpuBusy || budget.Waiting>0);
            string[] order=tools || preload ? new[]{Fast} : preferHigh ? new[]{Deep,Fast} : new[]{Fast,Deep};
            bool latency=preference==ReplyPreference.Automatic && !strong && !tools && !preload &&
                use.Any(x=>x.Warm && x.Name!=Fast && !Slow(x.Name)) && Slow(Fast);
            if (latency) order=order.OrderByDescending(n=>use.Any(x=>x.Name==n && x.Warm && !Slow(n))).ToArray();
            if (stable) order=order.OrderByDescending(n=>use.Any(x=>x.Name==n && x.Warm)).ToArray();
            InstalledBrain best=null;
            foreach(var name in order)
            {
                best=use.FirstOrDefault(x=>x.Name==name && !IsCooling(name));
                if (best!=null) break;
            }
            if (best==null && !vision && !tools && capable.Length>0)
            {
                if (capable.All(x=>IsCooling(x.Name)))
                    throw new ProviderException(ProviderFailure.Unavailable,
                        "Local chat is recovering. Try again in a few seconds, or ask an offline question.");
                throw new ProviderException(ProviderFailure.Unavailable,
                    budget.AvailableMiB>=0 && budget.AvailableMiB<ColdGpuHostMiB ? MemoryAdvice :
                    "The model needs more free graphics memory or RAM. Close a large app and try again.");
            }
            if (best==null)
                throw new ProviderException(ProviderFailure.NeedsConfiguration, vision ?
                    "No suitable local vision model is ready. I haven't sent the image anywhere." :
                    tools ? "The approved local planner is unavailable." : "Check that Qwen 3.5 4B is installed in Ollama. I can still answer offline questions.");
            string reason=tools ? "Verified local tool support and planning context." :
                vision ? "Local vision. Images stay on this PC." :
                preference!=ReplyPreference.Automatic ? "Your local model preference." :
                latency && best.Name!=Fast ? "Repeated slow replies. Reusing another loaded model." :
                stable && best.Warm ? "Reused a loaded model to avoid memory pressure." :
                strong ? "Detailed local reasoning." : "Quick local answer.";
            if (best.Name!=order[0]) reason=vision ? "Using the available local vision model." :
                "Preferred model unavailable or too large. Using the compatible local fallback.";
            if (tier==ReplyTier.Expert) reason="No authorised automatic Codex transfer. "+reason;
            // Keep a short conversational window on constrained machines,
            // then return idle memory. Leave generous headroom for voice and
            // other apps instead of always retaining a cold load for 5 min.
            bool shortLease=pressure || gpuBusy || best.Name!=Fast || budget.AvailableMiB<ModelReserveMiB+1536;
            return new RoutePlan(tier,reason,best.Name,context,shortLease,best.Warm && best.VideoBytes>0 && best.ActiveContext>=context);
        }

        // Only an interactive foreground turn may borrow the idle converter's
        // memory. Never retry a prompt or budget against an expected saving.
        internal sealed class ColdChat : IDisposable
        {
            private RvcSpeech.ChatLease held;
            private readonly Func<RvcSpeech.ChatLease> park;
            private readonly Func<RouteBudget> measure;
            internal ColdChat(Func<RvcSpeech.ChatLease> park,Func<RouteBudget> measure)
            {
                this.park=park; this.measure=measure;
            }

            internal RoutePlan Admit(ReplyTier tier,ReplyPreference preference,IList<InstalledBrain> catalogue,
                RouteBudget budget,int context,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                try { return Select(tier,preference,catalogue,budget,false,context); }
                catch (ProviderException)
                {
                    if (preference==ReplyPreference.Economy || tier==ReplyTier.Agent || context!=4096 ||
                        budget.Waiting!=0 || budget.AvailableMiB<2300 || budget.AvailableMiB>=ColdGpuHostMiB ||
                        budget.GpuMiB<1600 || budget.GpuLoad>=85 || IsCooling(Fast) ||
                        !catalogue.Any(b=>b.Name==Fast && b.Completion && !b.Warm && b.MaxContext>=context))
                        throw;
                    token.ThrowIfCancellationRequested();
                    held=park();
                    if (held==null) throw;
                    // The worker job is owned by RONIN. Wait only for that
                    // job, then sample RAM and VRAM again, bypassing NVML cache.
                    if (!held.Retired.Wait(1800,token) || !held.Retired.Result) throw;
                    token.ThrowIfCancellationRequested();
                    var fresh=RouteBudget.Settled(measure,FreeForQwen,token);
                    if (!FreeForQwen(fresh)) throw;
                    var fast=catalogue.Where(b=>b.Name==Fast).ToArray();
                    return Select(tier,preference,fast,fresh,false,context);
                }
            }

            private static bool FreeForQwen(RouteBudget sample)
            {
                return sample.AvailableMiB>=ColdGpuHostMiB && sample.GpuMiB>=ColdVideoMiB &&
                    sample.GpuLoad<85 && sample.Waiting==0;
            }

            // Release at the first response chunk, or on any earlier exit.
            public void Dispose()
            {
                var lease=Interlocked.Exchange(ref held,null);
                if (lease!=null) lease.Dispose();
            }
        }

        private static readonly object Gate=new object();
        private static readonly Dictionary<string,DateTime> Backoff=new Dictionary<string,DateTime>();
        private static readonly Dictionary<string,int> SlowReplies=new Dictionary<string,int>();
        private static bool Slow(string model)
        {
            int score;
            lock(Gate) return SlowReplies.TryGetValue(model,out score) && score>=2;
        }
        // Compare repeated warm first chunks only. A cold load, private response
        // buffered by a safety check, or long answer is not a speed sample.
        internal static void Observe(RoutePlan plan,long first)
        {
            if (plan==null || plan.Cpu || !plan.Warm || first<0 || plan.Model==null || plan.Tier!=ReplyTier.Instant) return;
            lock(Gate)
            {
                int score;
                SlowReplies.TryGetValue(plan.Model,out score);
                SlowReplies[plan.Model]=first>2400 ? Math.Min(2,score+1) : 0;
            }
        }
        private static readonly Queue<string> Log=new Queue<string>();
        private static readonly SemaphoreSlim Lane=new SemaphoreSlim(1,1);
        private static int waiting;
        internal static int Waiting { get { return Volatile.Read(ref waiting); } }
        internal static bool IsCooling(string model)
        {
            lock(Gate) { DateTime until; return Backoff.TryGetValue(model,out until) && DateTime.UtcNow<until; }
        }
        internal static void Failed(string model)
        {
            lock(Gate) Backoff[model??"host"]=DateTime.UtcNow.AddSeconds(model==null ? 8 : 25);
            Note(new RoutePlan(ReplyTier.Balanced,model==null ? "Local listener could not respond. Waiting before retry." :
                "Local generation failed. Avoiding repeat attempts for 25 seconds.",model));
        }
        // Publish the optional owner in the same critical section as TryWait.
        // A foreground arrival must either see it or prevent it from entering.
        private static CancellationTokenSource preloading;
        internal static bool TryPreload(CancellationToken caller,out CancellationToken token)
        {
            token=caller;
            lock(Gate)
            {
                if (Waiting!=0 || IsCooling("host") || !Lane.Wait(0,caller)) return false;
                try
                {
                    preloading=CancellationTokenSource.CreateLinkedTokenSource(caller);
                    token=preloading.Token;
                    return true;
                }
                catch { Lane.Release(); throw; }
            }
        }

        internal static bool Enter(CancellationToken token,bool interactive=false,bool planner=false)
        {
            token.ThrowIfCancellationRequested();
            if (IsCooling("host"))
                throw new ProviderException(ProviderFailure.Unavailable,"Ollama didn’t answer. Open it on this PC and retry in a few seconds.");
            int depth=Interlocked.Increment(ref waiting);
            try
            {
                if (depth>2) return false;
                if (!planner)
                {
                    CancellationTokenSource load;
                    lock(Gate) load=preloading;
                    // HTTP abort callbacks run outside the routing lock. A load
                    // may already have finished while we were obtaining it.
                    if (load!=null) lock(load)
                        if (Volatile.Read(ref preloading)==load) load.Cancel();
                }
                return Lane.Wait(interactive ? 1800 : 8000,token);
            }
            finally { Interlocked.Decrement(ref waiting); }
        }
        private static string serving;
        internal static string Serving {get {lock(Gate)return serving;}}
        internal static void Using(string model) {lock(Gate)serving=model;}
        internal static void Leave()
        {
            CancellationTokenSource load;
            lock(Gate) { serving=null; load=preloading; preloading=null; }
            Lane.Release();
            if (load!=null) lock(load) load.Dispose();
        }

        // A free-RAM reading at dispatch cannot predict another app starting.
        // Abort a local exchange if headroom collapses while the weights load.
        internal static T Protect<T>(Func<CancellationToken,T> operation, CancellationToken caller)
        {
            using (var cancel=CancellationTokenSource.CreateLinkedTokenSource(caller))
            {
                int low=0;
                using (var guard=new Timer(_=>{
                    try
                    {
                        var ram=new WindowsMemory().Read();
                        if (ram==null || (ram.AvailableBytes>>20)>=1250) return;
                        if (Interlocked.CompareExchange(ref low,1,0)==0)
                        {
                            cancel.Cancel();
                            LocalChatHost.ReleaseAfterPressure();
                        }
                    }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                },null,350,350))
                {
                    try { return operation(cancel.Token); }
                    catch (Exception)
                    {
                        caller.ThrowIfCancellationRequested();
                        if (Volatile.Read(ref low)==0) throw;
                        throw new ProviderException(ProviderFailure.Unavailable,
                            "I stopped local generation to leave Windows enough memory. Local commands still work.");
                    }
                    finally { Interlocked.CompareExchange(ref low,2,0); }
                }
            }
        }

        // Keep only fixed route reasons, timings and approved model IDs in memory.
        internal static void Note(RoutePlan plan,long ms=-1)
        {
            lock(Gate)
            {
                while(Log.Count>=16) Log.Dequeue();
                Log.Enqueue(plan.Description+(ms<0 ? "" : "  "+ms+" ms"));
            }
        }
        internal static string[] History()
        {
            lock(Gate) return Log.Reverse().ToArray();
        }
    }
}
