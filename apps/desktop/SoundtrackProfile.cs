using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Desktop
{
    // Only catalogue IDs, ratings and menu selections are stored in this file,
    // including the active soundtrack scene for "another track" requests.
    internal sealed class SoundtrackProfile
    {
        internal const string FileName = "soundtrack.dat", Pending = "soundtrack.pending";
        private static readonly byte[] Purpose = Encoding.ASCII.GetBytes("HERMES/soundtrack/v1");
        internal static readonly string[] Services = { "No service", "Spotify", "YouTube Music", "YouTube" };
        internal static readonly string[] Styles = { "Any style", "Soulful rap", "R&B", "Instrumental", "Electronic", "Indie" };
        internal static readonly string[] Scenes = { "For me", "Focus", "Wind down", "Workout", "Driving", "Lift my mood", "Late night" };
        private static readonly string[] cues = { "", "focus|study|studying|work|working|draw|drawing|coding|concentrate|concentration|revision|reading|read",
            "relax|relaxing|mellow|chill|calm|calming|stressed|unwind|wind down|quiet",
            "gym|training|workout|work out|working out|run|running|exercise|energetic|pump me up",
            "drive|driving|road trip|commute|car", "upbeat|happy|cheer me up|pick me up|lift my mood|feeling down",
            "late night|late at night|after dark|evening|tonight|night time" };
        internal sealed class Track
        {
            internal readonly string Id, Title, Artist, Reason, Scenes;
            internal readonly int Style;
            internal Track(string id, string title, string artist, int style, string scenes, string reason)
            {
                Id = id; Title = title; Artist = artist; Style = style; Scenes = scenes; Reason = reason;
            }
            internal bool Fits(int scene) { return scene == 0 || Scenes.Contains(scene.ToString()); }
        }

        // Stable keys, so rearranging or extending the catalogue preserves ratings.
        private static readonly Track[] Tracks = {
            new Track("kick","Kick, Push","Lupe Fiasco",1,"245","A relaxed groove and a story worth following."),
            new Track("light","The Light","Common",1,"2456","A warm soul sample keeps the pace unhurried."),
            new Track("world","The World Is Yours","Nas",1,"146","That looping piano settles into a wonderfully steady rhythm."),
            new Track("heart","Heart of the City (Ain’t No Love)","Jay-Z",1,"345","A huge soul hook with a little more bite."),
            new Track("touch","Touch the Sky","Kanye West",1,"345","Those horns should put a spring in your step."),
            new Track("electric","Electric Relaxation","A Tribe Called Quest",1,"126","A mellow bass line that leaves room to think."),
            new Track("you","Get You","Daniel Caesar",2,"26","Soft vocals and plenty of space in the arrangement."),
            new Track("best","Best Part","Daniel Caesar and H.E.R.",2,"126","An acoustic duet for a quieter stretch."),
            new Track("doo","Doo Wop (That Thing)","Lauryn Hill",2,"345","A crisp beat and an irresistible chorus."),
            new Track("pink","Pink + White","Frank Ocean",2,"246","Warm strings and a gently swaying rhythm."),
            new Track("on","On & On","Erykah Badu",2,"125","A laid-back groove that never quite stands still."),
            new Track("back","Back on 74","Jungle",2,"345","Light harmonies over a lively bass line."),
            new Track("air","1/1","Brian Eno",3,"126","Sparse piano leaves your attention free."),
            new Track("snow","Near Light","Ólafur Arnalds",3,"126","Delicate strings build slowly without vocals."),
            new Track("gold","Your Hand in Mine","Explosions in the Sky",3,"145","Instrumental guitars gather momentum gradually."),
            new Track("time","Time","Hans Zimmer",3,"134","A steady build from quiet piano to a sweeping finish."),
            new Track("epic","The Ecstasy of Gold","Ennio Morricone",3,"345","An orchestral build with a soaring wordless vocal."),
            new Track("aruarian","Aruarian Dance","Nujabes",3,"1246","A light guitar loop over unhurried drums."),
            new Track("day","Dayvan Cowboy","Boards of Canada",4,"1246","A wide, floating sound that opens into a rolling beat."),
            new Track("awake","Awake","Tycho",4,"1245","Bright guitar and a clean pulse, with no lyrics to compete with."),
            new Track("roy","Roygbiv","Boards of Canada",4,"125","A short, warm synth loop that slips into the background."),
            new Track("genesis","Genesis","Justice",4,"34","A forceful opening and a heavy electronic pulse."),
            new Track("veridis","Veridis Quo","Daft Punk",4,"126","A measured, repeating melody for quieter hours."),
            new Track("harder","Harder, Better, Faster, Stronger","Daft Punk",4,"345","A clipped beat that practically keeps count for you."),
            new Track("dream","Space Song","Beach House",5,"26","Dreamy guitars and a slow, drifting chorus."),
            new Track("intro","Intro","The xx",5,"146","A restrained guitar pattern gives you a little forward motion."),
            new Track("liszt","Lisztomania","Phoenix",5,"345","A bouncing rhythm and a bright chorus."),
            new Track("sweet","Sweet Disposition","The Temper Trap",5,"2456","Wide guitars and a patient build make this a fine travelling companion."),
            new Track("dog","Dog Days Are Over","Florence + the Machine",5,"345","The percussion and vocals build to quite a release."),
            new Track("holocene","Holocene","Bon Iver",5,"126","Layered acoustic textures keep things gentle.")
        };
        internal static readonly string[] Artists = new[] { "No favourite" }.Concat(Tracks.Select(t => t.Artist).Distinct().OrderBy(a => a)).ToArray();
        private readonly List<string> recent = new List<string>();
        private readonly Dictionary<string, int> ratings = new Dictionary<string, int>();
        internal int Service, Style, Scene;
        internal string Favourite = Artists[0];
        internal Track Last { get { return Tracks.FirstOrDefault(t => t.Id == recent.FirstOrDefault()); } }
        internal int Rating { get { return Last == null || !ratings.ContainsKey(Last.Id) ? 0 : ratings[Last.Id]; } }
        internal void Rate(int value)
        {
            if (Last == null) return;
            if (value == 0) ratings.Remove(Last.Id);
            else ratings[Last.Id] = Math.Sign(value);
        }
        internal void Reset()
        {
            ratings.Clear(); recent.Clear(); Style = Scene = 0; Favourite = Artists[0];
        }
        private int Score(Track candidate)
        {
            int score = candidate.Artist == Favourite ? 10 : 0;
            if (savedArtists.Contains(candidate.Artist)) score += 5;
            if (Style != 0 && candidate.Style == Style) score += 6;
            foreach (var prior in Tracks)
            {
                int vote;
                if (ratings.TryGetValue(prior.Id, out vote))
                    score += vote * ((prior.Style == candidate.Style ? 2 : 0) + (prior.Artist == candidate.Artist ? 4 : 0));
            }
            return score;
        }
        internal void Select(Track track)
        {
            recent.Remove(track.Id);
            recent.Insert(0, track.Id);
            if (recent.Count > 8) recent.RemoveAt(8);
        }

        internal Track Pick(int scene) { return PickMany(scene, 1, 0).FirstOrDefault(); }

        internal List<Track> PickMany(int scene, int count, int style)
        {
            Scene = scene;
            // Take each title just once, even for lists longer than the recent history.
            var pool = Tracks.Where(t => t.Fits(scene) && (style == 0 || style == t.Style)
                && (!ratings.ContainsKey(t.Id) || ratings[t.Id] > 0)).ToList();
            var picks = new List<Track>();
            // Keep the previous batch's priority stable while filling this one.
            var previous = new List<string>(recent);
            while (picks.Count < count && pool.Count > 0)
            {
                var track = pool.OrderByDescending(t => previous.Contains(t.Id) ? previous.IndexOf(t.Id) : int.MaxValue)
                    .ThenByDescending(Score)
                    .ThenBy(t => picks.Count(p => p.Artist == t.Artist))
                    .ThenBy(t => picks.Count(p => p.Style == t.Style)).First();
                if (count == 1 && track == Last) break;
                picks.Add(track);
                pool.Remove(track);
                Select(track);
            }
            return picks;
        }

        internal enum ActionKind { None, Pick, Another, Like, Dislike, Show }
        private static readonly string[] Numbers = { "some", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" };
        private static readonly Regex ListRequest = new Regex(
            @"^(?:recommend|suggest|give|pick|name|choose|find)(?: me)? (?<n>10|[1-9]|" + string.Join("|", Numbers) +
            @")(?: (?:good|great))?(?: (?<genre>soulful rap|rap|hip hop|r ?& ?b|r and b|rnb|instrumental|electronic|indie))? (?:songs?|tracks?)(?: for me)?(?: (?:to|for|while|whilst) (?<activity>.+))?$");

        internal static ActionKind Parse(string text, out int scene)
        {
            int count, style;
            return Parse(text, out scene, out count, out style);
        }

        internal static ActionKind Parse(string text, out int scene, out int count, out int style)
        {
            string q = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant()
                .Replace('’','\'').Replace('-', ' ').TrimEnd(' ','.','!','?'));
            scene = style = 0;
            count = 1;
            // Only claim complete requests. Leave artist comparisons, exclusions and other constraints to chat.
            var list = ListRequest.Match(q);
            if (list.Success)
            {
                string activity = list.Groups["activity"].Value;
                if (activity.Length > 0)
                {
                    for (int i = 1; i < cues.Length; i++)
                        if (Regex.IsMatch(activity, @"^(?:i )?(?:" + cues[i] + ")$")) { scene = i; break; }
                    if (scene == 0) return ActionKind.None;
                }
                string number = list.Groups["n"].Value;
                if (!int.TryParse(number, out count)) count = number == "some" ? 5 : Array.IndexOf(Numbers,number);
                string genre = list.Groups["genre"].Value;
                if (genre.Length > 0)
                    style = genre.EndsWith("rap") || genre == "hip hop" ? 1 :
                        genre.StartsWith("r") ? 2 : Array.FindIndex(Styles, s => s.Equals(genre, StringComparison.OrdinalIgnoreCase));
                return ActionKind.Pick;
            }
            if (Regex.IsMatch(q, @"^(?:open |show |edit )?(?:my |the )?(?:personal )?soundtrack settings$|^(?:find|search for|open) (?:that|the last) (?:track|song)$")) return ActionKind.Show;
            if (Regex.IsMatch(q, @"^(?:i (?:really )?(?:like|love|liked)|like) (?:that|this|the last) (?:track|song|pick)$")) return ActionKind.Like;
            if (Regex.IsMatch(q, @"^(?:i (?:dislike|hate|don't like|didn't like|do not like)|dislike) (?:that|this|the last) (?:track|song|pick)$")) return ActionKind.Dislike;
            if (Regex.IsMatch(q, @"^(?:(?:suggest|recommend|pick|give me|try) )?another (?:track|song|soundtrack|music pick)$")) return ActionKind.Another;
            if (Regex.IsMatch(q, @"\b(except|without|avoid|hate|dislike|no|not|clean|instrumental|latest|only|newest|christmas|songs|tracks|like|rap|hip hop|rnb|r&b|videos?|files?|images?|films?|movies?|playlists?)\b")) return ActionKind.None;
            bool specific = Regex.IsMatch(q, @"^(?:(?:recommend|suggest|pick|give me|choose|set) )?(?:a |my |the )?(?:personal )?soundtrack(?: for .+)?$");
            bool direct = Regex.IsMatch(q, @"^(?:what should i listen to|(?:choose|pick|recommend|give|suggest|find) (?:me )?(?:something to listen to|(?:some |a )?(?:music|song|track)))(?: .+)?$");
            if (!specific && !direct) return ActionKind.None;
            foreach (int i in new[] { 3, 4, 6, 2, 5, 1 })
                if (Regex.IsMatch(q, @"\b(?:" + cues[i] + @")\b")) { scene = i; break; }
            if (scene == 0 && !Regex.IsMatch(q, @"^(?:what should i listen to|.*\b(?:music|song|track|soundtrack|something to listen to)(?: for me)?)$")) return ActionKind.None;
            return ActionKind.Pick;
        }
        internal string SearchAddress()
        {
            if (Last == null || Service == 0) return null;
            string term = Uri.EscapeDataString(Last.Title + " " + Last.Artist);
            switch (Service)
            {
                case 1: return "https://open.spotify.com/search/" + term;
                case 2: return "https://music.youtube.com/search?q=" + term;
                case 3: return "https://www.youtube.com/results?search_query=" + term;
                default: return null;
            }
        }

        internal void Save(string folder)
        {
            var lines = new[] { "S1", Services[Service], Styles[Style], Favourite, Scenes[Scene],
                string.Join(",", recent), string.Join(",", ratings.Where(r => r.Value > 0).Select(r => r.Key)),
                string.Join(",", ratings.Where(r => r.Value < 0).Select(r => r.Key)) };
            byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(string.Join("\n", lines)), Purpose, DataProtectionScope.CurrentUser);
            string file = Path.Combine(folder, FileName), pending = Path.Combine(folder, Pending);
            // An interrupted write must never block the next save or replace
            // the complete encrypted profile with a partial pending record.
            File.Delete(pending);
            try
            {
                using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    output.Write(encrypted, 0, encrypted.Length);
                if (File.Exists(file)) File.Replace(pending, file, null);
                else File.Move(pending, file);
            }
            finally { File.Delete(pending); }
        }
        private readonly HashSet<string> savedArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static SoundtrackProfile Load(string folder)
        {
            var state = new SoundtrackProfile();
            try { state.savedArtists.UnionWith(new MusicMemory(folder).Artists); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is CryptographicException || ex is UnauthorizedAccessException || ex is InvalidDataException)) throw;
            }
            string file = Path.Combine(folder, FileName);
            if (!File.Exists(file)) return state;
            if (new FileInfo(file).Length > 8192) throw new InvalidDataException();
            byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser);
            string[] lines = Encoding.UTF8.GetString(plain).Split('\n');
            if (lines.Length != 8 || lines[0] != "S1") throw new InvalidDataException();
            state.Service = Math.Max(0, Array.IndexOf(Services, lines[1]));
            state.Style = Math.Max(0, Array.IndexOf(Styles, lines[2]));
            if (Artists.Contains(lines[3])) state.Favourite = lines[3];
            state.Scene = Math.Max(0, Array.IndexOf(Scenes, lines[4]));
            for (int i = 5; i < 8; i++)
                foreach (string key in lines[i].Split(',').Distinct().Where(id => Tracks.Any(t => t.Id == id)))
                {
                    if (i == 5) { if (state.recent.Count < 8) state.recent.Add(key); }
                    else state.ratings[key] = i == 6 ? 1 : -1;
                }
            return state;
        }
    }
}
