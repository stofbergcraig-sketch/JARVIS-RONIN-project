using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Platform;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Hermes.Desktop
{
    internal sealed class Caption
    {
        internal TimeSpan Start;
        internal string Line;
        private static readonly Regex Timing = new Regex(
            @"^(?:(\d{1,2}):)?([0-5]\d):([0-5]\d)[,.](\d{3})\s+-->\s+\d", RegexOptions.CultureInvariant);
        internal static List<Caption> Parse(string source)
        {
            // Share decoding of tags, escapes and cue times with the pinned overlay.
            // Older lecture exports sometimes omit end times or use a single digit
            // for hours. These are still useful for search, never playback sync.
            if(source.Length>2*1024*1024 || source.IndexOf('\0')>=0)throw new InvalidDataException("Use shorter captions.");
            try
            {
                var track=Hermes.Core.CaptionTrack.Parse(source,source.TrimStart('\uFEFF').StartsWith("WEBVTT",StringComparison.Ordinal));
                if(track.Lines.Length<=15000)
                    return track.Lines.Select(c=>new Caption{Start=TimeSpan.FromMilliseconds(c.Start),Line=c.Words}).ToList();
            }
            catch(InvalidDataException) { }
            var cues = new List<Caption>();
            foreach (var block in Regex.Split(source.Replace("\r", "").Trim(), @"\n[ \t]*\n+"))
            {
                if (block.Length > 4000 || cues.Count >= 15000) throw new InvalidDataException("Use shorter captions.");
                var lines = block.Split('\n');
                int index = Array.FindIndex(lines, line => Timing.IsMatch(line.Trim()));
                if (index < 0 || index >= lines.Length - 1) continue;
                var match = Timing.Match(lines[index].Trim());
                var start = TimeSpan.FromHours(match.Groups[1].Success ? int.Parse(match.Groups[1].Value) : 0)
                    + new TimeSpan(0, 0, int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value), int.Parse(match.Groups[4].Value));
                if (start.TotalHours >= 24) throw new InvalidDataException("Choose a video under a day long.");
                string text = Regex.Replace(String.Join(" ", lines.Skip(index+1)), "<[^>]{1,150}>", "").Trim();
                if (text.Length > 0) cues.Add(new Caption { Start = start, Line = text });
            }
            return cues;
        }

        internal static IEnumerable<Caption> Search(IList<Caption> entries, string phrase)
        {
            phrase = phrase.Trim();
            for (int i = 0; i < entries.Count; i++)
            {
                var line = entries[i].Line;
                if (line.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0) yield return entries[i];
                else if (i+1 < entries.Count && entries[i+1].Start >= entries[i].Start &&
                    entries[i+1].Start - entries[i].Start <= TimeSpan.FromSeconds(10))
                {
                    string joined = line + " " + entries[i+1].Line;
                    int index = joined.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
                    if (index >= 0 && index < line.Length) yield return new Caption { Start = entries[i].Start, Line = joined };
                }
            }
        }

        public override string ToString() { return Start.ToString(@"hh\:mm\:ss") + "   " + Line; }
    }

    internal sealed class LectureSearch : Form
    {
        private readonly WebView2 viewer;
        private readonly ListBox results;
        private readonly TextBox query;
        private readonly Label status;
        private List<Caption> cues = new List<Caption>();
        private LocalPaths video;
        private Uri address;
        internal LectureSearch(string profile, Color surface, Color ink, Color accent)
        {
            Text = RoninIdentity.Display + " · Search a lecture";
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            HandleCreated += delegate { MainWindow.ApplyDarkFrame(Handle); };
            Load += delegate { WindowEntrance.FitOwnedDialog(this); };
            BackColor = surface; ForeColor = ink;
            MinimumSize = new Size(580, 430);
            Size = new Size(860, 670);
            Font = new Font("Segoe UI", 10);
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 4, Padding = new Padding(12) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,60));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,40));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var open = new DesktopButton { Text = "Video + captions", AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = ink };
            var jump = new DesktopButton { Text = "Jump", AutoSize = true, FlatStyle = FlatStyle.Flat };
            var sound = new HermesCheckBox { Text = "Sound", AutoSize = true, Enabled = false, Anchor = AnchorStyles.Left };
            query = new TextBox { Dock = DockStyle.Fill, MaxLength = 100, AccessibleName = "Find a spoken phrase", BackColor = surface, ForeColor = ink };
            viewer = new WebView2 { Dock = DockStyle.Fill, CreationProperties = new CoreWebView2CreationProperties {
                UserDataFolder = Program.ValidateDataDirectory(Path.Combine(profile,"LecturePlayer")), IsInPrivateModeEnabled = true } };
            results = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, BackColor = surface, ForeColor = ink, AccessibleName = "Caption matches" };
            status = new Label { Text = "Choose a local MP4 or WebM and an SRT or VTT transcript. Playback starts muted.", AutoSize = true };
            PlannerStyle.Field(query);
            PlannerStyle.Field(results);
            PanelStyle.Action(open);
            PanelStyle.Action(jump);
            grid.Controls.Add(open,0,0); grid.Controls.Add(new SettingsField(query,true),1,0); grid.Controls.Add(jump,2,0);
            grid.Controls.Add(sound,3,0);
            grid.Controls.Add(viewer,0,1); grid.SetColumnSpan(viewer,4);
            grid.Controls.Add(results,0,2); grid.SetColumnSpan(results,4);
            grid.Controls.Add(status,0,3); grid.SetColumnSpan(status,4);
            Controls.Add(grid);
            ResumeLayout(true);
            open.Click += delegate { LoadPair(); };
            query.TextChanged += delegate { FindPhrase(); };
            jump.Click += delegate { Seek(); };
            results.DoubleClick += delegate { Seek(); };
            AcceptButton = jump;
            open.Enabled = false;
            Shown += async delegate {
                try
                {
                    await viewer.EnsureCoreWebView2Async(null);
                    if (IsDisposed) return;
                    var engine = viewer.CoreWebView2;
                    engine.IsMuted = true;
                    sound.CheckedChanged += delegate { if (!viewer.IsDisposed) engine.IsMuted = !sound.Checked; };
                    engine.NavigationStarting += delegate { sound.Checked = false; };
                    sound.Enabled = true;
                    engine.Settings.AreHostObjectsAllowed = engine.Settings.IsWebMessageEnabled = false;
                    engine.Settings.AreDevToolsEnabled = engine.Settings.AreDefaultContextMenusEnabled = false;
                    engine.PermissionRequested += (s,e) => e.State = CoreWebView2PermissionState.Deny;
                    engine.LaunchingExternalUriScheme += (s,e) => e.Cancel = true;
                    engine.FrameNavigationStarting += (s,e) => e.Cancel = true;
                    engine.DownloadStarting += (s,e) => e.Cancel = true;
                    engine.NewWindowRequested += (s,e) => e.Handled = true;
                    engine.NavigationStarting += (s,e) => {
                        Uri next;
                        e.Cancel = address == null || !Uri.TryCreate(e.Uri,UriKind.Absolute,out next) || !next.IsFile || next != address;
                    };
                    viewer.AllowExternalDrop = false;
                    open.Enabled = true;
                }
                catch (Exception) { if (!IsDisposed) status.Text = "Local playback requires WebView2."; }
            };
            Disposed += delegate { if (video != null) video.Dispose(); };
        }

        private void LoadPair()
        {
            using (var file = new OpenFileDialog { Filter = "Local video|*.mp4;*.webm", Title = "Choose video" })
            using (var captions = new OpenFileDialog { Filter = "Subtitles|*.srt;*.vtt", Title = "Choose captions" })
            {
                if (file.ShowDialog(this) != DialogResult.OK || captions.ShowDialog(this) != DialogResult.OK) return;
                LoadPair(file.FileName, captions.FileName);
            }
        }

        internal void LoadPair(string videoPath, string captionsPath)
        {
                try
                {
                    if (!Regex.IsMatch(videoPath, @"\.(mp4|webm)$",RegexOptions.IgnoreCase) ||
                        !Regex.IsMatch(captionsPath, @"\.(srt|vtt)$",RegexOptions.IgnoreCase)) throw new InvalidDataException();
                    List<Caption> parsed;
                    using (var captionPath = new LocalPaths(captionsPath,false))
                    using (var stream = File.OpenRead(captionPath.Pathname))
                    using (var reader = new StreamReader(stream))
                    {
                        if (stream.Length > 2*1024*1024) throw new InvalidDataException();
                        parsed = Caption.Parse(reader.ReadToEnd());
                        if (parsed.Count == 0) throw new InvalidDataException();
                    }
                    var pinned = new LocalPaths(videoPath,false);
                    if (video != null) video.Dispose();
                    video = pinned;
                    address = new Uri(pinned.Pathname);
                    viewer.CoreWebView2.Navigate(address.AbsoluteUri);
                    cues = parsed;
                    FindPhrase();
                }
                catch (Exception) { status.Text = "Choose a local MP4 or WebM and readable captions under 2 MB."; }
        }
        private void FindPhrase()
        {
            results.BeginUpdate();
            results.Items.Clear();
            results.Items.AddRange(Caption.Search(cues, query.Text).Take(251).ToArray());
            results.EndUpdate();
            if (results.Items.Count > 0) results.SelectedIndex = 0;
            status.Text = results.Items.Count > 250 ? "Showing first 251. Narrow the search." : results.Items.Count + " caption matches";
        }
        private async void Seek()
        {
            var cue = results.SelectedItem as Caption;
            if (cue == null || address == null || viewer.Source != address) return;
            try
            {
                string seconds = cue.Start.TotalSeconds.ToString(CultureInfo.InvariantCulture);
                string result = await viewer.ExecuteScriptAsync("(()=>{const v=document.querySelector('video');if(!v||!v.readyState||v.duration<"+seconds+")return false;v.pause();v.currentTime="+seconds+";return Math.abs(v.currentTime-"+seconds+")<0.2})()");
                if (!IsDisposed) status.Text = result == "true" ? "Paused at " + cue.Start + " · use the player to continue." : "Video is still loading or the caption is outside it.";
            }
            catch (Exception) { if (!IsDisposed) status.Text = "The player could not seek to that time."; }
        }
    }
}
