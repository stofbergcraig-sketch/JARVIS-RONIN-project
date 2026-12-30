using System;
using System.Drawing;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Linq;
using System.Security.Cryptography;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private List<SoundtrackProfile.Track> songPicks;
        private SoundtrackProfile.Track selectedSong;
        private int songStyle;
        private string songListReply;
        private DateTime songExpiry;
        private bool FreshSongs { get { return songPicks != null && DateTime.UtcNow < songExpiry; } }

        private static string SongPhrase(string text)
        {
            return IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('.', '?', '!', ' ').ToLowerInvariant().Replace('’',(char)39));
        }

        // Retain catalogue objects, never infer a song from arbitrary chat or web text.
        private bool TryMusicFollowUp(string text, out string reply, out BraveVisit visit)
        {
            reply=null;
            visit=null;
            string q=SongPhrase(text);
            if (FreshSongs && Regex.IsMatch(q,@"^(?:repeat|list|show me|read)(?: those| the| these| your)? (?:songs|tracks|picks|recommendations)(?: again)?$"))
            {
                reply=songListReply;
                return true;
            }
            var match=Regex.Match(q,@"^(?<action>why(?: did you (?:pick|choose))?|tell me about|save|bookmark|i like|i love|like|dislike|i don't like|find|search for) " +
                @"(?:the )?(?:(?:song|track|pick) (?:number )?(?<number>\w+)|(?<order>first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|last) (?:one|song|track|pick)|(?<selected>that one))" +
                @"(?<search> on youtube(?: in brave)?)?$");
            if (!match.Success)
            {
                int scene;
                if (FreshSongs && !ThemeCommand.IsMatch(q) && !MoreSongs.IsMatch(q) &&
                    !Regex.IsMatch(q,@"^(?:hide|show|collapse|expand|minimise|minimize|restore|open) (?:my |the )?p\.? ?c\.? controls$") &&
                    SoundtrackProfile.Parse(text,out scene)==SoundtrackProfile.ActionKind.None)
                    songPicks=null;
                return false;
            }
            string action=match.Groups["action"].Value;
            bool search=action=="find" || action=="search for";
            if (search != match.Groups["search"].Success) return false;
            int number=0;
            if (match.Groups["number"].Success && !LocalIntents.TrySpokenNumber(match.Groups["number"].Value,out number)) return false;
            if (!FreshSongs)
            {
                if (!match.Groups["number"].Success) return false;
                reply="Ask me to recommend some songs first.";
                return true;
            }
            if (match.Groups["order"].Success)
            {
                string order=match.Groups["order"].Value;
                number=order=="last" ? songPicks.Count : Array.IndexOf("first second third fourth fifth sixth seventh eighth ninth tenth".Split(' '),order)+1;
            }
            if (match.Groups["selected"].Success) number=songPicks.IndexOf(selectedSong)+1;
            if (number < 1 || number > songPicks.Count)
            {
                reply="Which pick? Choose a number from 1 to "+songPicks.Count+".";
                return true;
            }
            var track = songPicks[number-1];
            selectedSong=track;
            if (search)
            {
                visit=BraveVisit.Parse("Open https://www.youtube.com/results?search_query="+Uri.EscapeDataString(track.Title+" "+track.Artist)+" in Brave",null);
                return visit!=null;
            }
            try
            {
                if (action=="save" || action=="bookmark")
                    reply=new MusicMemory(assistant.DataDirectory).Save(track.Title,track.Artist,DateTime.UtcNow);
                else if (action.StartsWith("why") || action=="tell me about")
                    reply="“"+track.Title+"” by "+track.Artist+". "+track.Reason;
                else
                {
                    bool like=action!="dislike" && action!="i don't like";
                    var profile=SoundtrackProfile.Load(assistant.DataDirectory);
                    profile.Select(track);
                    profile.Rate(like ? 1 : -1);
                    profile.Save(assistant.DataDirectory);
                    reply=like ? "I’ll favour more like “"+track.Title+"”." : "I’ll leave “"+track.Title+"” out of future picks.";
                }
            }
            catch (Exception e)
            {
                if (!Program.IsStorageError(e) && !(e is CryptographicException)) throw;
                reply="I couldn’t save the change to your music profile.";
            }
            return true;
        }

        private string BriefingTrack()
        {
            if (assistant == null) return "";
            try
            {
                // Read-only preview. The briefing never changes the feedback target.
                var track = SoundtrackProfile.Load(assistant.DataDirectory).Pick(5);
                return track == null ? "" : "For a lift this morning, try “" + track.Title + "” by " + track.Artist + ".";
            }
            catch (Exception e)
            {
                if (!Program.IsStorageError(e) && !(e is CryptographicException)) throw;
                return "";
            }
        }

        private static readonly Regex MoreSongs = new Regex(@"^(?:(?:give me|recommend|suggest) )?(?:(one|two|three|four|five|six|seven|eight|nine|ten|[1-9]|10) )?more(?: songs| tracks| like these)?$");

        private bool TrySoundtrack(string text, CommandSource source)
        {
            int scene, count, style;
            var action = SoundtrackProfile.Parse(text, out scene, out count, out style);
            if (assistant == null) return false;
            if (action == SoundtrackProfile.ActionKind.None && FreshSongs)
            {
                string more=SongPhrase(text);
                var extra=MoreSongs.Match(more);
                if (extra.Success)
                {
                    count=songPicks.Count;
                    if (extra.Groups[1].Success) LocalIntents.TrySpokenNumber(extra.Groups[1].Value,out count);
                    action=SoundtrackProfile.ActionKind.Another;
                }
            }
            if (action == SoundtrackProfile.ActionKind.None) return false;
            if (action == SoundtrackProfile.ActionKind.Another && FreshSongs) style=songStyle;
            if (action == SoundtrackProfile.ActionKind.Show)
            {
                ShowSoundtrackSettings();
                return true;
            }
            string reply;
            try
            {
                var profile = SoundtrackProfile.Load(assistant.DataDirectory);
                if (action == SoundtrackProfile.ActionKind.Like || action == SoundtrackProfile.ActionKind.Dislike)
                {
                    if (FreshSongs && songPicks.Count > 1 && selectedSong == null) reply = "Which song? Say “I like song two” or “Dislike song two”.";
                    else if (profile.Last == null) reply = "Ask for a soundtrack first, then rate my pick.";
                    else
                    {
                        bool like = action == SoundtrackProfile.ActionKind.Like;
                        if (FreshSongs && selectedSong != null) profile.Select(selectedSong);
                        profile.Rate(like ? 1 : -1);
                        profile.Save(assistant.DataDirectory);
                        reply = like ? "I’ll favour more like “" + profile.Last.Title + "”."
                            : "I’ll leave “" + profile.Last.Title + "” out of future picks.";
                    }
                }
                else
                {
                    songPicks = null;
                    var tracks = profile.PickMany(action == SoundtrackProfile.ActionKind.Another ? profile.Scene : scene, count, style);
                    if (tracks.Count == 0) reply = "I’ve run out of suitable tracks. Try a different mood.";
                    else
                    {
                        profile.Save(assistant.DataDirectory);
                        songPicks = tracks;
                        songStyle = style;
                        selectedSong = count == 1 ? tracks[0] : null;
                        songExpiry = DateTime.UtcNow.AddMinutes(5);
                        if (count == 1) reply = "Try “" + tracks[0].Title + "” by " + tracks[0].Artist + ". " + tracks[0].Reason;
                        else
                        {
                            reply = string.Join(Environment.NewLine, tracks.Select((t,i) => (i+1) + ". “" + t.Title + "” by " + t.Artist + "."));
                            if (tracks.Count < count) reply += Environment.NewLine + AddressLine("That’s all I have matching those preferences, sir.");
                        }
                        songListReply = reply;
                    }
                }
            }
            catch (Exception e)
            {
                if (!Program.IsStorageError(e) && !(e is CryptographicException)) throw;
                reply = "I couldn’t access the local soundtrack profile. No rating was saved.";
            }
            Append("You", text, ink);
            ReportLocalReply(reply,source);
            return true;
        }

        private ComboBox SoundtrackChoice(string name, string[] values, int selected)
        {
            var control = new SettingsChoice { AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat, Dock = DockStyle.Fill, BackColor = surface, ForeColor = ink,
                Margin = new Padding(3, 3, 3, 0) };
            HermesTheme.StyleChoice(control);
            control.Items.AddRange(values);
            control.SelectedIndex = selected;
            return control;
        }

        private void ShowSoundtrackSettings()
        {
            songPicks = null;
            if (assistant == null) { ShowState("Soundtrack unavailable"); return; }
            if (voice != null) { CancelVoice(); voice.SuspendWake(true); }
            try
            {
                string folder = assistant.DataDirectory;
                var profile = SoundtrackProfile.Load(folder);
                using (var form = UtilityWindow("Personal soundtrack", new Size(496, 443)))
                {
                    var grid = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 10, ColumnCount = 3 };
                    for (int i = 0; i < 3; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
                    foreach (int height in new[] { 33, 45, 38, 38, 38, 38, 43, 43, 60, 43 })
                        grid.RowStyles.Add(new RowStyle(SizeType.Percent, height));
                    Action<Control, int> full = (item, row) => { grid.Controls.Add(item, 0, row); grid.SetColumnSpan(item, 3); };
                    var title = MakeLabel(form,"", 13, FontStyle.Bold, ink, ContentAlignment.MiddleLeft);
                    var artist = MakeLabel(form,"", 10, FontStyle.Regular, subdued, ContentAlignment.MiddleLeft);
                    title.UseMnemonic = artist.UseMnemonic = false;
                    full(title, 0); full(artist, 1);
                    var choices = new[] {
                        SoundtrackChoice("Activity", SoundtrackProfile.Scenes, profile.Scene),
                        SoundtrackChoice("Preferred style", SoundtrackProfile.Styles, profile.Style),
                        SoundtrackChoice("Favourite artist", SoundtrackProfile.Artists, Array.IndexOf(SoundtrackProfile.Artists, profile.Favourite)),
                        SoundtrackChoice("Search service", SoundtrackProfile.Services, profile.Service)
                    };
                    for (int i = 0; i < choices.Length; i++)
                    {
                        grid.Controls.Add(MakeLabel(form,choices[i].AccessibleName, 10, FontStyle.Regular, ink, ContentAlignment.MiddleLeft), 0, i+2);
                        grid.Controls.Add(choices[i], 1, i+2);
                        grid.SetColumnSpan(choices[i], 2);
                    }
                    var pick = MakeButton("New pick", true);
                    var like = MakeButton("Like", false);
                    var dislike = MakeButton("Dislike", false);
                    var search = MakeButton("Search", false);
                    var note = MakeLabel(form,"Ask “Give me something to listen to whilst I work.” Search sends only the track and artist to your chosen service.",
                        9, FontStyle.Regular, subdued, ContentAlignment.MiddleLeft);
                    var reset = MakeButton("Reset taste", false);
                    var save = MakeButton("Save", true);
                    var close = MakeButton("Close", false);
                    grid.Controls.Add(pick,0,6); grid.Controls.Add(like,1,6); grid.Controls.Add(dislike,2,6);
                    full(search,7); full(note,8);
                    grid.Controls.Add(reset,0,9); grid.Controls.Add(save,1,9); grid.Controls.Add(close,2,9);
                    Action refresh = () => {
                        var track = profile.Last;
                        title.Text = track == null ? "Personal soundtrack" : track.Title;
                        artist.Text = track == null ? "Choose a mood, then select New pick." : track.Artist + "  ·  " + track.Reason;
                        like.Enabled = dislike.Enabled = track != null;
                        like.Text = profile.Rating == 1 ? "Undo like" : "Like";
                        dislike.Text = profile.Rating == -1 ? "Undo dislike" : "Dislike";
                        int service = choices[3].SelectedIndex;
                        search.Enabled = track != null && service > 0;
                        search.Text = service < 1 ? "Choose a service to search" : "Search " + SoundtrackProfile.Services[service] + " in browser";
                    };
                    Action<string> persist = description => {
                        profile.Scene = choices[0].SelectedIndex;
                        profile.Style = choices[1].SelectedIndex;
                        profile.Favourite = (string)choices[2].SelectedItem;
                        profile.Service = choices[3].SelectedIndex;
                        try { profile.Save(folder); note.Text = description; }
                        catch (Exception e)
                        {
                            if (!Program.IsStorageError(e) && !(e is CryptographicException)) throw;
                            note.Text = "Changes were not saved. Check the profile folder and try Save again.";
                        }
                        refresh();
                    };
                    choices[3].SelectedIndexChanged += delegate { refresh(); };
                    pick.Click += delegate {
                        profile.Style = choices[1].SelectedIndex;
                        profile.Favourite = (string)choices[2].SelectedItem;
                        var next = profile.Pick(choices[0].SelectedIndex);
                        persist(next == null ? "No other suitable picks. Try a different activity." :
                            "Saved on this PC. Say “I like that track”, “Dislike that song” or “Another track”.");
                    };
                    like.Click += delegate { profile.Rate(profile.Rating == 1 ? 0 : 1); persist("Rating and preferences saved."); };
                    dislike.Click += delegate { profile.Rate(profile.Rating == -1 ? 0 : -1); persist("Rating and preferences saved."); };
                    search.Click += delegate {
                        profile.Service = choices[3].SelectedIndex;
                        string url = profile.SearchAddress();
                        if (url != null)
                            note.Text = WorkShortcut.Open(url) ? "Search requested in your browser. Playback is up to you." : "Couldn’t open the browser.";
                    };
                    reset.Click += delegate {
                        if (!SanityCheck.Confirm(form, "Reset preferences", "This clears ratings, recent picks and favourite preferences on this PC.",
                            "Cancel and adjust individual favourites to keep your ratings.")) return;
                        profile.Reset();
                        choices[0].SelectedIndex = choices[1].SelectedIndex = choices[2].SelectedIndex = 0;
                        persist("Soundtrack preferences reset.");
                    };
                    save.Click += delegate { persist("Preferences saved on this PC."); };
                    close.DialogResult = DialogResult.Cancel;
                    form.CancelButton = close;
                    form.Controls.Add(grid);
                    refresh();
                    form.ResumeLayout(true);
                    form.ShowDialog(this);
                }
            }
            catch (Exception e)
            {
                if (!Program.IsStorageError(e) && !(e is CryptographicException)) throw;
                ReportAttachment("Soundtrack settings are unavailable on this PC.", false);
            }
            finally { if (voice != null) voice.SuspendWake(false); }
        }
    }
}
