using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Hermes.Desktop
{
    internal sealed class MusicMemory
    {
        private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("Hermes.saved.music.1");
        private readonly string file;
        private readonly List<Song> entries = new List<Song>();
        private sealed class Song
        {
            internal DateTime When;
            // At most one explicit save per time band, across today and yesterday only.
            // This keeps a repeat save from erasing last night's result.
            internal readonly List<DateTime> Recent = new List<DateTime>();
            internal string Title, Artist;
            internal string Description { get { return Title + (Artist.Length == 0 ? "" : " by " + Artist); } }
        }

        internal MusicMemory(string folder)
        {
            file = Path.Combine(folder, "saved-music.bin");
            if (!File.Exists(file)) return;
            if (new FileInfo(file).Length > 131072) throw new InvalidDataException();
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser);
            foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n'))
            {
                string[] fields = line.Split('\t');
                if (fields.Length != 3 || entries.Count >= 50) throw new InvalidDataException();
                var song = new Song { Title = fields[1], Artist = fields[2] };
                foreach (string stamp in fields[0].Split(','))
                {
                    DateTime when;
                    if (song.Recent.Count >= 6 || !DateTime.TryParseExact(stamp, "o", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out when)) throw new InvalidDataException();
                    song.Recent.Add(when);
                }
                song.When = song.Recent[0];
                entries.Add(song);
            }
        }

        internal IEnumerable<string> Artists { get { return entries.Select(x => x.Artist).Where(s => s.Length > 0); } }

        private void Write()
        {
            if (entries.Count == 0) { File.Delete(file); return; }
            string plain = string.Join("\n", entries.Select(s => string.Join(",", s.Recent.Select(t => t.ToString("o", CultureInfo.InvariantCulture))) + "\t" + s.Title + "\t" + s.Artist));
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Purpose, DataProtectionScope.CurrentUser);
            string pending = file + "." + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    stream.Write(bytes, 0, bytes.Length);
                if (File.Exists(file)) File.Replace(pending, file, null);
                else File.Move(pending, file);
            }
            finally { File.Delete(pending); }
        }

        private static string Clean(string value)
        {
            string text = Regex.Replace(value ?? "", @"[\p{C}\s]+", " ").Trim();
            return text.Length <= 240 ? text : text.Substring(0, 240);
        }

        internal string Save(string title, string artist, DateTime now)
        {
            var song = new Song { Title = Clean(title), Artist = Clean(artist), When = now.ToUniversalTime() };
            if (song.Title.Length == 0) return "Windows isn't showing a track. Play a song, then say \u201cSave that song\u201d.";
            var previous = entries.FirstOrDefault(s => s.Title.Equals(song.Title, StringComparison.OrdinalIgnoreCase) &&
                s.Artist.Equals(song.Artist, StringComparison.OrdinalIgnoreCase));
            DateTime yesterday = song.When.ToLocalTime().Date.AddDays(-1);
            song.Recent.Add(song.When);
            if (previous != null)
            {
                foreach (var stamp in previous.Recent)
                {
                    if (stamp >= song.When || stamp.ToLocalTime() < yesterday || song.Recent.Any(t => Band(t) == Band(stamp))) continue;
                    song.Recent.Add(stamp);
                }
                entries.Remove(previous);
            }
            foreach (var entry in entries)
                entry.Recent.RemoveAll(t => t != entry.When && t.ToLocalTime() < yesterday);
            entries.Insert(0, song);
            if (entries.Count > 50) entries.RemoveAt(50);
            Write();
            return "Saved " + song.Description + ".";
        }

        internal string SavedTitle(int index)
        {
            return index > 0 && index <= entries.Count ? entries[index - 1].Description : null;
        }

        internal string Forget(int index)
        {
            if (index <= 0 || index > entries.Count) return "I can't find that number. Try \u201cShow my saved songs\u201d.";
            var song = entries[index - 1];
            entries.RemoveAt(index - 1);
            Write();
            return "Removed " + song.Description + " from saved songs.";
        }

        private static DateTime Band(DateTime utc)
        {
            var time = utc.ToLocalTime();
            return time.Date.AddHours(time.Hour < 6 ? 0 : time.Hour < 18 ? 6 : 18);
        }

        internal string List(DateTime localNow, bool night, bool latest)
        {
            return List(localNow, night ? "last night" : "", latest);
        }

        internal string List(DateTime localNow, string period, bool latest)
        {
            bool night = period == "last night";
            DateTime start = night ? localNow.Date.AddHours(-6) :
                period == "yesterday" ? localNow.Date.AddDays(-1) : localNow.Date;
            DateTime end = start.AddHours(night ? 12 : 24);
            var songs = entries.Select((s,index) => new {
                    Song = s, Number = index + 1,
                    Time = period.Length == 0 ? s.When : s.Recent.FirstOrDefault(t =>
                        t.ToLocalTime() >= start && t.ToLocalTime() < end && t.ToLocalTime() <= localNow)
                }).Where(x => x.Time != default(DateTime)).OrderByDescending(x => x.Time).Take(latest ? 1 : 50).ToArray();
            if (songs.Length == 0) return period.Length > 0 ? "You didn't save any songs " + period + "." :
                "No saved songs yet. Say \u201cSave that song\u201d while it plays.";
            return (period.Length > 0 ? "Saved " + period : "Saved songs") + "\n" +
                string.Join("\n", songs.Select(s => s.Number + ". " + s.Song.Description + "   \u00b7   " +
                    s.Time.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.GetCultureInfo("en-GB"))));
        }
    }
}
