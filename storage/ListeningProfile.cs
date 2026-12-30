using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Storage
{
    internal sealed class ListeningProfile : PersonalRecord
    {
        public string Device {get;set;}
        public int Gain {get;set;}
        public int Noise {get;set;}
        public int Sensitivity {get;set;}
        public ListeningProfile(){Device="";Gain=100;Sensitivity=1;}
        internal override void Check()
        {
            Ensure(ValidText(Device,200) && Gain>=50 && Gain<=200 && Noise>=0 && Noise<=2 && Sensitivity>=0 && Sensitivity<=2);
        }
    }

    internal sealed class LearnedPhrases : PersonalRecord
    {
        internal sealed class Pair
        {
            public string Heard {get;set;}
            public string Intended {get;set;}
            public override string ToString(){return Heard+"   →   "+Intended;}
        }
        public List<Pair> Phrases {get;set;}
        public LearnedPhrases(){Phrases=new List<Pair>();}
        private static string Clean(string value){return Regex.Replace((value??"").Trim().TrimEnd('.',',','?','!'),@"\s+"," ");}
        internal static bool Reserved(string text)
        {
            return Regex.IsMatch(text,@"^(?:(?:hey )?ronin[, ]+)?(?:stop|hang on|wait|hold on|oi|oy|yes|no|confirm|approve|cancel(?: that)?|open (?:it )?once|i said|(?:hey )?ronin|mute|unmute|always|allow|erase|delete|send|accept|deny)\b",
                RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        }
        private static bool Valid(string text)
        {
            return ValidText(text,100) && text.Length>=2 && text==Clean(text) && !Reserved(text) && text.Any(char.IsLetter) &&
                !Regex.IsMatch(text,@"[\\/:<>{}|\r\n@]|\b(?:password|passcode|api key|account number|pairing code)\b",RegexOptions.IgnoreCase);
        }
        internal override void Check()
        {
            Ensure(Phrases!=null && Phrases.Count<=80 && Phrases.All(p=>p!=null && Valid(p.Heard) && Valid(p.Intended) &&
                !String.Equals(p.Heard,p.Intended,StringComparison.OrdinalIgnoreCase)) &&
                Phrases.Select(x=>x.Heard).Distinct(StringComparer.OrdinalIgnoreCase).Count()==Phrases.Count);
        }
        internal bool Teach(string before,string after)
        {
            before=Clean(before);after=Clean(after);
            if(!Valid(before) || !Valid(after) || String.Equals(before,after,StringComparison.OrdinalIgnoreCase))return false;
            int index=Phrases.FindIndex(p=>String.Equals(p.Heard,before,StringComparison.OrdinalIgnoreCase));
            if(index<0 && Phrases.Count>=80)return false;
            if(index>=0)Phrases.RemoveAt(index);
            Phrases.Insert(0,new Pair { Heard=before, Intended=after });
            return true;
        }
        internal string Apply(string input)
        {
            if(String.IsNullOrWhiteSpace(input) || input.Length>5000 || Phrases.Count==0 || Reserved(input))return input;
            // Longest whole phrase first. A replacement never feeds another rule.
            string pattern=@"(?<![\p{L}\p{N}_])(?:"+String.Join("|",Phrases.OrderByDescending(x=>x.Heard.Length)
                .Select(x=>Regex.Escape(x.Heard)))+@")(?![\p{L}\p{N}_])";
            try
            {
                var keys=Phrases.ToDictionary(x=>x.Heard,x=>x.Intended,StringComparer.OrdinalIgnoreCase);
                string output=Regex.Replace(input,pattern,m=>{
                    string found;return keys.TryGetValue(m.Value,out found)?found:m.Value;
                },RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(80));
                return output.Length<=5000?output:input;
            }
            catch(RegexMatchTimeoutException){return input;}
        }
    }
}
