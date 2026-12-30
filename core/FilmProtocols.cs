using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal enum FilmProtocol
    {
        None, Home, HomeTune, Tune, Systems, SuitUp, StandDown, Assemble, Briefing, Impact, Party, EndParty, Help
    }

    internal static class FilmProtocols
    {
        // The homecoming is an active command, never an alternate wake phrase.
        internal const string HomeWake = "wake up daddy's home";
        private static readonly Dictionary<string, FilmProtocol> Commands =
            new Dictionary<string, FilmProtocol>(StringComparer.OrdinalIgnoreCase) {
                { HomeWake, FilmProtocol.HomeTune },
                { "wake up daddy is home", FilmProtocol.HomeTune },
                { "play a tune", FilmProtocol.Tune },
                { "daddy's home", FilmProtocol.Home },
                { "run a systems check", FilmProtocol.Systems },
                { "systems report", FilmProtocol.Systems },
                { "suit up", FilmProtocol.SuitUp },
                { "bring up the hud", FilmProtocol.SuitUp },
                { "stand down", FilmProtocol.StandDown },
                { "drop the hud", FilmProtocol.StandDown },
                { "avengers assemble", FilmProtocol.Assemble },
                { "mission briefing", FilmProtocol.Briefing },
                { "give me a mission briefing", FilmProtocol.Briefing },
                { "give me a sitrep", FilmProtocol.Briefing },
                { "time to impact", FilmProtocol.Impact },
                { "house party protocol", FilmProtocol.Party },
                { "initiate house party protocol", FilmProtocol.Party },
                { "end house party protocol", FilmProtocol.EndParty },
                { "party's over", FilmProtocol.EndParty },
                { "list protocols", FilmProtocol.Help },
                { "show me the protocols", FilmProtocol.Help }
            };

        internal static IEnumerable<string> WakeCommands { get { return Commands.Keys; } }

        internal static FilmProtocol Match(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength)
                return FilmProtocol.None;
            string phrase = Regex.Replace(text.ToLowerInvariant().Replace('’', '\''), @"[\s,.!?]+", " ").Trim();
            phrase = Regex.Replace(phrase, @"^(?:hey )?ronin ", "");
            phrase = Regex.Replace(phrase, @"^please | please$", "");
            phrase = phrase.Replace("daddys home", "daddy's home").Replace("partys over", "party's over");
            FilmProtocol result;
            return Commands.TryGetValue(phrase, out result) ? result : FilmProtocol.None;
        }
    }
}
