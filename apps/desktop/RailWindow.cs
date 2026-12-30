using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Hermes.Desktop
{
    // Civil clock times for the GB board. No device location or address history.
    internal sealed class RailWindow
    {
        private readonly int start,end;
        internal readonly bool Today;
        private RailWindow(int first,int last,bool today){start=first;end=last;Today=today;}
        private static string Clock(int t)
        {
            return (t/60).ToString("00",CultureInfo.InvariantCulture)+":"+(t%60).ToString("00",CultureInfo.InvariantCulture);
        }
        internal string Query {get{return "&from_time="+Clock(start)+"&to_time="+Clock(end);}}
        internal string Span {get{return Clock(start)+" to "+Clock(end)+(Today?" today":"");}}
        internal bool Contains(DateTime local,DateTime date)
        {
            int minute=local.Hour*60+local.Minute;
            return minute>=start && minute<=end && (local.Date==date || (!Today && local.Date==date.AddDays(1)));
        }

        private const string Hours=@"(?:one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)";
        private const string SpokenHour=@"(?:"+Hours+@"|[0-9]{1,2})";
        private const string Value=@"(?:(?:half(?: past)?|quarter past) "+SpokenHour+@"|"+SpokenHour+@" (?:o'clock|fifteen|thirty|forty[- ]five)|"+Hours+@"|[0-9]{1,2}(?:[:. ]?[0-9]{2})?|noon|midnight)";
        private const string Suffix=@"(?: ?[ap]\.? ?m\.?)?";
        private static readonly Regex Times=new Regex(@"(?:^|,? )(?:(?:from|between) )?(?<start>"+Value+Suffix+@")(?: (?:to|until|till|and|through) | ?[-–] ?)(?<end>"+Value+Suffix+@")(?=,? |$)");
        private static readonly string[] Words="zero one two three four five six seven eight nine ten eleven twelve".Split(' ');

        private static int Minutes(string s,out char half)
        {
            half=' ';
            if(s=="midnight")return 0;
            if(s=="noon")return 720;
            var suffix=Regex.Match(s,@" ?(?<half>[ap])\.? ?m\.?$");
            if(suffix.Success)
            {
                half=suffix.Groups["half"].Value[0];
                s=s.Substring(0,suffix.Index);
            }
            int h,m=0;
            if(Regex.IsMatch(s,@"\A[0-9:. ]+\z"))
            {
                s=s.Replace(":","").Replace(".","").Replace(" ","");
                if(s.Length>2)
                {
                    m=Int32.Parse(s.Substring(s.Length-2),CultureInfo.InvariantCulture);
                    s=s.Substring(0,s.Length-2);
                }
                h=Int32.Parse(s,CultureInfo.InvariantCulture);
            }
            else
            {
                if(s.StartsWith("half ") || s.EndsWith(" thirty"))m=30;
                else if(s.StartsWith("quarter past ") || s.EndsWith(" fifteen"))m=15;
                else if(s.Contains("forty"))m=45;
                var hour=Regex.Match(s,SpokenHour).Value;
                if(!Int32.TryParse(hour,NumberStyles.None,CultureInfo.InvariantCulture,out h))
                    h=Array.IndexOf(Words,hour);
                if(h<1 || h>12)return -1;
            }
            if(h<0||m>=60||h>=24||half!=' '&&(h==0||h>12))return -1;
            if(half!=' ')h=h%12+(half=='p'?12:0);
            return h*60+m;
        }

        // Consume only one complete range. Leave any unrecognised text for
        // the station validator, never strip a second action into a query.
        internal static RailWindow Extract(ref string request,out bool invalid)
        {
            invalid=false;
            if(!Regex.IsMatch(request,@"\b(?:trains?|departures)\b"))return null;
            var pair=Times.Match(request);
            if(!pair.Success)return null;
            var rest=(request.Substring(0,pair.Index)+" "+request.Substring(pair.Index+pair.Length).TrimStart(',')).Trim();
            bool today=Regex.IsMatch(rest,@"(?:^| )today$|(?<=trains?) today ");
            if(today)rest=Regex.Replace(rest,@" today$|(?<=trains?) today(?= )","");
            request=Regex.Replace(rest,@" +"," ");
            char first,last;
            int a=Minutes(pair.Groups["start"].Value,out first),b=Minutes(pair.Groups["end"].Value,out last);
            if(first=='p' && last==' ' && b>=60 && b<720)b+=720;
            if(last=='p' && first==' ' && a>=60 && a<720 && a+720<b)a+=720;
            if(last=='a' && first==' ' && a>=720 && a<780)a-=720;
            invalid=a<0||b<0||b<=a||Times.IsMatch(rest);
            return invalid?null:new RailWindow(a,b,today);
        }
    }
}
