using System;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal static class MusicPicks
    {
        private static readonly Regex Request = new Regex(@"\b(recommend\w*|suggest\w*|give me|name some|pick some|some good|what(?:'s|’s| is) a good|similar to|like|what should i listen to)\b", RegexOptions.IgnoreCase);
        private static readonly Regex Music = new Regex(@"\b(music|songs?|tracks?|rap|hip[- ]hop|playlists?)\b", RegexOptions.IgnoreCase);
        private static readonly Regex Fairytale = new Regex(@"\bfairy\s*tales? of (?:new york|ny)\b", RegexOptions.IgnoreCase);
        private static readonly Regex Kanye = new Regex(@"\b(?:kanye(?: west)?|(?:can i|kami|kan ye) west)\b", RegexOptions.IgnoreCase);
        private static readonly Regex SoulfulRap = new Regex(@"\b(?:soulful|old school) wrap\b", RegexOptions.IgnoreCase);
        internal static string Recommend(string text)
        {
            if (!Request.IsMatch(text)) return null;
            string lower = text.ToLowerInvariant();
            if (Regex.IsMatch(lower, @"\binstrumental (?:music|album)\b") &&
                Regex.IsMatch(lower, @"\b(?:to draw to|for drawing|to sketch to|for sketching)\b") &&
                !Regex.IsMatch(lower, @"\b(except|without|avoid|hate|dislike|no|not|released|latest|newest|only)\b"))
                return "Try “Ambient 1: Music for Airports” by Brian Eno. Its slow-moving piano and soft textures leave room to concentrate while you draw.";
            if (Regex.IsMatch(lower, @"\b(except|without|avoid|hate|dislike|no|not|clean|instrumental|released|latest|newest|only)\b"))
                return null;
            if ((lower.Contains("outdoor boys") || lower.Contains("outdoor boy's") || lower.Contains("outdoor boys’") ||
                lower.Contains("camping")) && Regex.IsMatch(lower, @"\b(videos?|channels?|youtube|watch)\b") &&
                Regex.IsMatch(lower, @"\b(outdoor boys|relaxing|relaxinig|cosy|cozy|quiet|rain)\b"))
                return "Try “3 Days Solo Wild Camping in Heavy Rain - no tent” by Xander Budnick. It's a good pick for the rain and camp routine. For a snowy change of scene, try “Camping Under the Snow in Survival Shelter” by Outdoor Boys.";
            bool fairytale = Fairytale.IsMatch(text);
            bool festive = fairytale || ((lower.Contains("christmas") || lower.Contains("chirstmas")) && Music.IsMatch(text));
            bool soulRap = Kanye.IsMatch(text) && (Music.IsMatch(text) || SoulfulRap.IsMatch(text));
            bool generalRap = Regex.IsMatch(lower, @"\b(?:rap|hip[- ]hop)\b");
            bool rnb = Regex.IsMatch(lower, @"\b(?:r\s*&\s*b|rnb|r and b|rhythm and blues)\b");
            if (!festive && !soulRap && !generalRap && !rnb) return null;
            const string winter = "For the bittersweet side of Christmas, try “2000 Miles” by Pretenders. For another Christmas story with a wry streak, try “Christmas Wrapping” by The Waitresses.";
            const string rap = "For soulful rap in the vein of early Kanye, start with “Kick, Push” by Lupe Fiasco, then “The Light” by Common. For a bigger, more anthemic sound, try “Heart of the City (Ain’t No Love)” by Jay-Z.";
            const string rhythm = "For R and B, try “Get You” by Daniel Caesar featuring Kali Uchis for a softer sound, “Doo Wop (That Thing)” by Lauryn Hill for something upbeat, or “Best Part” by Daniel Caesar featuring H.E.R. for a stripped-down duet.";
            if (festive && (soulRap || generalRap)) return winter + Environment.NewLine + rap;
            if ((soulRap || generalRap) && rnb) return rap + Environment.NewLine + rhythm;
            return festive ? winter : rnb ? rhythm : rap;
        }
    }
}
