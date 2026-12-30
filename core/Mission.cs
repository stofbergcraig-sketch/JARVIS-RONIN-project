using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Core
{
    internal enum MissionPhase { Waiting, Working, Stopping, Cancelled, Failed, Finished, Paused }

    // Only bounded status labels are retained. No arguments, model replies,
    // private paths or credential data belong in the activity history.
    internal sealed class Mission : IDisposable
    {
        private readonly object gate=new object();
        private readonly Stopwatch stopwatch=Stopwatch.StartNew();
        private readonly CancellationTokenSource source=new CancellationTokenSource();
        private readonly List<string> milestones=new List<string>();
        private MissionPhase phase=MissionPhase.Waiting;
        private string status="Queued";
        private bool disposed;
        private int complete;
        private bool pause;
        internal readonly string Name,Tool;
        internal readonly int Total;
        internal bool CanPause { get { lock(gate)return !pause && complete+1<Total && phase<MissionPhase.Stopping; } }
        internal bool PauseRequested { get { lock(gate)return pause; } }
        internal void RequestPause() { lock(gate)if(CanPause)pause=true; }
        internal int Completed {get {lock(gate)return complete;}}
        internal void Verified(int count)
        {
            lock(gate)
            {
                if(count> Total || count<=complete || phase>=MissionPhase.Stopping)throw new InvalidOperationException("Unexpected completed step.");
                complete=count;
            }
        }
        internal readonly Guid Id=Guid.NewGuid();
        internal readonly CancellationToken Token;
        internal Mission(string name,string tool,int total=0)
        {
            Name=name;Tool=tool;Token=source.Token;Total=total;
        }
        internal TimeSpan Elapsed {get{return stopwatch.Elapsed;}}
        internal string Status {get{lock(gate)return status;}}
        internal string[] Steps {get{lock(gate)return milestones.ToArray();}}
        internal MissionPhase Phase {get{lock(gate)return phase;}}
        internal bool Active {get{return Phase<=MissionPhase.Stopping;}}
        internal void Step(string label)
        {
            lock(gate)
            {
                if(phase>=MissionPhase.Stopping)return;
                if(status!=label && milestones.Count<36)milestones.Add(label);
                status=label;phase=MissionPhase.Working;
            }
        }
        internal void Cancel()
        {
            lock(gate)
            {
                if(disposed || phase>=MissionPhase.Stopping)return;
                phase=MissionPhase.Stopping;status="Stopping";
            }
            try {source.Cancel();}catch(ObjectDisposedException){}
        }
        internal void End(MissionPhase state,string message)
        {
            lock(gate)
            {
                if(phase>MissionPhase.Stopping)return;
                if(state<MissionPhase.Cancelled)throw new InvalidOperationException("Terminal result required.");
                stopwatch.Stop();
                bool cancelled=phase==MissionPhase.Stopping||Token.IsCancellationRequested;
                phase=cancelled?MissionPhase.Cancelled:state;
                status=cancelled?"Cancelled":message;
            }
            Dispose();
        }
        public void Dispose()
        {
            lock(gate)if(!disposed){disposed=true;source.Dispose();}
        }
    }

    internal sealed class MissionLane
    {
        private readonly List<Mission> recent=new List<Mission>();
        private readonly SemaphoreSlim capacity=new SemaphoreSlim(1,1);
        internal Mission[] All {get{lock(recent)return recent.ToArray();}}
        internal bool Busy {get{return All.Any(m=>m.Active);}}
        internal Mission Begin(string name,string tool,int total=0)
        {
            lock(recent)
            {
                if(recent.Count(prev=>prev.Active)>=3)return null;
                var m=new Mission(name,tool,total);
                recent.Insert(0,m);
                while(recent.Count>16)recent.RemoveAt(recent.FindLastIndex(t=>!t.Active));
                return m;
            }
        }
        internal async Task<T> Run<T>(Mission m,Func<T> run)
        {
            await capacity.WaitAsync(m.Token).ConfigureAwait(false);
            try
            {
                m.Token.ThrowIfCancellationRequested();
                return await Task.Run(run,m.Token).ConfigureAwait(false);
            }
            finally {capacity.Release();}
        }
        internal void CancelAll()
        {
            foreach(var item in All)item.Cancel();
        }
    }
}
