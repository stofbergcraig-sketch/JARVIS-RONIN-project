using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Windows.Media.Control;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Panel mediaPill;
        private PictureBox mediaArt;
        private Label mediaTitle, mediaTime;
        private string mediaSpokenTitle, songArtist, songTitle;
        internal static string TrackDescription(string title, string artist)
        {
            if (string.IsNullOrWhiteSpace(title)) return "";
            return string.IsNullOrWhiteSpace(artist) ? title : title + " by " + artist;
        }
        private Button mediaPrevious, mediaPlay, mediaNext, mediaReact;
        private OrbVolumeSlider mediaSeek, mediaVolume;
        private ToolTip mediaHelp;
        private System.Windows.Forms.Timer mediaClock;
        private WindowsNowPlaying nowPlaying;
        private CancellationTokenSource mediaLifetime;
        private GlobalSystemMediaTransportControlsSession mediaSession;
        private PlaybackTimeline mediaTimeline;
        private bool mediaPlaying, mediaStarted, mediaVisible, mediaRefreshing, mediaActing, layingOutMedia;
        // The header can resize continuously while the player stays at its capped width.
        // Cache only this layout, invalidating on every DPI, font and time-width change.
        private Size mediaLayoutSize;
        private int mediaLayoutDpi, mediaLayoutClock;
        private int mediaDirty, mediaNeedsDetails, mediaPostPending;

        // Draw and measure the same single line, even if Windows text scaling
        // differs from monitor DPI. A wrapping Label clips the second line.
        private sealed class MediaLine : Label
        {
            internal const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
            protected override void OnPaint(PaintEventArgs e)
            {
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, Flags);
            }
        }

        private void InitializeMediaPill()
        {
            mediaPill = new MediaPillSurface { Name = "NowPlaying", AccessibleName = "Windows now playing",
                Margin = new Padding(2, 1, 2, 2), BackColor = Color.Transparent, Anchor = AnchorStyles.Left,
                Visible = false, TabStop = false };
            mediaArt = new PictureBox { Name = "NowPlayingArtwork", AccessibleName = "Cover artwork",
                BackColor = Color.Transparent, SizeMode = PictureBoxSizeMode.Zoom, TabStop = false };
            mediaTitle = new MediaLine { Font = new Font(Font.FontFamily, 8, FontStyle.Bold), ForeColor = ink };
            mediaTitle.Name = "NowPlayingTitle";
            mediaTitle.BackColor = Color.Transparent;
            mediaTitle.UseMnemonic = false;
            mediaTitle.Dock = DockStyle.None;
            mediaTitle.TabStop = false;
            mediaTime = new MediaLine { Font = new Font(Font.FontFamily, 7), ForeColor = subdued };
            mediaTime.BackColor = Color.Transparent;
            mediaTime.Name = "NowPlayingTime";
            mediaTime.Dock = DockStyle.None;
            mediaTime.TabStop = false;
            mediaSeek = new OrbVolumeSlider { Name = "NowPlayingSeek", AccessibleName = "Playback position", Cursor = null,
                BackColor = surface };
            mediaSeek.Committed += () => ApplyMediaAction(PlaybackAction.Seek, mediaSeek.Level);
            mediaPrevious = MediaButton("◂", "Previous track", () => ApplyMediaAction(PlaybackAction.Previous));
            mediaPlay = MediaButton("▶", "Play", () => ApplyMediaAction(mediaPlaying ? PlaybackAction.Pause : PlaybackAction.Play));
            mediaNext = MediaButton("▸", "Next track", () => ApplyMediaAction(PlaybackAction.Next));
            mediaVolume = new OrbVolumeSlider { Name = "NowPlayingOutput", AccessibleName = "Windows output volume", Cursor = null,
                AccessibleDescription = "Whole Windows output. Approve volume changes in Settings, Local tools.",
                BackColor = surface };
            mediaVolume.Enabled = false;
            mediaVolume.Committed += delegate { if (nowPlaying != null && !closing) QueueOutput(mediaVolume.Level, false, null); };
            mediaReact = MediaButton("♪", "React to music", () => SetMusicReaction(musicReaction == null));
            var targets = new Control[] { mediaSeek, mediaPrevious, mediaPlay, mediaNext, mediaVolume, mediaReact };
            for (int i = 0; i < targets.Length; i++) targets[i].TabIndex = i;
            mediaPill.Controls.AddRange(new Control[] { mediaArt, mediaTitle, mediaTime, mediaSeek,
                mediaPrevious, mediaPlay, mediaNext, mediaVolume, mediaReact });
            foreach (Control item in new Control[] { mediaPill, mediaArt, mediaTitle, mediaTime })
                item.MouseDown += DragMiniPlayer;
            mediaHelp = new ToolTip();
            mediaHelp.SetToolTip(mediaVolume, "Windows output volume · managed in Local tools");
            mediaHelp.SetToolTip(mediaSeek, "Seek when supported by the player");
            mediaHelp.SetToolTip(mediaPrevious, "Previous track");
            mediaHelp.SetToolTip(mediaNext, "Next track");
            UpdateMediaReactionButton();

            header.RowCount = 3;
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            header.Controls.Add(mediaPill, 0, 2);
            header.SetColumnSpan(mediaPill, 7);
            mediaClock = new System.Windows.Forms.Timer { Interval = 500 };
            mediaClock.Tick += delegate { PaintMediaTime(); };
            Shown += delegate { mediaStarted = true; CheckMediaVisibility(null, EventArgs.Empty); };
            VisibleChanged += CheckMediaVisibility;
            Resize += CheckMediaVisibility;
            header.VisibleChanged += CheckMediaVisibility;
            header.SizeChanged += delegate { SizeMediaPill(); };
            mediaPill.DpiChangedAfterParent += delegate { mediaLayoutSize = Size.Empty; SizeMediaPill(); };
            mediaTitle.FontChanged += delegate { mediaLayoutSize = Size.Empty; SizeMediaPill(); };
            mediaTime.FontChanged += delegate { mediaLayoutSize = Size.Empty; SizeMediaPill(); };
            Disposed += delegate
            {
                StopMediaObservation();
                mediaClock.Dispose();
                mediaHelp.Dispose();
                ReplaceMediaArt(null);
            };
        }

        private Button MediaButton(string glyph, string name, Action click)
        {
            var button = MakeButton(glyph, false);
            ((DesktopButton)button).MediaTransport = true;
            button.Name = "Media" + name.Replace(" ", "");
            button.AccessibleName = name;
            button.Dock = DockStyle.None;
            button.Click += delegate { click(); };
            return button;
        }

        private void UpdateMediaReactionButton()
        {
            if (mediaReact == null || mediaHelp == null) return;
            bool active = musicReaction != null;
            string text = active ? "Stop reacting to music" : "React to music";
            mediaReact.AccessibleName = text;
            mediaReact.ForeColor = active ? accent : ink;
            mediaHelp.SetToolTip(mediaReact, text);
        }

        private void UpdateMediaPillLayout()
        {
            if (mediaPill == null) return;
            mediaPill.Visible = mediaVisible;
            SizeMediaPill();
        }

        private void SizeMediaPill()
        {
            if (layingOutMedia || closing || IsDisposed) return;
            layingOutMedia = true;
            try
            {
                int extra = 0;
                bool inline = mediaVisible && !compact && header.ClientSize.Width >= ScalePixels(1020);
                int playerWidth = inline ? ScalePixels(394) : 0;
                int identity = 100;
                int activity = 100 - identity;
                if (header.ColumnStyles[0].SizeType != SizeType.Percent ||
                    header.ColumnStyles[0].Width != identity || header.ColumnStyles[1].Width != playerWidth ||
                    header.ColumnStyles[2].Width != activity || header.GetRow(mediaPill) != (inline ? 0 : 2))
                {
                    header.SuspendLayout();
                    try
                    {
                        header.ColumnStyles[0].SizeType = SizeType.Percent;
                        header.ColumnStyles[0].Width = identity;
                        header.ColumnStyles[1].SizeType = SizeType.Absolute;
                        header.ColumnStyles[1].Width = playerWidth;
                        header.ColumnStyles[2].Width = activity;
                        header.SetColumnSpan(mediaPill, inline ? 1 : 7);
                        header.SetCellPosition(mediaPill, inline ? new TableLayoutPanelCellPosition(1,0) : new TableLayoutPanelCellPosition(0,2));
                        mediaPill.Anchor = compact || inline ? AnchorStyles.None : AnchorStyles.Left;
                    }
                    finally { header.ResumeLayout(true); }
                }
                if (mediaVisible)
                {
                    int available = (inline ? playerWidth : header.ClientSize.Width - header.Padding.Horizontal) - mediaPill.Margin.Horizontal;
                    int width = Math.Min(ScalePixels(compact ? 396 : 384), Math.Max(1, available));
                    int clock = MediaTimeWidthKey(mediaTime.Text);
                    if (width != mediaLayoutSize.Width || mediaLayoutSize != mediaPill.Size ||
                        mediaLayoutDpi != DeviceDpi || mediaLayoutClock != clock)
                    {
                        mediaPill.SuspendLayout();
                        try
                        {
                            mediaLayoutSize = new Size(width, LayoutMediaContent(width, clock));
                            mediaLayoutClock = clock;
                            mediaLayoutDpi = DeviceDpi;
                        }
                        finally { mediaPill.ResumeLayout(true); }
                    }
                    if (!inline) extra = mediaLayoutSize.Height + mediaPill.Margin.Vertical;
                }
                if (header.RowStyles[2].Height != extra) header.RowStyles[2].Height = extra;
                int headerHeight = Math.Max(HeaderBaseHeight, inline ? mediaLayoutSize.Height + mediaPill.Margin.Vertical + header.Padding.Vertical : 0) + extra;
                if (root.RowStyles[0].Height != headerHeight) root.RowStyles[0].Height = headerHeight;
            }
            finally { layingOutMedia = false; }
        }

        private int LayoutMediaContent(int width, int clockLength)
        {
            int inset = ScalePixels(8), gap = ScalePixels(4);
            int art = ScalePixels(32), target = ScalePixels(28), volume = ScalePixels(52);
            int usable = Math.Max(1, width - 2 * inset);
            int preferredControls = 4 * target + volume + 4 * gap;
            string clockSample = clockLength == 5 ? "88:88" : new string('8', clockLength - 6) + ":88:88";
            int clockWidth, titleHeight, timeHeight;
            using (var graphics = mediaPill.CreateGraphics())
            {
                clockWidth = TextRenderer.MeasureText(graphics, clockSample, mediaTime.Font).Width;
                titleHeight = MediaTextHeight(graphics, mediaTitle);
                timeHeight = MediaTextHeight(graphics, mediaTime);
            }
            int preferredText = Math.Max(ScalePixels(104), clockWidth + ScalePixels(45));
            bool stacked = usable < art + 2 * gap + preferredText + preferredControls;
            int infoHeight = Math.Max(art, titleHeight + timeHeight);
            int pillHeight = 2 * inset + infoHeight + (stacked ? gap + target : 0);
            mediaPill.Size = new Size(width, pillHeight);

            int artworkWidth = Math.Min(art, usable);
            mediaArt.SetBounds(inset, inset + (infoHeight - art) / 2, artworkWidth, art);
            int textLeft = inset + artworkWidth + gap;
            int textWidth = Math.Max(0, width - inset - textLeft - (stacked ? 0 : gap + preferredControls));
            int titleTop = inset + (infoHeight - titleHeight - timeHeight) / 2;
            mediaTitle.SetBounds(textLeft, titleTop, textWidth, titleHeight);
            int timeWidth = Math.Min(textWidth, clockWidth);
            mediaTime.SetBounds(textLeft, titleTop + titleHeight, timeWidth, timeHeight);
            int seekHeight = Math.Min(ScalePixels(18), timeHeight);
            int seekGap = Math.Min(gap, textWidth - timeWidth);
            mediaSeek.SetBounds(textLeft + timeWidth + seekGap, mediaTime.Top + (timeHeight - seekHeight) / 2,
                textWidth - timeWidth - seekGap, seekHeight);

            int controlsLeft = width - inset - preferredControls;
            int controlsTop = inset + (infoHeight - target) / 2;
            if (stacked)
            {
                controlsLeft = inset;
                controlsTop = inset + infoHeight + gap;
                target = Math.Min(target, Math.Max(1, (usable - volume - 4 * gap) / 4));
            }
            var transport = new[] { mediaPrevious, mediaPlay, mediaNext };
            foreach (var control in transport)
            {
                control.SetBounds(controlsLeft, controlsTop, target, ScalePixels(28));
                controlsLeft += target + gap;
            }
            int volumeHeight = ScalePixels(20);
            mediaVolume.SetBounds(controlsLeft, controlsTop + (ScalePixels(28) - volumeHeight) / 2, volume, volumeHeight);
            mediaReact.SetBounds(controlsLeft + volume + gap, controlsTop, target, ScalePixels(28));
            return pillHeight;
        }

        private int MediaTextHeight(Graphics graphics, Label label)
        {
            return Math.Max(label.Font.Height, TextRenderer.MeasureText(graphics, "Hg 09:59", label.Font,
                    new Size(int.MaxValue, int.MaxValue), MediaLine.Flags).Height) + ScalePixels(4);
        }

        private async void CheckMediaVisibility(object sender, EventArgs e)
        {
            if (Hermes.Platform.VoicePolicy.Isolated || !mediaStarted || closing || IsDisposed) return;
            if (!Visible || (!header.Visible && !orbActive) || WindowState == FormWindowState.Minimized)
            {
                StopMediaObservation();
                SetMediaPillVisible(false);
                return;
            }
            // Keep track metadata available for hands-free queries in orb-only mode.
            // The hidden progress slider needs no half-second updates.
            if (mediaLifetime != null)
            {
                mediaClock.Enabled = !orbActive && mediaPlaying && mediaTimeline != null && mediaVisible;
                return;
            }
            var lifetime = new CancellationTokenSource();
            var observer = new WindowsNowPlaying();
            mediaLifetime = lifetime;
            nowPlaying = observer;
            observer.Changed += PostMediaRefresh;
            try
            {
                await observer.StartAsync(lifetime.Token);
                if (ReferenceEquals(observer, nowPlaying)) PostMediaRefresh(true);
            }
            catch (Exception error)
            {
                if (!WindowsNowPlaying.IsUnavailable(error)) throw;
                if (ReferenceEquals(observer, nowPlaying)) StopMediaObservation();
            }
        }

        private void StopMediaObservation()
        {
            if (mediaClock != null) mediaClock.Stop();
            if (mediaLifetime != null) { mediaLifetime.Cancel(); mediaLifetime.Dispose(); mediaLifetime = null; }
            if (nowPlaying != null) { nowPlaying.Changed -= PostMediaRefresh; nowPlaying.Dispose(); nowPlaying = null; }
            mediaSession = null;
            mediaSpokenTitle = songArtist = songTitle = null;
            mediaTimeline = null;
            mediaPlaying = mediaRefreshing = mediaActing = false;
            SyncMediaMotion();
            if (mediaArt != null) ReplaceMediaArt(null);
            Interlocked.Exchange(ref mediaDirty, 0);
            Interlocked.Exchange(ref mediaNeedsDetails, 0);
        }

        private void SetMediaPillVisible(bool value)
        {
            if (mediaVisible == value) return;
            mediaVisible = value;
            UpdateMediaPillLayout();
        }

        private void PostMediaRefresh(bool details)
        {
            if (details) Interlocked.Exchange(ref mediaNeedsDetails, 1);
            Interlocked.Exchange(ref mediaDirty, 1);
            if (Interlocked.Exchange(ref mediaPostPending, 1) != 0) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    Interlocked.Exchange(ref mediaPostPending, 0);
                    RefreshMedia();
                }));
            }
            catch (InvalidOperationException) { Interlocked.Exchange(ref mediaPostPending, 0); }
        }

        private async void RefreshMedia()
        {
            if (mediaRefreshing || nowPlaying == null || closing || Interlocked.Exchange(ref mediaDirty, 0) == 0) return;
            mediaRefreshing = true;
            var observer = nowPlaying;
            var cancellation = mediaLifetime.Token;
            try
            {
                var player = observer.Current();
                bool readDetails = Interlocked.Exchange(ref mediaNeedsDetails, 0) != 0;
                bool newPlayer = !ReferenceEquals(player, mediaSession);
                if (newPlayer || player == null)
                {
                    mediaSession = player;
                    mediaTimeline = null;
                    mediaPlaying = false;
                    SyncMediaMotion();
                    mediaHelp.SetToolTip(mediaTitle,null);
                    mediaClock.Stop();
                    SetMediaPillVisible(false);
                    mediaSpokenTitle = songArtist = songTitle = null;
                    mediaTitle.Text = "";
                    ReplaceMediaArt(null);
                    if (player == null) return;
                }
                if (newPlayer || readDetails)
                {
                    var details = await WindowsNowPlaying.ReadDetailsAsync(player, cancellation);
                    if (!ReferenceEquals(observer, nowPlaying)) return;
                    if (!ReferenceEquals(player, observer.Current())) { PostMediaRefresh(true); return; }
                    if (details == null || string.IsNullOrWhiteSpace(details.Title))
                    {
                        mediaTitle.Text = "";
                        mediaSpokenTitle = songArtist = songTitle = null;
                        mediaHelp.SetToolTip(mediaTitle, "");
                        ReplaceMediaArt(null);
                    }
                    else
                    {
                        songTitle = details.Title;
                        songArtist = details.Artist;
                        mediaSpokenTitle = TrackDescription(details.Title, details.Artist);
                        mediaTitle.Text = string.IsNullOrWhiteSpace(details.Artist) ? details.Title : details.Title + " · " + details.Artist;
                        mediaHelp.SetToolTip(mediaTitle, mediaTitle.Text);
                        ReplaceMediaArt(details.Artwork);
                    }
                    if (newPlayer) QueueOutput(null, false, null);
                }
                ApplyMediaPlayback(player, player.GetPlaybackInfo());
                SetMediaPillVisible(!string.IsNullOrWhiteSpace(mediaTitle.Text));
            }
            catch (Exception error)
            {
                if (!WindowsNowPlaying.IsUnavailable(error)) throw;
                if (ReferenceEquals(observer, nowPlaying))
                {
                    // Force a metadata retry on the next event even for the same player.
                    mediaSession = null;
                    mediaTimeline = null;
                    mediaPlaying = false;
                    SyncMediaMotion();
                    mediaClock.Stop();
                    mediaSpokenTitle = songArtist = songTitle = null;
                    mediaTitle.Text = "";
                    ReplaceMediaArt(null);
                    SetMediaPillVisible(false);
                }
            }
            finally
            {
                if (ReferenceEquals(observer, nowPlaying))
                {
                    mediaRefreshing = false;
                    if (Volatile.Read(ref mediaDirty) != 0) PostMediaRefresh(false);
                }
            }
        }

        private void ApplyMediaPlayback(GlobalSystemMediaTransportControlsSession player, GlobalSystemMediaTransportControlsSessionPlaybackInfo info)
        {
            var controls = info == null ? null : info.Controls;
            mediaPlaying = info != null && info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            SyncMediaMotion();
            mediaPlay.Text = mediaPlaying ? "Ⅱ" : "▶";
            mediaPlay.AccessibleName = mediaPlaying ? "Pause" : "Play";
            mediaHelp.SetToolTip(mediaPlay, mediaPlay.AccessibleName);
            mediaPlay.Enabled = !mediaActing && controls != null && (controls.IsPlayPauseToggleEnabled ||
                (mediaPlaying ? controls.IsPauseEnabled : controls.IsPlayEnabled));
            mediaPrevious.Enabled = !mediaActing && controls != null && controls.IsPreviousEnabled;
            mediaNext.Enabled = !mediaActing && controls != null && controls.IsNextEnabled;
            mediaTimeline = WindowsNowPlaying.Timeline(player, info);
            CheckMovieEnd();
            mediaSeek.Visible = mediaTimeline != null && mediaTimeline.HasDuration;
            mediaSeek.Enabled = !mediaActing && controls != null && controls.IsPlaybackPositionEnabled && mediaTimeline != null && mediaTimeline.HasSeekRange;
            PaintMediaTime();
            mediaClock.Enabled = !orbActive && mediaPlaying && mediaTimeline != null && !string.IsNullOrWhiteSpace(mediaTitle.Text);
        }

        private void PaintMediaTime()
        {
            if (mediaTimeline == null) { SetMediaTime(""); return; }
            TimeSpan elapsed = mediaTimeline.Position(DateTimeOffset.UtcNow, mediaPlaying) - mediaTimeline.Start;
            SetMediaTime(MediaTime(elapsed));
            if (mediaTimeline.HasDuration && !mediaSeek.IsDragging && !mediaActing)
                mediaSeek.Level = (int)Math.Round(elapsed.TotalSeconds * 100 / (mediaTimeline.End - mediaTimeline.Start).TotalSeconds);
        }

        private void SetMediaTime(string value)
        {
            bool changesWidth = MediaTimeWidthKey(mediaTime.Text) != MediaTimeWidthKey(value);
            mediaTime.Text = value;
            if (changesWidth) SizeMediaPill();
        }

        private static int MediaTimeWidthKey(string value)
        {
            return value.Length > 5 ? Math.Max(8, value.Length) : 5;
        }

        private static string MediaTime(TimeSpan value)
        {
            return value.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)value.TotalHours, value.Minutes, value.Seconds)
                : string.Format("{0}:{1:00}", value.Minutes, value.Seconds);
        }

        private async void ApplyMediaAction(PlaybackAction action, int percent = 0)
        {
            if (nowPlaying == null || mediaSession == null || mediaActing || closing) return;
            var observer = nowPlaying;
            mediaActing = true;
            try
            {
                if (!await observer.ApplyAsync(mediaSession, action, percent, mediaLifetime.Token) && ReferenceEquals(observer, nowPlaying))
                    ShowState("This player could not accept that control");
            }
            catch (Exception error)
            {
                if (!WindowsNowPlaying.IsUnavailable(error)) throw;
                if (ReferenceEquals(observer, nowPlaying)) ShowState("Windows media controls are unavailable");
            }
            finally
            {
                if (ReferenceEquals(observer, nowPlaying)) { mediaActing = false; PostMediaRefresh(false); }
            }
        }

        private void SyncMediaOutput(int level, bool muted)
        {
            if (mediaVolume == null || closing || IsDisposed) return;
            if (!mediaVolume.IsDragging) mediaVolume.Level = level;
            mediaVolume.Enabled = true;
            string status = "Windows output " + level + "%" + (muted ? " · muted" : "");
            mediaVolume.AccessibleDescription = status;
            mediaHelp.SetToolTip(mediaVolume, status);
        }

        private void DisableMediaOutput()
        {
            if (mediaVolume == null || closing || IsDisposed) return;
            mediaVolume.Enabled = false;
            mediaVolume.AccessibleDescription = "Check your output device and permission in Audio";
            mediaHelp.SetToolTip(mediaVolume, mediaVolume.AccessibleDescription);
        }

        private void ReplaceMediaArt(byte[] artwork)
        {
            var previous = mediaArt.Image;
            mediaArt.Image = null;
            if (previous != null) previous.Dispose();
            if (artwork == null) return;
            // A small compressed thumbnail can expand to many megabytes. Check
            // known dimensions before GDI+ validates the full image on the UI thread.
            var declared = OrbAttachment.ReadImageSize(artwork);
            if (declared.Width > 2048 || declared.Height > 2048 || declared.Height < -2048) return;
            try
            {
                using (var bytes = new MemoryStream(artwork))
                using (var original = Image.FromStream(bytes, false, true))
                {
                    if (original.Width > 2048 || original.Height > 2048) return;
                    int divisor = Math.Max(original.Width, original.Height);
                    mediaArt.Image = new Bitmap(original, Math.Max(1, 96 * original.Width / divisor),
                        Math.Max(1, 96 * original.Height / divisor));
                }
            }
            catch (ArgumentException) { }
            catch (ExternalException) { }
            catch (OutOfMemoryException) { }
        }

        private sealed class MediaPillSurface : Panel
        {
            internal MediaPillSurface()
            {
                SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw |
                    ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                base.OnPaintBackground(e);
                var area = Rectangle.Inflate(ClientRectangle, -1, -1);
                if (area.Height < 4 || area.Width < area.Height) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int corner = Math.Min(area.Height, Math.Max(4, 36 * DeviceDpi / 96));
                bool contrast = SystemInformation.HighContrast;
                using (var shape = new GraphicsPath())
                using (var fill = new SolidBrush(contrast ? SystemColors.Window : Paper.Control))
                using (var outline = new Pen(contrast ? SystemColors.WindowText : Paper.Edge))
                {
                    shape.AddArc(area.Left, area.Top, corner, corner, 180, 90);
                    shape.AddArc(area.Right - corner, area.Top, corner, corner, 270, 90);
                    shape.AddArc(area.Right - corner, area.Bottom - corner, corner, corner, 0, 90);
                    shape.AddArc(area.Left, area.Bottom - corner, corner, corner, 90, 90);
                    shape.CloseFigure();
                    e.Graphics.FillPath(fill, shape);
                    e.Graphics.DrawPath(outline, shape);
                }
            }
        }
    }
}
