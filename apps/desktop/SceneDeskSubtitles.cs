using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    // The player identity stays native. Only elapsed time and a selected
    // caption reach the local viewer. Changing tracks breaks the binding.
    internal sealed class CaptionCursor
    {
        private readonly object owner;
        private readonly string identity;
        internal readonly int Time;
        internal readonly bool Moving;
        internal CaptionCursor(object owner,string id,double ms,bool moving)
        {this.owner=owner;identity=id;Time=(int)Math.Max(0,Math.Min(86400000,ms));Moving=moving;}
        internal bool Same(CaptionCursor next)
        {return next!=null && ReferenceEquals(next.owner,owner) && identity==next.identity;}
    }

    internal sealed partial class SceneDesk
    {
        internal Func<CaptionCursor> CaptionPosition;
        private CancellationTokenSource decoding;
        private CaptionTrack subtitles,translation;
        private CaptionCursor followed;
        private VoiceHudWindow pinned;
        private int cursor,lastUpdate,shift;
        private double began;
        private string lastCaption;
        private bool matchPlayer,playerMoving,showSubtitles;
        internal bool CaptionBusy {get{return decoding!=null;}}
        internal bool PinnedCaptions {get{return pinned!=null && pinned.Presented;}}
        internal bool HasCaptions {get{return subtitles!=null;}}
        private void HideCaption()
        {
            if(pinned!=null){pinned.Dispose();pinned=null;}
        }
        private void ReleaseCaptions()
        {
            if(decoding!=null){decoding.Cancel();decoding=null;}
            HideCaption();
            cursor=shift=0;lastUpdate=-1;subtitles=translation=null;followed=null;lastCaption=null;
            matchPlayer=playerMoving=showSubtitles=false;
        }
        private void SubtitleNotice(string state,string text)
        {
            ControlScene("subtitleStatus",new {state,text});
        }
        internal Task<bool> ChooseSubtitles(string path,string language="auto",string target="")
        {
            // Some WebView and test callbacks have no current WinForms context.
            // Capture one just for this operation and immediately restore the caller's.
            var previous=SynchronizationContext.Current;
            if(previous is WindowsFormsSynchronizationContext)return ReadTrack(path,language,target);
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            try{return ReadTrack(path,language,target);}
            finally{SynchronizationContext.SetSynchronizationContext(previous);}
        }
        private async Task<bool> ReadTrack(string path,string language,string target)
        {
            if(!Ready || disposed || Failed || Plan.Kind!="captions" || CaptionBusy || WindowState==FormWindowState.Minimized)return false;
            Timeline.Begin(false);ReleaseCaptions();
            var owner=Plan;
            using(var source=new CancellationTokenSource())
            {
                decoding=source;
                try
                {
                    var progress=new Progress<int>(n=>{
                        if(!disposed && Plan==owner && decoding==source)
                            SubtitleNotice("reading","Processing locally · "+n+"%");
                    });
                    SubtitleNotice("reading","Preparing captions on this PC…");
                    var result=await Task.Run(()=>LocalSpeech.ReadCaptions(path,language,target,
                        ((IProgress<int>)progress).Report,source.Token));
                    if(disposed || owner!=Plan || !Ready || source.IsCancellationRequested || decoding!=source)return false;
                    subtitles=result;
                    translation=result.Original!=null?result:null;
                    ControlScene("subtitleReady",new {source=result.Source,count=result.Lines.Length,duration=result.Duration,bilingual=translation!=null});
                    BeginCaptions(false);return true;
                }
                catch(OperationCanceledException){return false;}
                catch(Exception e)
                {
                    if(!MediaProblem(e) && !(e is System.ComponentModel.Win32Exception))throw;
                    if(Plan==owner && decoding==source && !disposed && Ready)SubtitleNotice("empty",
                        target!="" && e is NotSupportedException?
                        "This translation is unavailable. Check local language packs or open the original subtitles.":
                        !LocalSpeech.CanCaption && Path.GetExtension(path).Equals(".wav",StringComparison.OrdinalIgnoreCase)?
                        "The multilingual model is unavailable. Open timed subtitles instead.":
                        "No usable captions. Choose UTF-8 SRT or WebVTT, or up to 20 minutes of clear mono or stereo PCM WAV.");
                    return false;
                }
                finally{if(decoding==source)decoding=null;}
            }
        }
        private void BeginCaptions(bool follow)
        {
            if(subtitles==null)return;
            if(follow)
            {
                var player=CaptionPosition==null?null:CaptionPosition();
                if(player==null || (followed!=null && !followed.Same(player)))
                {
                    PauseCaptions("The player changed or has no clock. Select Follow player again, or preview here.");
                    followed=null;matchPlayer=false;
                    return;
                }
                followed=player;
            }
            else
            {
                followed=null;
                if(cursor>=subtitles.Duration)cursor=0;
            }
            began=clock.Elapsed.TotalMilliseconds-cursor;
            lastUpdate=-1;lastCaption=null;matchPlayer=follow;playerMoving=false;
            Timeline.Play();TickCaptions();
        }
        private void PauseCaptions(string reason)
        {
            Timeline.Pause();HideCaption();showSubtitles=false;
            SubtitleNotice("paused",reason);
        }
        private void PaintSubtitle(string text,string label)
        {
            if(!showSubtitles || !Timeline.Playing)return;
            if(pinned==null)pinned=new VoiceHudWindow();
            pinned.ShowCaption(this,label+"  ·  "+subtitles.Source,text);
        }
        private void TickCaptions()
        {
            if(subtitles==null || disposed || !Ready || !Timeline.Playing)return;
            bool moved=false;
            if(matchPlayer)
            {
                var current=CaptionPosition==null?null:CaptionPosition();
                if(!followed.Same(current))
                {
                    followed=null;matchPlayer=false;
                    PauseCaptions("Player changed. Captions paused to avoid following a different video.");return;
                }
                cursor=current.Time;
                moved=playerMoving!=current.Moving;
                playerMoving=current.Moving;
            }
            else cursor=(int)Math.Max(0,clock.Elapsed.TotalMilliseconds-began);
            if(cursor>=subtitles.Duration+shift)
            {
                cursor=subtitles.Duration;
                PauseCaptions("End of captions. Replay, choose another file or stop to clear.");return;
            }
            var text=subtitles.At(cursor-shift);
            string label=matchPlayer?(playerMoving?"Following player":"Player paused"):"Silent preview";
            if(lastCaption!=text || lastUpdate<0 || moved || Math.Abs(lastUpdate-cursor)>160)
            {
                PaintSubtitle(text,label);
                ControlScene("subtitle",new {time=cursor,text,label,follow=matchPlayer,shift,pin=showSubtitles});
                lastCaption=text;lastUpdate=cursor;
            }
        }
        private async void SelectSubtitles(string language,string target)
        {
            if(VoicePolicy.Isolated || CaptionBusy || picking || !Visible || WindowState==FormWindowState.Minimized)return;
            if(HasCaptions)PauseCaptions("Preview paused.");
            var owner=Plan;
            picking=true;
            try
            {
                string path;
                bool wavOnly=target=="en" && (language!="es" || !CaptionLanguage.Installed);
                using(var dialog=new OpenFileDialog{Title=target==""?"Choose local subtitles or speech":
                    target=="es"?"Choose English captions or speech to translate into Spanish":
                    wavOnly?"Select WAV speech for local English translation":"Choose Spanish captions or speech to translate into English",
                    Filter=wavOnly?"Speech (*.wav)|*.wav":LocalSpeech.CanCaption?"Caption files or speech (*.srt, *.vtt, *.wav)|*.srt;*.vtt;*.wav":"Timed subtitles (*.srt, *.vtt)|*.srt;*.vtt",
                    RestoreDirectory=true,Multiselect=false,CheckFileExists=true})
                {
                    if(dialog.ShowDialog(this)!=DialogResult.OK || owner!=Plan || disposed || !Ready)return;
                    path=dialog.FileName;
                }
                await ChooseSubtitles(path,language,target);
            }
            finally{picking=false;}
        }
        private bool CaptionMessage(string action,string value)
        {
            if(action=="subtitles"||action=="translate")
            {
                if(Regex.IsMatch(value,@"\A(?:auto|en|fr|es|it|de|nl|pt|ja|zh|ru)\z"))SelectSubtitles(value,action!="translate"?"":value=="en"?"es":"en");
                return true;
            }
            if(action!="seek")return false;
            int n;
            if(subtitles!=null && int.TryParse(value,out n) && n>=0 && n<=1000)
            {
                cursor=(int)((long)n*subtitles.Duration/1000L);
                followed=null;matchPlayer=false;
                PauseCaptions("Preview positioned. Play to continue.");
                ControlScene("subtitle",new {time=cursor,text=subtitles.At(cursor-shift),label="Paused",follow=false,shift,pin=false});
            }
            return true;
        }
        private bool CaptionAction(string action)
        {
            if(action=="stop" || (action=="pause" && CaptionBusy))
            {
                ReleaseCaptions();Timeline.Stop();
                SubtitleNotice("empty","Stopped. Captions cleared.");return true;
            }
            if(subtitles==null)
                return action=="play"||action=="pause"||action=="replay"||action=="pin"||action=="unpin";
            switch(action)
            {
                case "original":case "translated":
                    if(translation!=null)
                    {
                        subtitles=action=="original"?translation.Original:translation;
                        ControlScene("subtitleLanguage",new {source=subtitles.Source,original=subtitles!=translation,
                            text=subtitles.At(cursor-shift)});
                        lastUpdate=-1;TickCaptions();
                    }
                    break;
                case "play":BeginCaptions(matchPlayer);break;
                case "pause":PauseCaptions("Captions paused.");break;
                case "replay":cursor=0;BeginCaptions(false);break;
                case "follow":BeginCaptions(!matchPlayer);break;
                case "earlier":case "later":
                    shift=Math.Max(-30000,Math.Min(30000,shift+(action=="earlier"?-250:250)));lastUpdate=-1;
                    if(!Timeline.Playing)ControlScene("shift",shift);else TickCaptions();
                    break;
                case "pin":case "unpin":
                    if(Timeline.Playing)
                    {
                        showSubtitles=action=="pin";
                        if(!showSubtitles)HideCaption();
                        lastUpdate=-1;TickCaptions();
                    }
                    break;
                default:return false;
            }
            return true;
        }
    }
}
