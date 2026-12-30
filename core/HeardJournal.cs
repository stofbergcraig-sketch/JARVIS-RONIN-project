using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Deliberately session-only. No file names, standby stream, enrolments,
    // rejected clips, screen questions or unsent drafts enter this journal.
    internal sealed class HeardJournal
    {
        internal sealed class Entry
        {
            internal string Text;
            internal DateTime When;
            internal byte[] Wave;
            internal void Wipe(){if(Wave!=null)Array.Clear(Wave,0,Wave.Length);Wave=null;}
            public override string ToString(){return When.ToLocalTime().ToString("HH:mm:ss")+"   "+(Wave==null?"":"[Replay]   ")+Text;}
        }
        private readonly List<Entry> items=new List<Entry>();
        internal Entry[] Items {get{return items.ToArray();}}
        internal bool Enabled {get;private set;}
        internal bool Replay {get;private set;}
        private Entry previous;
        internal string Recent(DateTime utc)
        {
            if(previous!=null && (utc<previous.When || utc-previous.When>=TimeSpan.FromMinutes(2)))previous=null;
            return previous==null?"":previous.Text;
        }
        internal void Configure(bool enabled,bool replay)
        {
            Enabled=enabled;Replay=enabled && replay;
            if(!enabled)Clear();
            else if(!Replay)foreach(var e in items)e.Wipe();
        }
        internal void Record(string words,byte[] audio,DateTime when)
        {
            previous=null;
            if(String.IsNullOrWhiteSpace(words) || words.Length>512 ||
                Regex.IsMatch(words,@"\b(?:pass[\s-]?(?:word|phrase|code)|(?:pairing|verification|security|access|one[ -]time) code|(?:card|account|routing) number|api[ -]?key|recovery phrase|private key|my pin|pin number)\b|[a-z]:\\|https?://|(?:\d[ -]?){12,}",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return;
            previous=new Entry {Text=words,When=when};
            if(!Enabled)return;
            if(Replay && audio!=null && audio.Length>44 && audio.Length<=610000)
                previous.Wave=(byte[])audio.Clone();
            items.Insert(0,previous);
            if(items.Count>24){items[24].Wipe();items.RemoveAt(24);}
            foreach(var old in items.Where(e=>e.Wave!=null).Skip(6))old.Wipe();
        }
        internal void Clear()
        {
            foreach(var e in items)e.Wipe();
            items.Clear();previous=null;
        }
    }
}
