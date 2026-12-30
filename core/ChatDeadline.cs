using System;
using System.Diagnostics;
using System.Threading;

namespace Hermes.Core
{
    // Interactive chat must relinquish the request lane even when Ollama is
    // alive but silent. Image analysis, Council, planner and empty warm-ups
    // already have separate deadlines. Never retry a prompt without its owner.
    internal static class ChatDeadline
    {
        internal const int FirstWordMs = 15000;
        internal const int BetweenWordsMs = 7500;
        internal const int TotalMs = 45000;

        internal static T Run<T>(CancellationToken caller, bool interactive,
            Func<CancellationToken,Action<string>,T> generate,
            int first = FirstWordMs, int gap = BetweenWordsMs, int total = TotalMs)
        {
            if (!interactive) return generate(caller, delegate { });
            caller.ThrowIfCancellationRequested();
            using (var limit=CancellationTokenSource.CreateLinkedTokenSource(caller))
            {
                var clock=Stopwatch.StartNew();
                bool started=false;
                limit.CancelAfter(first);
                try
                {
                    T result=generate(limit.Token,delta=>{
                        limit.Token.ThrowIfCancellationRequested();
                        if (string.IsNullOrWhiteSpace(delta)) return;
                        started=true;
                        long left=total-clock.ElapsedMilliseconds;
                        if (left<=0) { limit.Cancel(); limit.Token.ThrowIfCancellationRequested(); }
                        limit.CancelAfter((int)Math.Min(left,gap));
                    });
                    limit.Token.ThrowIfCancellationRequested();
                    return result;
                }
                catch (OperationCanceledException)
                {
                    caller.ThrowIfCancellationRequested();
                    if (!limit.IsCancellationRequested) throw;
                    throw new ProviderException(ProviderFailure.Timeout, started ?
                        "Local chat stalled partway through. Please try again, sir." :
                        "Local chat took too long to start. Try again shortly. Windows commands still work.");
                }
            }
        }
    }
}
