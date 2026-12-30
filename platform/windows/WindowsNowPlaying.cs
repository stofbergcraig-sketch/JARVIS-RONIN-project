using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;

namespace Hermes.Platform
{
    internal enum PlaybackAction { Previous, Play, Pause, Next, Seek }

    internal sealed class PlaybackTimeline
    {
        private readonly TimeSpan position;
        private readonly DateTimeOffset updated;
        internal readonly TimeSpan Start, End, MinimumSeek, MaximumSeek;
        private readonly double rate;

        internal PlaybackTimeline(TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updated,
            TimeSpan minimumSeek, TimeSpan maximumSeek, double rate)
        {
            Start = start;
            End = end;
            this.position = position;
            this.updated = updated;
            MinimumSeek = minimumSeek;
            MaximumSeek = maximumSeek;
            this.rate = rate >= .1 && rate <= 16 ? rate : 1;
        }

        internal TimeSpan Position(DateTimeOffset now, bool playing)
        {
            double ticks = position.Ticks;
            if (playing && updated != default(DateTimeOffset) && now >= updated)
                ticks += (now - updated).Ticks * rate;
            if (ticks <= Start.Ticks) return Start;
            if (HasDuration && ticks >= End.Ticks) return End;
            return ticks >= long.MaxValue ? TimeSpan.MaxValue : TimeSpan.FromTicks((long)ticks);
        }

        internal bool HasDuration { get { return End > Start; } }
        internal bool HasSeekRange { get { return HasDuration && MaximumSeek > MinimumSeek; } }

        internal TimeSpan Target(int percent)
        {
            double ticks = Start.Ticks + (End.Ticks - (double)Start.Ticks) * Math.Max(0, Math.Min(100, percent)) / 100;
            if (ticks <= MinimumSeek.Ticks) return MinimumSeek;
            return ticks >= MaximumSeek.Ticks ? MaximumSeek : TimeSpan.FromTicks((long)ticks);
        }
    }

    internal sealed class NowPlayingDetails
    {
        internal readonly string Title, Artist;
        internal readonly byte[] Artwork;

        internal NowPlayingDetails(string title, string artist, byte[] artwork)
        {
            Title = title;
            Artist = artist;
            Artwork = artwork;
        }
    }

    internal sealed class WindowsNowPlaying : IDisposable
    {
        private const int ArtworkLimit = 1024 * 1024;
        private GlobalSystemMediaTransportControlsSessionManager manager;
        private GlobalSystemMediaTransportControlsSession watched;
        internal event Action<bool> Changed;

        internal async Task StartAsync(CancellationToken cancellation)
        {
            var owner = await WinRtOperation.WaitAsync(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), cancellation);
            cancellation.ThrowIfCancellationRequested();
            manager = owner;
            manager.CurrentSessionChanged += SessionChanged;
        }

        internal GlobalSystemMediaTransportControlsSession Current()
        {
            if (manager == null) return null;
            var next = manager.GetCurrentSession();
            if (ReferenceEquals(next, watched)) return next;
            Unwatch();
            watched = next;
            if (watched != null)
            {
                watched.MediaPropertiesChanged += DetailsChanged;
                watched.PlaybackInfoChanged += PlaybackChanged;
                watched.TimelinePropertiesChanged += TimelineChanged;
            }
            return next;
        }

        internal static PlaybackTimeline Timeline(GlobalSystemMediaTransportControlsSession session,
            GlobalSystemMediaTransportControlsSessionPlaybackInfo info)
        {
            var timeline = session.GetTimelineProperties();
            return timeline == null ? null : new PlaybackTimeline(timeline.StartTime, timeline.EndTime,
                timeline.Position, timeline.LastUpdatedTime, timeline.MinSeekTime, timeline.MaxSeekTime,
                info == null ? 1 : info.PlaybackRate ?? 1);
        }

