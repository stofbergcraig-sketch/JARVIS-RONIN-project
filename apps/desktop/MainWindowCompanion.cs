using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private bool movieMode;
        private ToolStripMenuItem movieItem;
        private Timer filmTimer;
        private string filmTitle;
        private readonly System.Diagnostics.Stopwatch filmElapsed = new System.Diagnostics.Stopwatch();

        private long FilmRemaining
        {
            get { return filmTimer == null ? 0 : Math.Max(0, filmTimer.Interval - filmElapsed.ElapsedMilliseconds); }
        }

        private void StartFilmTimer(int milliseconds)
        {
            if (filmTimer != null) filmTimer.Dispose();
            filmTimer = new Timer { Interval = milliseconds };
            filmTimer.Tick += delegate(object sender, EventArgs args) {
                if (ReferenceEquals(sender, filmTimer)) SetMovieMode(false, 0);
            };
            filmElapsed.Restart();
            filmTimer.Start();
        }

        private string MovieStatus()
        {
            if (!movieMode) return "Movie mode is off.";
            if (filmTimer == null) return "Movie mode is on without a timer. Say \u201cMovie mode off\u201d to finish.";
            int left = (int)Math.Ceiling(FilmRemaining / 60000d);
            return "Movie mode is on. " + (left <= 1 ? "About a minute" : left + " minutes") + " left.";
        }
        private bool QuietSpeech { get { return movieMode || mute.Checked; } }
        private bool QuietNotifications { get { return movieMode || FocusQuiet; } }

        private void SetMovieMode(bool enabled, int minutes)
        {
            if (filmTimer != null) { filmTimer.Dispose(); filmTimer = null; }
            filmElapsed.Reset();
            movieMode = enabled;
            filmTitle = null;
            if (movieItem != null) movieItem.Checked = enabled;
            if (voice != null) voice.SetSoundMuted(QuietSpeech);
            if (enabled)
            {
                paceSpeech = false;
                if (minutes > 0) StartFilmTimer(minutes * 60000);
                else CheckMovieEnd();
            }
            RefreshActivityLabel();
            UpdateActions();
        }

        private void CheckMovieEnd()
        {
            if (!movieMode || filmTimer != null || mediaTimeline == null || !mediaTimeline.HasDuration ||
                mediaTimeline.End - mediaTimeline.Start < TimeSpan.FromMinutes(20) || string.IsNullOrEmpty(songTitle)) return;
            if (mediaPlaying && filmTitle == null) filmTitle = songTitle;
            if (!mediaPlaying && songTitle == filmTitle &&
                mediaTimeline.End - mediaTimeline.Position(DateTimeOffset.UtcNow, false) <= TimeSpan.FromSeconds(1))
                SetMovieMode(false, 0);
        }

        private string MovieCommand(string phrase)
        {
            if (Regex.IsMatch(phrase, @"^(?:(?:end|stop|disable|exit|leave|turn off) (?:movie|film) mode|(?:movie|film) mode off|(?:the )?(?:film|movie)(?:'s| is) (?:over|finished|done))$"))
            {
                SetMovieMode(false, 0);
                return "Movie mode off. Your usual settings are back.";
            }
            if (Regex.IsMatch(phrase, @"^(?:is (?:movie|film) mode (?:on|active|enabled)|(?:movie|film) mode status|how (?:long|much time)(?: is|'s)? (?:left|remaining) (?:in|on) (?:movie|film) mode)$"))
                return MovieStatus();
            var extension = Regex.Match(phrase, @"^(?:extend (?:movie|film) mode by (?<span>.{1,66})|add (?<span>.{1,66}) to (?:movie|film) mode)$");
            if (extension.Success)
            {
                long remaining = FilmRemaining;
                if (remaining == 0) return "No movie timer is running. Try \u201cMovie mode for 30 minutes\u201d.";
                int extra;
                if (!LocalIntents.TryModeMinutes(extension.Groups["span"].Value, out extra) ||
                    remaining + extra * 60000L > 12 * 3600000L)
                    return "Choose whole minutes with up to 12 hours remaining. Your timer is unchanged.";
                StartFilmTimer((int)remaining + extra * 60000);
                return MovieStatus();
            }
            var match = Regex.Match(phrase, @"^(?:(?:(?:start|enable|enter|turn on) )?(?:movie|film) mode(?: on)?|(?:i'm|i am) watching a (?:film|movie))(?: for (.{1,66}))?$");
            if (!match.Success) return null;
            int mins = 0;
            if (match.Groups[1].Success && !LocalIntents.TryModeMinutes(match.Groups[1].Value, out mins))
                return "Choose a whole number of minutes up to 12 hours. Try \u201cMovie mode for an hour and a half\u201d.";
            if (movieMode && mins == 0) return MovieStatus();
            SetMovieMode(true, mins);
            return "Movie mode on" + (mins == 0 ? "" : " for " + mins + (mins == 1 ? " minute" : " minutes")) +
                ". Silent replies and reminders in chat. Say \u201cMovie mode off\u201d to finish.";
        }

        private string SongCommand(string phrase)
        {
            bool save = Regex.IsMatch(phrase, @"^(?:save|remember|bookmark) (?:(?:the current|this|that|the) (?:song|track)|what's playing)(?: to (?:my )?(?:music|saved songs))?$");
            var period = Regex.Match(phrase, @" (today|yesterday|last night)$");
            string query = period.Success ? phrase.Substring(0,period.Index) : phrase;
            bool list = Regex.IsMatch(query, @"^(?:(?:show|list|read)(?: me)? )?(?:my )?(?:saved songs|saved tracks|music memory|saved music)$|^what (?:songs?|tracks?) (?:did i|have i) (?:save|saved|like|liked)$|^what(?:'s| was| is) (?:that|the) (?:song|track) i (?:liked|saved)$");
            var remove = Regex.Match(phrase, @"^(?:forget|remove|delete) (?:my )?(?:(?:last|latest) saved (?:song|track)|saved (?:song|track) (?:number )?([a-z-]+(?: [a-z]+)?|[0-9]{1,3}))$");
            if (!save && !list && !remove.Success) return null;
            try
            {
                var library = new MusicMemory(assistant.DataDirectory);
                if (save) return library.Save(songTitle, songArtist, DateTime.UtcNow);
                if (remove.Success)
                {
                    int index = 1;
                    if (remove.Groups[1].Success && !LocalIntents.TrySpokenNumber(remove.Groups[1].Value, out index))
                        return "Use the number shown in your saved songs.";
                    string title = library.SavedTitle(index);
                    if (title != null && !SanityCheck.Confirm(this, "Remove song",
                        "This removes “" + title + "” and its saved times from " + RoninIdentity.Display + ". Your music files stay untouched.",
                        "Cancel to keep the bookmark. Ask me to show your saved songs to check the list."))
                        return "I kept your saved song.";
                    return library.Forget(index);
                }
                return library.List(DateTime.Now, period.Groups[1].Value, Regex.IsMatch(query, @"^what.*\b(song|track)\b"));
            }
            catch (Exception error)
            {
                if (!(error is CryptographicException || error is UnauthorizedAccessException || error is IOException || error is InvalidDataException)) throw;
                return "I couldn't access your saved songs. Check the local profile.";
            }
        }

        private bool TryCompanion(string text, CommandSource source, bool fromComposer)
        {
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('.', '?', '!').ToLowerInvariant().Replace('\u2019', (char)39));
            phrase = Regex.Replace(phrase, @"^(?:(?:hey )?" + RoninIdentity.Key + @"[, ]+)?(?:please )?(?:(?:can|could|would) you (?:please )?)?", "");
            string reply = FocusCommand(phrase) ?? MovieCommand(phrase) ?? SongCommand(phrase) ?? WatchCommand(phrase);
            string assignment = null;
            if (Regex.IsMatch(phrase, @"^(?:what am i missing (?:from|in) (?:my|this|the) (?:assignment|draft|coursework)|(?:show|list)(?: me)? (?:the )?missing (?:criteria|requirements))$"))
                assignment = CheckAssignmentPair(phrase, true);
            else if (Regex.IsMatch(phrase, @"^(?:assignment checker|(?:check|review|assess|compare) (?:my |this |the )?(?:assignment|work|draft|coursework)(?: against (?:the |my )?(?:assignment )?(?:brief|rubric|criteria))?(?: with (?:file (?:one|two|1|2)|first|second) as (?:the |my )?brief)?)$"))
                assignment = CheckAssignmentPair(phrase, false);
            if (Regex.IsMatch(phrase, @"^(?:about " + RoninIdentity.Key + @"|what can you do(?: for me)?|show (?:me )?(?:your |the )?(?:features|command guide|commands)|open (?:the )?feature guide)$"))
            {
                if (fromComposer) command.Clear();
                BeginInvoke(new Action(() => { if (!closing && Visible) ShowAbout(); }));
                return true;
            }
            string target, term;
            if (SiteWatch.Parse(text, out target, out term))
            {
                if (fromComposer) command.Clear();
                ShowSiteWatch(target, term);
                return true;
            }
            if (reply == null && assignment == null) return false;
            if (fromComposer) command.Clear();
            Append("You", text, ink);
            workQuestion = null;
            if (assignment != null)
            {
                ReportFileText(assignment, !movieMode && ShouldReadAttachment(source),
                    ScreenInUse ? ReplySource.Screen : ReplySource.File);
                return true;
            }
            // Read the result first. Long written evidence and saved libraries stay easy to skim.
            int newline = reply.IndexOf('\n');
            if (newline > 0 && reply.Length > 600 && !QuietSpeech && voice != null && ShouldReadAttachment(source))
            {
                ReportAttachment(reply, false);
                voice.ReadAnswer(reply.StartsWith("Saved ", StringComparison.Ordinal) ?
                    string.Join(" ", reply.Split('\n').Take(4)) : reply.Substring(0, newline));
            }
            else ReportAttachment(reply, !movieMode && ShouldReadAttachment(source));
            return true;
        }

        private void AddCompanionMenu(ToolStripItemCollection media)
        {
            movieItem = new ToolStripMenuItem("Movie mode");
            movieItem.Click += delegate { SetMovieMode(!movieMode, 0); };
            media.Add("Saved songs", null, delegate { Submit("Show my saved songs"); });
            media.Add(new ToolStripSeparator());
            media.Add(movieItem);
            Disposed += delegate { if (filmTimer != null) filmTimer.Dispose(); };
        }
    }
}
