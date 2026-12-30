using System;
using System.Collections.Generic;
using System.Linq;

namespace Hermes.Core
{
    internal sealed class AwayFeed
    {
        private readonly Queue<string> entries=new Queue<string>();
        private int earlier;
        internal DateTime Since {get;private set;}
        internal AwayFeed(){Since=DateTime.UtcNow;}
        internal void Begin(DateTime now){Since=now;entries.Clear();earlier=0;}
        private static string SingleLine(string description)
        {
            string item=(description??"").Replace('\r',' ').Replace('\n',' ').Trim();
            if(item.Length>200)item=item.Substring(0,char.IsHighSurrogate(item[199])?199:200)+"…";
            return item;
        }
        internal void Add(string kind,string description,DateTime at)
        {
            if(at<Since)return;
            entries.Enqueue(at.ToLocalTime().ToString("ddd HH:mm")+"   "+SingleLine(kind)+"   ·   "+SingleLine(description));
            if(entries.Count>40){entries.Dequeue();earlier++;}
        }
        internal string Describe(IEnumerable<string> upcoming,IEnumerable<string> reviews,int decisions,int running)
        {
            var lines=entries.Reverse().ToList();
            if(earlier>0)lines.Add(earlier+" earlier updates in this session.");
            var finished=reviews.ToList();
            lines.AddRange(finished.Take(5).Select(r=>"Review completed   ·   "+SingleLine(r)));
            if(finished.Count>5)lines.Add((finished.Count-5)+" more completed reviews.");
            if(lines.Count==0)lines.Add("No new updates since "+Since.ToLocalTime().ToString("HH:mm")+".");
            if(decisions>0)lines.Add(decisions+" awaiting a decision in the inbox.");
            if(running>0)lines.Add(running+" still running in Mission control.");
            var next=upcoming.ToList();
            if(next.Count>0)
            {
                lines.Add("\r\nNext 24 hours");
                lines.AddRange(next.Take(5).Select(SingleLine));
                if(next.Count>5)lines.Add((next.Count-5)+" more in your calendar. Ask to see the calendar for the full list.");
            }
            return String.Join("\r\n",lines);
        }
    }
}
