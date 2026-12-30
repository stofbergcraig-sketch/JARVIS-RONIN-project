using System;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Desktop
{
    // A direct question gets just the existing daily forecast. Never attach the
    // agenda, headlines, coordinates or a saved conversation to a location query.
    internal static class DailyWeather
    {
        static readonly Regex Ask=new Regex(
            @"\A(?:(?:what(?:'s| is| will)|how(?:'s| is)|tell me|give me|read me|check|get(?: me)?|show(?: me)?) )?"+
            @"(?:the |my )?(?:today'?s )?(?:weather(?: forecast)?|forecast)(?: be)?(?: (?:looking )?like)?"+
            @"(?: for today| today)?(?: (?:in|for|at) (?<place>[\p{L}][\p{L}'-]*(?: [\p{L}][\p{L}'-]*){0,4}?(?:, (?:uk|gb|england|scotland|wales|northern ireland|united kingdom|great britain))?))?(?: today)?\z");
        static readonly Regex NotPlace=new Regex(@"\b(?:and|or|then|from|at|to|in|near|here|there|like|this|that|your|my|me|home|work|address|location|place|today|tonight|tomorrow|yesterday|next|week|morning|afternoon|evening|monday|tuesday|wednesday|thursday|friday|saturday|sunday|open|send|search|email|show|read|please|password|secret|key|pin|token|save|close|delete|is|be|will)\b");
        internal static bool Request(string text,out string town)
        {
            town=null;
            if(String.IsNullOrWhiteSpace(text)||text.Length>140)return false;
            string q=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant()
                .Replace('’','\'').TrimEnd(' ','.','?','!'));
            var match=Ask.Match(q);
            if(!match.Success)return false;
            var place=match.Groups["place"].Value;
            if(place.Length>52 || NotPlace.IsMatch(place))return false;
            town=place;
            return true;
        }
    }
}