        internal static async Task<NowPlayingDetails> ReadDetailsAsync(GlobalSystemMediaTransportControlsSession session,
            CancellationToken cancellation)
        {
            var details = await WinRtOperation.WaitAsync(session.TryGetMediaPropertiesAsync(), cancellation);
            if (details == null) return null;
            byte[] artwork = null;
            if (details.Thumbnail != null)
            {
                try
                {
                    using (var stream = await WinRtOperation.WaitAsync(details.Thumbnail.OpenReadAsync(), cancellation))
                    {
                        if (stream != null && stream.Size > 0 && stream.Size <= ArtworkLimit)
                        {
                            using (var reader = new Windows.Storage.Streams.DataReader(stream))
                            {
                                uint size = (uint)stream.Size;
                                if (await WinRtOperation.WaitAsync<uint>(reader.LoadAsync(size), cancellation, 700) == size)
                                {
                                    artwork = new byte[size];
                                    reader.ReadBytes(artwork);
                                }
                            }
                        }
                    }
                }
                catch (Exception error)
                {
                    if (!IsUnavailable(error)) throw;
                }
            }
            return new NowPlayingDetails(Label(details.Title), Label(details.Artist), artwork);
        }

        internal async Task<bool> ApplyAsync(GlobalSystemMediaTransportControlsSession expected,
            PlaybackAction action, int percent, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (expected == null || manager == null || !ReferenceEquals(expected, manager.GetCurrentSession())) return false;
            var info = expected.GetPlaybackInfo();
            var controls = info == null ? null : info.Controls;
            if (controls == null) return false;
            IAsyncOperation<bool> operation;
            switch (action)
            {
                case PlaybackAction.Previous: operation = controls.IsPreviousEnabled ? expected.TrySkipPreviousAsync() : null; break;
                case PlaybackAction.Play:
                    if (info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) return true;
                    operation = controls.IsPlayEnabled ? expected.TryPlayAsync() :
                        (controls.IsPlayPauseToggleEnabled ? expected.TryTogglePlayPauseAsync() : null);
                    break;
                case PlaybackAction.Pause:
                    if (info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) return true;
                    operation = controls.IsPauseEnabled ? expected.TryPauseAsync() :
                        (controls.IsPlayPauseToggleEnabled ? expected.TryTogglePlayPauseAsync() : null);
                    break;
                case PlaybackAction.Next: operation = controls.IsNextEnabled ? expected.TrySkipNextAsync() : null; break;
                case PlaybackAction.Seek:
                    var timeline = Timeline(expected, info);
                    operation = controls.IsPlaybackPositionEnabled && timeline != null && timeline.HasSeekRange
                        ? expected.TryChangePlaybackPositionAsync(timeline.Target(percent).Ticks) : null;
                    break;
                default: return false;
            }
            return operation != null && await WinRtOperation.WaitAsync(operation, cancellation);
        }

        private static string Label(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var safe = new System.Text.StringBuilder();
            for (int i = 0; i < Math.Min(value.Length, 150); i++)
                if (!char.IsControl(value[i])) safe.Append(value[i]);
            return safe.ToString().Trim();
        }

        internal static bool IsUnavailable(Exception error)
        {
            return error is ExternalException || error is InvalidOperationException ||
                error is UnauthorizedAccessException || error is OperationCanceledException ||
                error is IOException || error is NotSupportedException || error is TimeoutException;
        }

        private void SessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs e) { Notify(true); }
        private void DetailsChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs e) { Notify(true); }
        private void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs e) { Notify(false); }
        private void TimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs e) { Notify(false); }

        private void Notify(bool metadata)
        {
            var handler = Changed;
            if (handler != null) handler(metadata);
        }

        private void Unwatch()
        {
            if (watched == null) return;
            watched.MediaPropertiesChanged -= DetailsChanged;
            watched.PlaybackInfoChanged -= PlaybackChanged;
            watched.TimelinePropertiesChanged -= TimelineChanged;
            watched = null;
        }

        public void Dispose()
        {
            Unwatch();
            if (manager != null) manager.CurrentSessionChanged -= SessionChanged;
            manager = null;
        }
    }
}
