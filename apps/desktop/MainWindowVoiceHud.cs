using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private VoiceHudWindow voiceHud;
        private Timer hudTimer;
        private Stopwatch hudPreview;
        private static readonly float[] HudExample = { .03f,.18f,.32f,.83f,.42f,.13f,.01f,.06f,.3f,.66f,.84f,.13f };

        private void ApplyVoiceHud()
        {
            hudPreview = null;
            if (closing || IsDisposed || !controlOptions.HudEnabled) { CloseVoiceHud(); return; }
            StartHudTimer();
        }

        private void PreviewVoiceHud()
        {
            if (closing || IsDisposed) return;
            hudPreview = Stopwatch.StartNew();
            StartHudTimer();
        }

        private void StartHudTimer()
        {
            if (hudTimer == null)
            {
                hudTimer = new Timer();
                hudTimer.Tick += delegate { UpdateVoiceHud(); };
            }
            UpdateVoiceHud();
            if (hudTimer != null) hudTimer.Start();
        }

        private void CloseVoiceHud()
        {
            hudPreview = null;
            if (hudTimer != null) { hudTimer.Stop(); hudTimer.Dispose(); hudTimer = null; }
            if (voiceHud != null) { voiceHud.Dispose(); voiceHud = null; }
        }

        private void UpdateVoiceHud()
        {
            if (closing || IsDisposed) { CloseVoiceHud(); return; }
            if (hudPreview != null && hudPreview.ElapsedMilliseconds >= 5600) hudPreview = null;
            bool preview = hudPreview != null;
            if (!preview && !controlOptions.HudEnabled) { CloseVoiceHud(); return; }
            if (!Visible || WindowState == FormWindowState.Minimized)
            {
                if (voiceHud != null) { voiceHud.Dispose(); voiceHud = null; }
                hudTimer.Interval = 200;
                return;
            }
            bool reduced = controlOptions.ReducedMotion || (assistant != null && assistant.Preferences.ReduceMotion)
                || SystemInformation.HighContrast || !SystemInformation.IsMenuAnimationEnabled;
            VoiceHudFrame frame;
            if (preview)
            {
                // The explicitly labelled preview never opens a device or starts a turn.
                var state = (HudMode)(hudPreview.ElapsedMilliseconds / 800 % 7);
                frame = new VoiceHudFrame { Mode = state, Level = -1, MicMuted = state == HudMode.Muted };
                if (state == HudMode.Listening || state == HudMode.Speaking)
                    frame.Level = reduced ? .5f : HudExample[hudPreview.ElapsedMilliseconds / 60 % HudExample.Length];
            }
            else frame = voice == null ? new VoiceHudFrame { Mode = HudMode.Unavailable, Level = -1 } :
                voice.ReadHud(hasTurn);
            bool meter = frame.Mode == HudMode.Listening || frame.Mode == HudMode.Speaking;
            int interval = meter && !reduced ? 32 : frame.Mode == HudMode.Processing ? 50 : 100;
            if (hudTimer.Interval != interval) hudTimer.Interval = interval;
            if (voiceHud == null || voiceHud.IsDisposed) voiceHud = new VoiceHudWindow();
            voiceHud.Present(this, controlOptions.HudPlacement, frame, preview, reduced);
        }
    }
}
