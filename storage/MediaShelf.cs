using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Storage
{
    internal sealed class FilmShelf : PersonalRecord
    {
        public sealed class Point
        {
            public string Name {get;set;}
            public long Bytes {get;set;}
            public long Modified {get;set;}
            public int Seconds {get;set;}
        }
        public string Folder {get;set;}
        public string DirectoryId {get;set;}
        public List<Point> Positions {get;set;}
        public FilmShelf(){Folder="";DirectoryId="";Positions=new List<Point>();}
        internal override void Check()
        {
            Ensure(ValidText(Folder,260) && Positions!=null && Positions.Count<=250);
            Ensure(DirectoryId=="" || (Folder!="" && DirectoryId!=null && Regex.IsMatch(DirectoryId,@"\A[A-F0-9]{48}\z")));
            foreach(var p in Positions)Ensure(p!=null && ValidText(p.Name,260) && p.Bytes>=0 && p.Modified>0 && p.Seconds>=0 && p.Seconds<864000);
        }
        internal Point Get(string relative,long size,long modified)
        {
            return Positions.FirstOrDefault(x=>String.Equals(x.Name,relative,StringComparison.OrdinalIgnoreCase) && size==x.Bytes && modified==x.Modified);
        }
        internal void Put(string relative,long size,long modified,int seconds)
        {
            Positions.RemoveAll(x=>String.Equals(x.Name,relative,StringComparison.OrdinalIgnoreCase));
            Positions.Insert(0,new Point{Name=relative,Bytes=size,Modified=modified,Seconds=seconds});
            if(Positions.Count>250)Positions.RemoveAt(250);
        }
    }

    internal sealed class StoryShelf : PersonalRecord
    {
        public sealed class Story
        {
            public string Title {get;set;}
            public int Season {get;set;}
            public int Number {get;set;}
            public string Note {get;set;}
            internal string Position {get{return Season==0?"issue "+Number:"season "+Season+", episode "+Number;}}
            public override string ToString(){return Title+"    ·    "+Position;}
        }
        public List<Story> Stories {get;set;}
        public StoryShelf(){Stories=new List<Story>();}
        internal override void Check()
        {
            Ensure(Stories!=null && Stories.Count<=150);
            foreach(var item in Stories)
                Ensure(item!=null && ValidText(item.Title,90) && !String.IsNullOrWhiteSpace(item.Title) &&
                    ValidText(item.Note,450) && item.Season>=0 && item.Season<=999 && item.Number>=1 && item.Number<=99999);
        }
        internal static string Key(string s)
        {
            return Regex.Replace(s.ToLowerInvariant(),@"[^\p{L}\p{N}]+"," ").Trim();
        }
        internal Story Find(string title){return Stories.FirstOrDefault(x=>Key(x.Title)==Key(title));}
        internal void Save(Story story)
        {
            Ensure(Key(story.Title).Length>0);
            Stories.RemoveAll(x=>Key(x.Title)==Key(story.Title));
            Stories.Insert(0,story);Check();
        }
        internal static Story Parse(string request)
        {
            var options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
            request=Regex.Replace(request,@"\b(season|episode|issue) ([a-z]+)(?:[ -](one|two|three|four|five|six|seven|eight|nine)\b)?",m=>{
                int value;
                string first=m.Groups[2].Value.ToLowerInvariant(), tail=m.Groups[3].Value.ToLowerInvariant();
                if(tail.Length>0 && LocalIntents.TrySpokenNumber(first+" "+tail,out value)) return m.Groups[1].Value+" "+value;
                return LocalIntents.TrySpokenNumber(first,out value)?m.Groups[1].Value+" "+value+(tail==""?"":" "+m.Groups[3].Value):m.Value;
            },options);
            string step=@"(?:season (?<s>[0-9]{1,3})[ ,]+episode |(?:comic )?issue #?)(?<n>[0-9]{1,5})";
            var match=Regex.Match(request,@"^(?:(?:i'm|i am|we're) (?:up to|on|at)|(?:i've |i )?(?:reached|finished|watched|read)|mark|track|remember) "+step+@" (?:of|in|for) (?<title>.{1,90})$",options);
            if(!match.Success)match=Regex.Match(request,@"^(?:track|update|mark|remember|set my progress (?:in|for)) (?<title>.{1,90}?) (?:at |to |through )?"+step+"$",options);
            if(!match.Success || Key(match.Groups["title"].Value).Length==0)return null;
            int number=Int32.Parse(match.Groups["n"].Value), season=match.Groups["s"].Success?Int32.Parse(match.Groups["s"].Value):0;
            if(number==0 || (season==0 && match.Groups["s"].Success))return null;
            return new Story {Title=match.Groups["title"].Value.Trim(),Season=season,Number=number,Note=""};
        }
        internal Story Mentioned(string request)
        {
            string key=" "+Key(request)+" ";
            foreach(var story in Stories.OrderByDescending(x=>x.Title.Length))
            {
                string title=Key(story.Title);
                if(!key.Contains(" "+title+" "))continue;
                // A short title can be a pronoun or a perfectly ordinary word.
                // Only guard ambiguous titles in a story-shaped question.
                if(!title.Contains(" ") &&
                    !key.Contains(" happens next in "+title+" ") &&
                    !key.Contains(" how does "+title+" end ") && !key.Contains(" how did "+title+" end ") &&
                    !Regex.IsMatch(key,@"\b(?:spoilers?|episodes?|issues?|season|plot|recap|ending|characters?|dies?|happens in|survives?|progress (?:in|on|for)|bookmark|up to in|show called|comic called|series called|film called|leave off (?:in|with))\b") &&
                    !(key.EndsWith(" "+title+" ",StringComparison.Ordinal) && !Regex.IsMatch(title,@"^(?:it|this|that|you|her|them|us|me|him|mine|one)$") &&
                        Regex.IsMatch(key,@"\b(?:tell me about|explain|discuss|summarise|summarize|look up|review|search for|what about|who (?:is|was) in|what is)\b")) &&
                    !Regex.IsMatch(request,"[“\"]"+Regex.Escape(story.Title)+"[”\"]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))continue;
                return story;
            }
            return null;
        }
        internal static bool FollowUp(string q)
        {
            return Regex.IsMatch(q,@"^(?:what (?:happens (?:next|after (?:this|that))|about (?:the )?(?:plot|ending|next episode|next issue)|comes next|was my note)|what's next|who dies(?: next)?|and then|tell me more|give me a recap|tell me the ending|where (?:am i up to|did i leave off))$");
        }
        internal static bool StoryQuestion(string text)
        {
            return Regex.IsMatch(text,@"\b(?:spoilers?|episodes?|issues?|season|plot|recap|ending|characters?|dies?|happens?|survives?|progress|bookmark|tell me about|what|why|who|where|when|how|explain|discuss|summarise|summarize|show me|next|search|look up|review)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        internal static string Reply(Story s,string request)
        {
            string reply="Your bookmark in "+s.Title+" is "+s.Position+".";
            if(Regex.IsMatch(request,@"\b(?:where (?:am|was|did|have)|progress|bookmark|up to)\b",RegexOptions.IgnoreCase))return reply;
            return reply+(String.IsNullOrEmpty(s.Note)?" I’ll keep plot details out of this. Add a note at that point for a safe recap.":" Your note from that point — "+s.Note);
        }
    }
}
