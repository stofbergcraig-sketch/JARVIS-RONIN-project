using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Hermes.Core
{
    // Version 1 is one way. Only the host can make a plan, choose bytes or speak.
    // The page can ask for an entry in the transport vocabulary, never a tool call.
    internal enum SceneOp
    {
        scene_start, progress, load_asset, display_cards, camera_move, animate_explode,
        xray, highlight, annotate, narrate, pause, resume, stop, clear
    }

    internal sealed class SceneBeat
    {
        internal readonly string Title, Caption, Speech, Selection;
        internal readonly double Seconds, Angle, Pitch, Separation, Zoom;
        internal readonly bool Xray;

        internal SceneBeat(string title, string caption, double seconds, double angle=0, double separation=0,
            bool xray=false, string selection="", double pitch=18, double zoom=1, string speech=null)
        {
            Title=ScenePlan.Clean(title,80);
            Caption=ScenePlan.Clean(caption,400);
            Speech=ScenePlan.Clean(speech ?? caption,400,true);
            Seconds=ScenePlan.Finite(seconds,1,90);
            Angle=ScenePlan.Finite(angle,-720,720);
            Pitch=ScenePlan.Finite(pitch,-89,89);
            Separation=ScenePlan.Finite(separation,0,1);
            Zoom=ScenePlan.Finite(zoom,.1,10);
            Xray=xray;
            Selection=selection=="" ? "" : ScenePlan.Key(selection);
        }
    }

    internal sealed class SceneAsset
    {
        internal readonly string Id, Mime;
        internal readonly byte[] Bytes;
        internal SceneAsset(string id, string mime, byte[] bytes)
        {
            Id=ScenePlan.Key(id);
            if (mime!="application/json" && mime!="image/jpeg" && mime!="image/png" && mime!="model/gltf-binary")
                throw new InvalidDataException("Unknown asset format.");
            if (bytes==null || bytes.Length<2 || bytes.Length>12*1024*1024) throw new InvalidDataException("Asset size.");
            Mime=mime;
            Bytes=bytes;
        }
        internal static SceneAsset Json(string id,object data)
        {
            return new SceneAsset(id,"application/json",System.Text.Encoding.UTF8.GetBytes(ScenePlan.Encode(data)));
        }
    }

    internal sealed class StudioPart
    {
        internal readonly string Id, Name, Purpose;
        internal StudioPart(string id,string name,string purpose)
        {
            Id=ScenePlan.Key(id);
            Name=ScenePlan.Clean(name,80);
            Purpose=ScenePlan.Clean(purpose,240);
        }
    }

    internal sealed class ScenePlan
    {
        internal const int Version=1;
        internal readonly string Id=Guid.NewGuid().ToString("N");
        internal readonly string Kind, Title, Source, Credit;
        internal readonly SceneBeat[] Beats;
        internal readonly HashSet<string> Parts;
        // Optional, in-memory thumbnail mesh for a local reference card.
        // Never serialised into a search or retained for an imported STEP file.
        internal EngineeringModel CardModel { get; private set; }
        internal readonly Dictionary<string, StudioPart> Inventory=new Dictionary<string,StudioPart>(StringComparer.Ordinal);
        internal ScenePlan Describe(IEnumerable<StudioPart> components,EngineeringModel cardModel=null)
        {
            CardModel=cardModel;
            foreach(var c in components)
            {
                if(!Parts.Contains(c.Id) || Inventory.ContainsKey(c.Id))throw new InvalidDataException("Invalid part description.");
                Inventory.Add(c.Id,c);
            }
            if(Inventory.Count!=Parts.Count)throw new InvalidDataException("Incomplete part descriptions.");
            return this;
        }
        // Only host-issued keys are sent back to the application. The private
        // viewer cannot supply a URL or request arbitrary navigation.
        internal readonly Dictionary<string,string> Citations=new Dictionary<string,string>(StringComparer.Ordinal);
        internal ScenePlan Cite(string id,string url)
        {
            Uri link;
            if(!Parts.Contains(id) || Citations.ContainsKey(id) || !Uri.TryCreate(Clean(url,1400),UriKind.Absolute,out link) ||
                link.Scheme!="https" || !link.IsDefaultPort || link.UserInfo!="" || link.HostNameType!=UriHostNameType.Dns)
                throw new InvalidDataException("Invalid reference.");
            Citations.Add(id,link.AbsoluteUri);
            return this;
        }
        internal readonly Dictionary<string,SceneAsset> Assets=new Dictionary<string,SceneAsset>(StringComparer.Ordinal);
        internal readonly HashSet<SceneOp> Features=new HashSet<SceneOp>{
            SceneOp.scene_start,SceneOp.progress,SceneOp.load_asset,SceneOp.display_cards,SceneOp.annotate,
            SceneOp.narrate,SceneOp.pause,SceneOp.resume,SceneOp.stop,SceneOp.clear
        };
        internal ScenePlan(string kind,string title,string source,string credit,IEnumerable<string> parts,
            IEnumerable<SceneAsset> assets,params SceneBeat[] beats)
        {
            Title=Clean(title,100);
            Source=Clean(source,180);
            Credit=Clean(credit,240,true);
            Kind=Key(kind);
            Parts=new HashSet<string>(StringComparer.Ordinal);
            foreach(string id in parts)
                if (!Parts.Add(Key(id)) || Parts.Count>256) throw new InvalidDataException("Invalid identifiers.");
            long size=0;
            foreach(var a in assets)
            {
                if(Assets.Count>=20 || Assets.ContainsKey(a.Id) || (size+=a.Bytes.Length)>24*1024*1024)
                    throw new InvalidDataException("Invalid media set.");
                Assets.Add(a.Id,a);
            }
            if (!Assets.ContainsKey("data") || Assets["data"].Mime!="application/json")
                throw new InvalidDataException("Missing scene data.");
            switch(Kind)
            {
                case "signal":case "environment":case "captions":case "files":
                    if(Parts.Count!=0 || Assets.Count!=1 || beats==null || beats.Length!=1 ||
                        beats[0]==null || beats[0].Speech.Length!=0)throw new InvalidDataException("Invalid ambient view.");
                    break;
                case "comparison":
                    if(Parts.Count<2 || Parts.Count>10)throw new InvalidDataException("Invalid reference count.");
                    Features.Add(SceneOp.highlight);
                    break;
                case "earth":
                    if(Parts.Count>6 || !Assets.ContainsKey("small") || !Assets.ContainsKey("relief"))
                        throw new InvalidDataException("Incomplete atlas.");
                    Features.Add(SceneOp.camera_move);
                    Features.Add(SceneOp.highlight);
                    break;
                case "diagram":
                    if(Parts.Count<2 || Parts.Count>32)throw new InvalidDataException("Invalid concept count.");
                    Features.Add(SceneOp.highlight);
                    break;
                case "assembly":
                    if (Parts.Count==0) throw new InvalidDataException("No parts.");
                    Features.Add(SceneOp.camera_move);
                    if(Parts.Count>1) { Features.Add(SceneOp.animate_explode); Features.Add(SceneOp.xray); }
                    Features.Add(SceneOp.highlight);
                    break;
                default: throw new InvalidDataException("Unsupported scene type.");
            }
            if (beats==null || beats.Length<1 || beats.Length>64) throw new InvalidDataException("Invalid running order.");
            foreach(var b in beats)
                if(b==null || (b.Selection!="" && !Parts.Contains(b.Selection)) ||
                    (b.Xray && !Features.Contains(SceneOp.xray)) || (b.Separation>0 && !Features.Contains(SceneOp.animate_explode)))
                    throw new InvalidDataException("Unsupported shot.");
            Beats=beats.ToArray();
        }
        internal static string Clean(string value,int limit,bool optional=false)
        {
            if(value==null || (!optional && string.IsNullOrWhiteSpace(value)) || value.Length>limit ||
                Regex.IsMatch(value,@"[\p{Cc}\u202A-\u202E\u2066-\u2069]"))
                throw new InvalidDataException("Invalid title or caption.");
            return value;
        }
        internal static double Finite(double number,double low,double high)
        {
            if (!(number>=low && number<=high)) throw new InvalidDataException("Scene value out of range.");
            return number;
        }
        internal static string Key(string id)
        {
            if(id==null || !Regex.IsMatch(id,@"\A[a-z][a-z0-9_-]{0,47}\z")) throw new InvalidDataException("Invalid asset ID.");
            return id;
        }
        internal static string Encode(object value)
        {
            return new JavaScriptSerializer{RecursionLimit=20,MaxJsonLength=12*1024*1024}.Serialize(value);
        }
        internal object Op(SceneOp op,object data)
        {
            if (!Features.Contains(op)) throw new InvalidDataException("Unsupported operation.");
            return new {op=op.ToString(), data};
        }
        internal string Message(params object[] events)
        {
            return Encode(new {version=Version,scene=Id,events});
        }
        internal string Start(bool reduced,bool eco,bool muted)
        {
            return Message(Op(SceneOp.scene_start,new {kind=Kind,title=Title,source=Source,credit=Credit,reduced,eco,muted,
                steps=Beats.Select(b=>b.Title).ToArray(),features=Features.Select(f=>f.ToString()).ToArray()}),
                Op(SceneOp.load_asset,new {ids=Assets.Keys.ToArray()}));
        }
        internal string Shot(int index,bool motion,double position)
        {
            var b=Beats[index];
            var list=new List<object>{
                Op(SceneOp.display_cards,new {index,title=b.Title,seconds=b.Seconds,motion,position}),
                Op(SceneOp.annotate,new {caption=b.Caption})
            };
            if(Features.Contains(SceneOp.camera_move))
                list.Add(Op(SceneOp.camera_move,new {yaw=b.Angle,pitch=b.Pitch,zoom=b.Zoom}));
            if(Features.Contains(SceneOp.animate_explode)) list.Add(Op(SceneOp.animate_explode,b.Separation));
            if(Features.Contains(SceneOp.xray)) list.Add(Op(SceneOp.xray,b.Xray));
            if(Features.Contains(SceneOp.highlight)) list.Add(Op(SceneOp.highlight,b.Selection));
            return Message(list.ToArray());
        }
    }

    // The timeline has no job permissions. A paused or closed view can only end
    // the utterance it owns. A new conversation never becomes a scene command.
    internal sealed class SceneClock : IDisposable
    {
        private readonly Func<double> now;
        private readonly Action<string> post;
        private readonly Func<string,object> speak;
        private readonly Func<object,bool> active;
        private readonly Action<object> release;
        private object lease;
        internal readonly ScenePlan Plan;
        internal int Index { get; private set; }
        internal bool Playing { get; private set; }
        internal bool Muted { get; private set; }
        internal bool Ended { get; private set; }
        internal bool Closed { get; private set; }
        private double origin,elapsed,lastSent;
        private bool interrupted, lastNarrating;
        internal bool Narrating { get { return lastNarrating; } }
        private SceneBeat Beat { get { return Plan.Beats[Index]; } }
        internal double Portion { get { return Math.Min(1,Math.Max(0,(Playing?now()-origin:elapsed)/Beat.Seconds)); } }

        internal SceneClock(ScenePlan plan,Func<double> now,Action<string> post,Func<string,object> speak,
            Func<object,bool> active,Action<object> release,bool muted)
        {
            Plan=plan;this.now=now;this.post=post;this.speak=speak;this.active=active;this.release=release;
            Muted=muted;
        }
        private void Send(SceneOp op,object data)
        {
            post(Plan.Message(Plan.Op(op,data)));
        }
        private void Narrate(bool request)
        {
            if(request && !Muted && Beat.Speech.Length>0) lease=speak(Beat.Speech);
            lastNarrating=lease!=null && active(lease);
            Send(SceneOp.narrate,new {muted=Muted,active=lastNarrating});
        }
        private void Silence()
        {
            if(lease!=null && active(lease)) release(lease);
            lease=null;
        }
        internal void Mute(bool muted)
        {
            if(Closed)return;
            if(muted)Silence();
            Muted=muted;
            Narrate(false);
        }
        private void Load(int index,bool play,double position,bool motion)
        {
            Silence();
            Index=index;
            Ended=interrupted=false;
            elapsed=position*Beat.Seconds;
            origin=now()-elapsed;lastSent=-1;
            Playing=play;
            post(Plan.Shot(Index,motion,position));
            Send(Playing?SceneOp.resume:SceneOp.pause,new {time=position});
            Narrate(play && position==0);
        }
        internal void Begin(bool play)
        {
            if(!Closed)Load(0,play,0,play && (Plan.Kind=="earth" || Plan.Kind=="assembly"));
        }
        internal void Replay()
        {
            if(!Closed) Load(0,true,0,Plan.Kind=="assembly");
        }
        internal void Seek(int index,double position,bool play)
        {
            if(!Closed && index>=0 && index<Plan.Beats.Length && position>=0 && position<=1)
                Load(index,play,position,false);
        }
        internal void Play()
        {
            if(Closed || Playing)return;
            if(Ended) { Replay();return; }
            Playing=true;origin=now()-elapsed;
            Send(SceneOp.resume,new {time=Portion});
            Narrate(interrupted || elapsed==0);
            interrupted=false;
        }
        internal void Pause()
        {
            if(Closed || !Playing)return;
            elapsed=Math.Min(Beat.Seconds,Math.Max(0,now()-origin));
            Playing=false;interrupted=lease!=null && active(lease);
            Silence(); Narrate(false);
            Send(SceneOp.pause,new {time=Portion});
        }
        internal void Stop()
        {
            if(Closed) return;
            Pause();
            Ended=true;
            Send(SceneOp.stop,new {finished=false});
        }
        internal void Next()
        {
            if(Closed)return;
            if(Index+1<Plan.Beats.Length)Load(Index+1,true,0,true);
            else
            {
                Silence();
                Playing=false;Ended=true;elapsed=Beat.Seconds;
                Narrate(false);
                Send(SceneOp.stop,new {finished=true});
            }
        }
        internal void Tick()
        {
            if(!Playing || Closed)return;
            var position=Portion;
            bool talking=lease!=null && active(lease);
            if (lastNarrating!=talking) Narrate(false);
            if (position>=1 && !talking) { Next();return; }
            if(lastSent<0 || position-lastSent>=.06/Beat.Seconds || (lastSent<1 && position==1))
            {
                lastSent=position;
                Send(SceneOp.progress,new {index=Index,time=position});
            }
        }
        public void Dispose()
        {
            if(Closed)return;
            Silence();Playing=false;Closed=true;
            Send(SceneOp.clear,null);
        }
    }
}
