using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Storage;

namespace Hermes.Core
{
    internal sealed partial class ConversationEngine
    {
        // Reuse Ronin's ordinary first-person dialogue, maths, measures and
        // follow-ups. There is no desktop command dispatcher on this path.
        // Even otherwise local history must never reach a paired browser.
        internal string LinkedAnswer(string text,DialogueOptions presentation)
        {
            if(store!=null || provider!=null || ProjectDirectory!=null)
                throw new InvalidOperationException("Pairing requires an empty conversation.");
            var request=new CommandRequest(Guid.NewGuid(),CommandSource.Other,CommandScope.Other,text,CultureInfo.GetCultureInfo("en-GB"));
            bool single;
            string q=WithoutFormat(IntentRouter.CommandText(text),out single);
            var words=q.TrimEnd(' ','.','!','?').ToLowerInvariant();
            if(Regex.IsMatch(words,@"\A(?:help|what can (?:you|i) (?:say|do)(?: here)?)\z"))
                return "I can answer short questions, convert units and do sums here. Windows controls stay on the PC.";
            var result=OfflineReply(request,utcNow()<quantityExpiry?lastNumber:null,q);
            if(result==null || result.State!=TurnState.Complete || result.CompletedAction.HasValue)
                return "I can’t do that through this link. Use the desktop for tools or wider questions.";
            Accept(request,result);
            string line=presentation.AddressReply(result.Message);
            return single?FormatLine(line):line;
        }
    }

    // UI-thread state shared only by the two views of one short-lived link.
    // No persistent preferences, URL tokens, command log, provider or TTS.
    internal sealed class LinkSession
    {
        private readonly Func<long> clock;
        private readonly Func<Mission[]> jobs;
        private readonly Func<DialogueOptions> dialogue;
        private readonly Action silence;
        private readonly ConversationEngine conversation=new ConversationEngine(null,()=>DateTime.UtcNow);
        private readonly Queue<string> lines=new Queue<string>();
        private readonly Dictionary<Guid,Mission> active=new Dictionary<Guid,Mission>();
        private readonly Dictionary<Guid,string> labels=new Dictionary<Guid,string>();
        private readonly HashSet<Guid> previous;
        private long expires,reviewBy;
        private Mission review;
        private string notice="";
        private int sequence;
        internal readonly bool TextAllowed,RequestsAllowed;
        internal string Phase {get;private set;}
        internal string Code {get;private set;}
        internal string Address {get;private set;}
        internal string Thread {get{return String.Join("\n",lines);}}
        internal int Seconds {get{return (int)Math.Max(0,(expires-clock()+999)/1000);}}
        internal string Prompt {get{return review==null?"":labels[review.Id];}}
        internal string Notice {get{return notice;}}

        internal LinkSession(Func<Mission[]> source,Func<DialogueOptions> style,Func<long> now,bool text,bool requests,Action muteSpeech=null)
        {
            jobs=source;dialogue=style;clock=now;
            TextAllowed=text;RequestsAllowed=requests;silence=muteSpeech;
            previous=new HashSet<Guid>(source().Where(m=>!m.Active).Select(m=>m.Id));
            Address=Code="";Phase="starting";expires=clock()+12000;
        }
        internal void Tick()
        {
            if(Phase=="ended")return;
            if(clock()>=expires){Close();return;}
            if(review!=null && (clock()>=reviewBy || !review.Active || !jobs().Contains(review)))
            {
                notice="The request expired or the job has already ended.";
                review=null;
            }
        }
        internal void Close()
        {
            Address=Code=notice="";Phase="ended";expires=0;
            review=null;active.Clear();labels.Clear();lines.Clear();conversation.ClearContext();
        }
        internal bool Approve()
        {
            Tick();
            if(Phase!="review")return false;
            Phase="connected";Code="";expires=clock()+900000;return true;
        }
        internal void Review(bool confirm)
        {
            Tick();
            if(review==null || Phase!="connected" || !RequestsAllowed)return;
            var target=review;
            review=null;
            if(!confirm){notice="Stop request declined on the PC.";return;}
            target.Cancel();
            notice="Approved on the PC. Cancellation requested for "+labels[target.Id]+".";
        }
        internal bool Ask(string input,bool local)
        {
            Tick();
            if(Phase!="connected" || !TextAllowed || String.IsNullOrWhiteSpace(input) || input.Length>220 ||
                Regex.IsMatch(input,@"[\p{Cc}\p{Cf}\u2028\u2029]"))return false;
            string value=input.Trim();
            var answer=conversation.LinkedAnswer(value,dialogue()??new DialogueOptions());
            lines.Enqueue((local?"PC":"Browser")+"  "+value+"\n"+RoninIdentity.Spoken+"  "+
                Regex.Replace(answer.Substring(0,Math.Min(900,answer.Length)),@"\s+"," "));
            while(lines.Count>6)lines.Dequeue();
            return true;
        }
        private object Status()
        {
            var current=jobs().Where(job=>!previous.Contains(job.Id)).Take(16).ToArray();
            active.Clear();
            foreach(var job in current)
            {
                if(!labels.ContainsKey(job.Id))
                    labels.Add(job.Id,(job.Tool=="Blender"?"Film":job.Tool=="Workshop"?"Workshop":job.Total>0?"Workshop pack":"CAD study")+" "+(++sequence));
                if(job.Active)active.Add(job.Id,job);
            }
            var record=current.Where(m=>m.Active).Concat(current.Where(m=>!m.Active).Take(3)).Select(m=>new {
                id=m.Id.ToString("N"),label=labels[m.Id],done=m.Completed,total=m.Total,phase=m.Phase.ToString(),
                active=m.Active && m.Phase!=MissionPhase.Stopping
            }).ToArray();
            return new {phase=Phase,seconds=Seconds,jobs=record,text=TextAllowed,thread=Thread,canCancel=RequestsAllowed,canMute=silence!=null,pending=review!=null,notice};
        }
        internal object Handle(string op,string value,int port=0)
        {
            Tick();
            if(op=="end"){Close();return new {phase=Phase};}
            if(Phase=="starting" && op=="ready" && port>1023 && port<=65535 && Regex.IsMatch(value,@"\A[1-9][0-9]{8}\z"))
            {
                Address="http://127.0.0.1:"+port.ToString(CultureInfo.InvariantCulture)+"/";
                Code=value;Phase="pairing";expires=clock()+120000;
            }
            else if(Phase=="pairing" && op=="join" && Regex.IsMatch(value,@"\A[1-9][0-9]{3}\z"))
            {
                Phase="review";Code=value;expires=clock()+45000;
            }
            else if(Phase=="connected")
            {
                switch(op)
                {
                    case "ask":Ask(value,false);break;
                    case "mute":
                        if(silence!=null && value==""){silence();notice="Ronin speech muted. Unmute on the PC.";}
                        break;
                    case "cancel":
                        Guid id;Mission requested;
                        if(RequestsAllowed && review==null && Guid.TryParseExact(value,"N",out id) &&
                            active.TryGetValue(id,out requested) && requested.Active && jobs().Contains(requested))
                        {
                            review=requested;reviewBy=clock()+30000;
                            notice="Waiting for the PC to confirm stopping "+labels[id]+".";
                        }
                        break;
                    case "withdraw":
                        if(review!=null){review=null;notice="Request withdrawn. The job was left alone.";}
                        break;
                }
                return Status();
            }
            // No job, transcript or capability information before approval.
            return new {phase=Phase};
        }
    }
}
