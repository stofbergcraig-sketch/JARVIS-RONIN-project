using System;
using System.Linq;
using System.Threading;
using Hermes.Core;
using NAudio.CoreAudioApi;
using Windows.Foundation;
using Windows.Media.Control;

namespace Hermes.Platform
{
    internal sealed class WindowsMediaPause : IMediaPauseDevice
    {
        private const float Ceiling = .25f;

        public IPausedMedia PauseCurrent(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (VoicePolicy.PrivateReview) return null;
            var manager = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), cancellation);
            var session = manager.GetCurrentSession();
            if (!CanPause(session)) return null;
            var media = Await(session.TryGetMediaPropertiesAsync(), cancellation);
            if (media == null || string.IsNullOrWhiteSpace(media.Title) || !CanPause(session) ||
                !ReferenceEquals(session, manager.GetCurrentSession())) return null;

            cancellation.ThrowIfCancellationRequested();
            if (!Await(session.TryPauseAsync(), cancellation)) return null;
            if (!WaitForPlayback(session, GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused, cancellation))
                throw new InvalidOperationException("Media pause could not be verified.");
            if (!SameMedia(media, Await(session.TryGetMediaPropertiesAsync(), cancellation)))
                throw new InvalidOperationException("Media changed during pause.");
            return new PausedSession(manager, session, media, session.GetTimelineProperties());
        }

        private static bool CanPause(GlobalSystemMediaTransportControlsSession session)
        {
            var info = session == null ? null : session.GetPlaybackInfo();
            return info != null && info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                info.Controls.IsPauseEnabled;
        }

        public IDuckedVolume DuckCurrent(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (VoicePolicy.PrivateReview) return null;
            using (var enumerator = new MMDeviceEnumerator())
            using (var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                var volume = endpoint.AudioEndpointVolume;
                float previous = volume.MasterVolumeLevelScalar;
                if (volume.Mute || previous <= Ceiling) return null;
                cancellation.ThrowIfCancellationRequested();
                volume.MasterVolumeLevelScalar = Ceiling;
                float applied = volume.MasterVolumeLevelScalar;
                if (Math.Abs(applied - Ceiling) > .01f || volume.Mute)
                    throw new InvalidOperationException("Ducked volume could not be verified.");
                return new DuckedEndpoint(endpoint.ID, previous, applied);
            }
        }

        internal static bool OwnsVolume(string endpoint, string currentEndpoint, float applied, float current, bool muted)
        {
            return string.Equals(endpoint, currentEndpoint, StringComparison.Ordinal) && applied == current && !muted;
        }

        private sealed class DuckedEndpoint : IDuckedVolume
        {
            private readonly string endpointId;
            private readonly float previous, applied;

            internal DuckedEndpoint(string endpointId, float previous, float applied)
            {
                this.endpointId = endpointId;
                this.previous = previous;
                this.applied = applied;
            }

            public bool TryRestore(CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                using (var enumerator = new MMDeviceEnumerator())
                using (var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    var volume = endpoint.AudioEndpointVolume;
                    if (!OwnsVolume(endpointId, endpoint.ID, applied, volume.MasterVolumeLevelScalar, volume.Mute)) return false;
                    cancellation.ThrowIfCancellationRequested();
                    volume.MasterVolumeLevelScalar = previous;
                    if (Math.Abs(volume.MasterVolumeLevelScalar - previous) > .01f)
                        throw new InvalidOperationException("Restored volume could not be verified.");
                    return true;
                }
            }
        }

        private sealed class PausedSession : IPausedMedia
        {
            private readonly GlobalSystemMediaTransportControlsSessionManager manager;
            private readonly GlobalSystemMediaTransportControlsSession session;
            private readonly GlobalSystemMediaTransportControlsSessionMediaProperties media;
            private readonly GlobalSystemMediaTransportControlsSessionTimelineProperties timeline;

            internal PausedSession(GlobalSystemMediaTransportControlsSessionManager manager,
                GlobalSystemMediaTransportControlsSession session, GlobalSystemMediaTransportControlsSessionMediaProperties media,
                GlobalSystemMediaTransportControlsSessionTimelineProperties timeline)
            {
                this.manager = manager;
                this.session = session;
                this.media = media;
                this.timeline = timeline;
            }

            public bool TryResume(CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!manager.GetSessions().Any(candidate => ReferenceEquals(candidate, session))) return false;
                var current = Await(session.TryGetMediaPropertiesAsync(), cancellation);
                var playback = session.GetPlaybackInfo();
                var currentTimeline = session.GetTimelineProperties();
                if (!SameMedia(media, current) || playback == null || !playback.Controls.IsPlayEnabled ||
                    playback.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused ||
                    timeline == null || currentTimeline == null ||
                    currentTimeline.Position != timeline.Position || currentTimeline.StartTime != timeline.StartTime ||
                    currentTimeline.EndTime != timeline.EndTime) return false;
                cancellation.ThrowIfCancellationRequested();
                if (!Await(session.TryPlayAsync(), cancellation)) return false;
                if (!WaitForPlayback(session, GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, cancellation))
                    throw new InvalidOperationException("Media resume could not be verified.");
                return true;
            }
        }

        private static bool SameMedia(GlobalSystemMediaTransportControlsSessionMediaProperties first,
            GlobalSystemMediaTransportControlsSessionMediaProperties second)
        {
            return second != null && first.Title == second.Title && first.Artist == second.Artist &&
                first.AlbumTitle == second.AlbumTitle && first.AlbumArtist == second.AlbumArtist &&
                first.Subtitle == second.Subtitle && first.TrackNumber == second.TrackNumber && first.PlaybackType == second.PlaybackType;
        }

        private static bool WaitForPlayback(GlobalSystemMediaTransportControlsSession session,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus status, CancellationToken cancellation)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                cancellation.ThrowIfCancellationRequested();
                var playback = session.GetPlaybackInfo();
                if (playback != null && playback.PlaybackStatus == status) return true;
                if (cancellation.WaitHandle.WaitOne(50)) cancellation.ThrowIfCancellationRequested();
            }
            return false;
        }

        private static T Await<T>(IAsyncOperation<T> operation, CancellationToken cancellation)
        {
            return WinRtOperation.WaitAsync(operation, cancellation).GetAwaiter().GetResult();
        }
    }
}
