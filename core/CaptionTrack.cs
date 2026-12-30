using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed class CaptionCue
    {
        internal readonly int Start,End;
        internal readonly string Words;
        internal readonly bool CheckFigures;
        internal CaptionCue(int start,int end,string words,bool checkFigures=false)
        {
            if(start<0 || end<=start || end>24*3600000 || words.Length>900)
                throw new InvalidDataException("Invalid subtitle cue.");
            Start=start;End=end;CheckFigures=checkFigures;
            Words=Regex.Replace(Regex.Replace(words,@"[\u0000-\u0008\u000b-\u001f\u007f\u202a-\u202e\u2066-\u2069]"," "),@"\s+"," ").Trim();
        }
    }

    internal sealed class CaptionTrack
    {
        internal readonly CaptionCue[] Lines;
        internal readonly int Duration;
        internal readonly string Source;
        internal readonly CaptionTrack Original;
        private readonly int[] lastEnd;
        internal CaptionTrack(IEnumerable<CaptionCue> words,string source,int duration=0,CaptionTrack original=null)
        {
            Lines=words.Where(c=>c.Words.Length!=0).OrderBy(c=>c.Start).Take(16001).ToArray();
            if(Lines.Length==0||Lines.Length>16000)throw new InvalidDataException("No supported cues.");
            lastEnd=new int[Lines.Length];Source=source;Original=original;
            for(int i=0;i<Lines.Length;i++)
            {
                lastEnd[i]=Math.Max(i==0?0:lastEnd[i-1],Lines[i].End);
                if(i>=32 && lastEnd[i-32]>Lines[i].Start)
                    throw new InvalidDataException("Too many overlapping subtitles.");
            }
            Duration=Math.Max(duration,lastEnd[lastEnd.Length-1]);
        }
        internal int Index(int position)
        {
            int lo=0,hi=Lines.Length;
            while(lo<hi)
            {
                int mid=lo+(hi-lo)/2;
                if(Lines[mid].Start<=position)lo=mid+1;else hi=mid;
            }
            return lo-1;
        }
        internal string At(int position)
        {
            string text="";
            for(int i=Index(position);i>=0 && lastEnd[i]>position;i--)
                if(Lines[i].End>position)
                    text=(Lines[i].CheckFigures?"Original · check numbers · ":"")+Lines[i].Words+(text.Length==0?"":"\n"+text);
            return text;
        }
        private const string Token=@"(?:(?:\d{2}):)?[0-5]\d:[0-5]\d[.,]\d{3}";
        private static readonly Regex TimeCode=new Regex(@"^\s*(?<a>"+Token+@")\s+-->\s+(?<b>"+Token+@")(?:[ \t]+.*)?$");
        private static readonly Regex Transcript=new Regex(@"^\[(?<a>"+Token+@")\s+-->\s+(?<b>"+Token+@")\]\s*(?<words>.*)$");
        private static int Millis(string stamp)
        {
            var parts=stamp.Split(':','.',',');int n=parts.Length;
            return ((n==4?int.Parse(parts[0])*60:0)+int.Parse(parts[n-3]))*60000+int.Parse(parts[n-2])*1000+int.Parse(parts[n-1]);
        }

        internal static CaptionTrack Parse(string input,bool vtt)
        {
            if(input==null || input.Length>2*1024*1024 || input.IndexOf('\0')>=0)throw new InvalidDataException("Unsupported subtitles.");
            var text=input.TrimStart('\uFEFF').Replace("\r\n","\n").Replace('\r','\n');
            if(vtt && !Regex.IsMatch(text,@"\AWEBVTT(?:[ \t][^\n]*)?\n"))throw new InvalidDataException("Missing WebVTT header.");
            var cues=new List<CaptionCue>();
            foreach(string block in Regex.Split(text.Trim(),@"\n(?:[ \t]*\n)+"))
            {
                if(vtt&&Regex.IsMatch(block,@"^(?:WEBVTT|NOTE|REGION|STYLE)(?:\s|$)"))continue;
                if(block.Length>4096 || cues.Count>=16000)throw new InvalidDataException("Overlong subtitle block.");
                string[] lines=block.Split('\n');
                if(lines.Length<2)throw new InvalidDataException("Missing caption text.");
                int line=lines[0].Contains("-->")?0:1;
                var m=TimeCode.Match(lines[line]);
                if(!m.Success || lines.Length<=line+1)throw new InvalidDataException("Invalid subtitle timestamp.");
                // Never deliver markup, CSS or remote resources to the viewer.
                string words=String.Join(" ",lines.Skip(line+1));
                if(words.Contains("-->"))throw new InvalidDataException("Missing cue separator.");
                words=WebUtility.HtmlDecode(Regex.Replace(words,@"<[^<>\r\n]{1,150}>",""));
                cues.Add(new CaptionCue(Millis(m.Groups["a"].Value),Millis(m.Groups["b"].Value),words));
            }
            return new CaptionTrack(cues,vtt?"WebVTT subtitles":"SRT subtitles");
        }
        internal static void ReadSpeech(string decoded,int offset,int length,ICollection<CaptionCue> result)
        {
            foreach(string line in decoded.Split('\n'))
            {
                var m=Transcript.Match(line.Trim());
                if(!m.Success)continue;
                string text=m.Groups["words"].Value.Trim();
                if(text.Length==0 || text=="[BLANK_AUDIO]"||text=="[Music]"||text=="[Silence]")continue;
                int start=Math.Max(0,Millis(m.Groups["a"].Value));
                int end=Math.Min(length,Millis(m.Groups["b"].Value));
                if(start<end)result.Add(new CaptionCue(offset+start,offset+end,text));
            }
        }
    }
}
