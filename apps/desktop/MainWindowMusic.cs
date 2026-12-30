using System;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly OutputMeter outputMeter = new OutputMeter();
        private IDisposable musicReaction;
        private int musicGeneration;
        private bool suppressMediaMotion;

        private void SyncMediaMotion()
        {
            if (core != null) core.MinimalPlayback = orbActive && mediaPlaying && !suppressMediaMotion;
        }

        private bool TrySetMusicReaction(string phrase)
        {
            if (phrase == "react to music") { SetMusicReaction(true); return true; }
            if (phrase == "stop reacting to music") { SetMusicReaction(false); return true; }
            return false;
        }

        private void SetMusicReaction(bool enabled, Func<Action<float>, Action, IDisposable> open = null)
        {
            if (closing || !Visible || minimized) return;
            suppressMediaMotion = !enabled;
            SyncMediaMotion();
            if (!enabled)
            {
                StopMusicReaction();
                ShowState("Music reaction off");
                return;
            }
            if (musicReaction != null) return;
            int generation = ++musicGeneration;
            try
            {
                var pulse = new Action<float>(value => PostMusicUpdate(generation, () => { core.SetMusicPulse(value); if (dream != null) dream.Peak(value); }));
                var disconnected = new Action(() => PostMusicUpdate(generation, () =>
                {
                    StopMusicReaction();
                    ShowState("Music reaction off · output changed");
                }));
                musicReaction = open == null ? outputMeter.Pulse(pulse, disconnected) : open(pulse, disconnected);
                VisibleChanged += CheckMusicVisibility;
                Resize += CheckMusicVisibility;
                Disposed += ReleaseMusicReaction;
                UpdateMediaReactionButton();
                ShowState("Music reaction on");
            }
            catch (Exception error)
            {
                if (!(error is InvalidOperationException || error is ExternalException || error is NotSupportedException ||
                    error is UnauthorizedAccessException || error is SecurityException)) throw;
                ShowState("Windows audio output unavailable");
            }
        }

        private void PostMusicUpdate(int generation, Action action)
        {
            try
            {
                BeginInvoke(new Action(() => {
                    if (!closing && musicReaction != null && musicGeneration == generation) action();
                }));
            }
            catch (InvalidOperationException) { }
        }

        private void CheckMusicVisibility(object sender, EventArgs e)
        {
            if (Visible && WindowState != FormWindowState.Minimized) return;
            StopMusicReaction();
            if (!closing) ShowState("Music reaction off");
        }

        private void ReleaseMusicReaction(object sender, EventArgs e) { StopMusicReaction(); }

        private void StopMusicReaction()
        {
            musicGeneration++;
            var active = musicReaction;
            musicReaction = null;
            VisibleChanged -= CheckMusicVisibility;
            Resize -= CheckMusicVisibility;
            Disposed -= ReleaseMusicReaction;
            if (active != null) active.Dispose();
            if (!IsDisposed)
            {
                core.SetMusicPulse(0);
                UpdateMediaReactionButton();
            }
        }
    }
}
