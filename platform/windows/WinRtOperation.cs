using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Hermes.Platform
{
    internal static class WinRtOperation
    {
        internal static Task<T> WaitAsync<T>(IAsyncOperation<T> operation, CancellationToken cancellation, int milliseconds = 900)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (completed, status) =>
            {
                if (status == AsyncStatus.Canceled) { result.TrySetCanceled(); return; }
                try { result.TrySetResult(completed.GetResults()); }
                catch (Exception error) { result.TrySetException(error); }
            };
            return WaitCompletion(operation, result, cancellation, milliseconds);
        }

        internal static Task<bool> WaitAsync(IAsyncAction operation, CancellationToken cancellation, int milliseconds)
        {
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed = (completed, status) =>
            {
                if (status == AsyncStatus.Canceled) { result.TrySetCanceled(); return; }
                try { completed.GetResults(); result.TrySetResult(true); }
                catch (Exception error) { result.TrySetException(error); }
            };
            return WaitCompletion(operation, result, cancellation, milliseconds);
        }

        private static async Task<T> WaitCompletion<T>(IAsyncInfo operation, TaskCompletionSource<T> result,
            CancellationToken cancellation, int milliseconds)
        {
            var timedOut = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            using (deadline.Token.Register(() => timedOut.TrySetResult(true)))
            {
                deadline.CancelAfter(milliseconds);
                if (await Task.WhenAny(result.Task, timedOut.Task).ConfigureAwait(false) == result.Task)
                    return await result.Task.ConfigureAwait(false);
                if (!result.TrySetCanceled() && result.Task.IsFaulted) GC.KeepAlive(result.Task.Exception);
                try { operation.Cancel(); }
                catch (ExternalException) { }
                cancellation.ThrowIfCancellationRequested();
                throw new TimeoutException("Windows did not finish the operation in time.");
            }
        }
    }
}
