using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Hermes.Core
{
    // One bounded job per desktop. All lifecycle changes are serialised by its owner.
    internal sealed class MemoryWatch
    {
        private readonly TurnSession reader;
        private readonly Func<bool> allowed;
        private readonly int interval;
        private CancellationTokenSource active;
        internal Guid Id { get; private set; }
        internal event Action Progress;
        internal bool Cancelling { get { return Running && active.IsCancellationRequested; } }
        private void Report() { if (Progress != null) Progress(); }
        internal int Samples { get; private set; }
        internal bool Running { get { return active != null; } }
        internal const string Label = "RAM check";
        private string lastResult;
        internal string Status
        {
            get
            {
                if (!Running) return "No RAM check running.";
                return Cancelling ? "Stopping the RAM check." : Label + " · " + Samples + "/6 readings";
            }
        }

        internal string Result
        {
            get
            {
                if (!allowed()) return "RAM readings are disabled.";
                return Running ? Status : lastResult ?? "No RAM check yet. Say “Monitor RAM” to start one.";
            }
        }

        internal void ForgetResult() { lastResult = null; }

        internal MemoryWatch(TurnSession session, Func<bool> allowed, int interval = 3000)
        {
            reader = session.MemoryReader();
            this.allowed = allowed;
            this.interval = interval;
        }

        internal void Cancel()
        {
            if (!Running || Cancelling) return;
            active.Cancel();
            reader.Stop();
            Report();
        }

        internal async Task<string> RunAsync()
        {
            if (Running) return Status;
            if (!allowed()) return "RAM readings are disabled.";
            lastResult = null;
            Id = Guid.NewGuid();
            active = new CancellationTokenSource();
            Samples = 0;
            ulong low = ulong.MaxValue, high = 0, total = 0;
            var token = active.Token;
            active.CancelAfter(25000);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                for (int index = 0; index < 6; index++)
                {
                    if (index != 0) await Task.Delay(interval, token);
                    token.ThrowIfCancellationRequested();
                    if (!allowed()) return lastResult = Label + " stopped. RAM readings are disabled.";
                    var request = new CommandRequest(Guid.NewGuid(), CommandSource.Desktop, CommandScope.LocalSystem,
                        "RAM usage", CultureInfo.GetCultureInfo("en-GB"));
                    var result = await reader.RunAsync(request, true, delegate {});
                    token.ThrowIfCancellationRequested();
                    if (result.State != TurnState.Complete || result.Reading == null || !allowed())
                        return lastResult = Label + " stopped. A reading was unavailable.";
                    total = result.Reading.TotalBytes;
                    high = Math.Max(high, result.Reading.UsedBytes);
                    low = Math.Min(low, result.Reading.UsedBytes);
                    Samples++;
                    Report();
                }
                // Progress callbacks can cancel or revoke the grant, even after
                // the final reading. Do not publish a stale success.
                token.ThrowIfCancellationRequested();
                if (!allowed()) return lastResult = Label + " stopped. RAM readings are disabled.";
                const double gib = 1073741824;
                return lastResult = string.Format(CultureInfo.GetCultureInfo("en-GB"),
                    "{0} complete. Across six readings, Windows used between {1:F1} and {2:F1} GiB of {3:F1} GiB.{4}",
                    Label, low/gib, high/gib, total/gib, high >= total * 0.9 ?
                    " At the peak, at most ten percent was available. Try “What’s using the most RAM?”" : "");
            }
            catch (OperationCanceledException)
            {
                return lastResult = Label + (clock.ElapsedMilliseconds >= 24950 ? " timed out." : " cancelled.");
            }
            finally
            {
                var finished = active;
                active = null;
                finished.Dispose();
                Report();
            }
        }
    }
}
