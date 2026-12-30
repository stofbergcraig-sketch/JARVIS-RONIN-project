using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Hermes.Core
{
    internal interface IMediaPauseDevice
    {
        IPausedMedia PauseCurrent(CancellationToken cancellation);
        IDuckedVolume DuckCurrent(CancellationToken cancellation);
    }

    internal interface IPausedMedia
    {
        bool TryResume(CancellationToken cancellation);
    }

    internal interface IDuckedVolume
    {
        bool TryRestore(CancellationToken cancellation);
    }

    internal sealed class MediaPause
    {
        private readonly IMediaPauseDevice device;
        private readonly Func<bool> allowVolume;
        private readonly object gate = new object();
        private IPausedMedia paused;
        private IDuckedVolume ducked;
        private bool pending;

        internal MediaPause(IMediaPauseDevice device, Func<bool> allowVolume)
        {
            this.device = device;
            this.allowVolume = allowVolume;
        }

        internal bool CanResume { get { return Volatile.Read(ref pending); } }

        internal TurnResult Run(CommandRequest request, Capability action, CancellationToken cancellation)
        {
            lock (gate)
            {
                cancellation.ThrowIfCancellationRequested();
                if (action == Capability.PauseMedia)
                    return Pause(request, cancellation);
                return Resume(request, cancellation);
            }
        }

        private TurnResult Pause(CommandRequest request, CancellationToken cancellation)
        {
            if (CanResume)
                return Result(request, Capability.PauseMedia, "Already on hold. Say “I'm back” when you're ready.", true);

            string message;
            try
            {
                paused = device.PauseCurrent(cancellation);
                message = paused != null ? "Media paused." : "There is no playing media I can safely pause.";
            }
            catch (Exception error)
            {
                if (!DeviceError(error)) throw;
                message = "Windows couldn't confirm that playback paused.";
            }
            finally { Refresh(); }

            cancellation.ThrowIfCancellationRequested();
            try
            {
                if (!allowVolume())
                    message += " Volume needs permission in Local tools.";
                else
                {
                    ducked = device.DuckCurrent(cancellation);
                    message += ducked != null ? " Volume lowered." : " Volume left as it was.";
                }
            }
            catch (Exception error)
            {
                if (!DeviceError(error)) throw;
                message += " Windows couldn't confirm the volume change.";
            }
            finally { Refresh(); }
            return Result(request, Capability.PauseMedia, message, CanResume);
        }

        private TurnResult Resume(CommandRequest request, CancellationToken cancellation)
        {
            if (!CanResume)
                return Result(request, Capability.ResumeMedia, "There's nothing on hold.", false);

            string message = "";
            bool changed = false;
            if (ducked != null)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    if (!allowVolume())
                        message = "Volume needs permission in Local tools before I can restore it.";
                    else
                    {
                        changed = ducked.TryRestore(cancellation);
                        message = changed ? "Volume restored." : "Volume changed while you were away.";
                        ducked = null;
                    }
                }
                catch (Exception error)
                {
                    if (!DeviceError(error)) throw;
                    message = "Windows couldn't confirm the volume restore. Say “I'm back” to try again.";
                }
                finally { Refresh(); }
            }
            if (paused != null)
            {
                cancellation.ThrowIfCancellationRequested();
                var resume = paused;
                string playback;
                try
                {
                    bool restored = resume.TryResume(cancellation);
                    playback = restored ? "Playback resumed." : "The player or media changed while you were away.";
                    changed |= restored;
                    paused = null;
                }
                catch (Exception error)
                {
                    if (!DeviceError(error)) throw;
                    playback = "Windows couldn't confirm that playback resumed. Say “I'm back” to try again.";
                }
                finally { Refresh(); }
                message = message.Length == 0 ? playback : message + " " + playback;
            }
            return Result(request, Capability.ResumeMedia, message, changed);
        }

        internal void ReleaseVolume()
        {
            if (!Monitor.TryEnter(gate, TimeSpan.FromSeconds(1))) return;
            try
            {
                if (ducked != null && allowVolume()) ducked.TryRestore(CancellationToken.None);
            }
            catch (Exception error) { if (!DeviceError(error)) throw; }
            finally
            {
                paused = null;
                ducked = null;
                Refresh();
                Monitor.Exit(gate);
            }
        }

        private void Refresh() { Volatile.Write(ref pending, paused != null || ducked != null); }

        private static bool DeviceError(Exception error)
        {
            return error is ExternalException || error is UnauthorizedAccessException || error is InvalidOperationException ||
                error is TimeoutException || error is NotSupportedException;
        }

        private static TurnResult Result(CommandRequest request, Capability action, string message, bool changed)
        {
            return new TurnResult(request.Id, changed ? TurnState.Complete : TurnState.Unavailable, message,
                completedAction: action);
        }
    }
}
