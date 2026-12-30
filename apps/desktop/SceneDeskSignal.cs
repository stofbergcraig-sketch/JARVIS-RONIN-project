using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class SceneDesk
    {
        internal Func<Action<SpectrumFrame>,Action,IDisposable> Output;
        private SpectrumFile track;
        private string selectedTrack;
        private double start,offset,lastSample;
        private long stamp;
        private bool chooseAgain,picking;
        private IDisposable outputLease;
        private Feed feed;
        private sealed class Feed
        {
            internal SpectrumFrame Last;
            internal int Lost;
        }
        internal bool ReadingAudio {get{return track!=null||outputLease!=null;}}

        private void DropSignal(bool forget)
        {
            if(track!=null)
            {
                offset=Math.Min(track.Duration,Math.Max(0,clock.Elapsed.TotalSeconds-start));
                track.Dispose();track=null;
            }
            feed=null;
            if(outputLease!=null){var lease=outputLease;outputLease=null;lease.Dispose();}
            if(forget){offset=0;selectedTrack=null;chooseAgain=false;}
        }
        private void FinishSignal(string mode)
        {
            bool pause=mode=="paused";
            DropSignal(!pause);
            if(pause)Timeline.Pause();else Timeline.Stop();
            ControlScene("source",mode);
        }
        private static bool MediaProblem(Exception e)
        {
            return e is IOException || e is InvalidDataException || e is FormatException || e is UnauthorizedAccessException ||
                e is InvalidOperationException || e is NotSupportedException || e is ArgumentException ||
                e is OverflowException || e is System.Security.SecurityException || e is ExternalException;
        }
        private bool Playable { get{return Ready && !disposed && !Failed && Visible && WindowState!=FormWindowState.Minimized &&
            Timeline!=null && Plan.Kind=="signal";} }

        internal bool StartTrack(string path,bool resume=false)
        {
            if(!Playable || (resume && selectedTrack==null))return false;
            DropSignal(!resume);
            try
            {
                var player=new SpectrumFile(path);
                track=player;
                long write=File.GetLastWriteTimeUtc(path).Ticks;
                if(resume && stamp!=write) {FinishSignal("changed");return false;}
                stamp=write;
                selectedTrack=path;chooseAgain=false;
                if(offset>=track.Duration)offset=0;
                start=clock.Elapsed.TotalSeconds-offset;
                lastSample=-1;
                Timeline.Play();ControlScene("source","track");TickSignal();
                return true;
            }
            catch(Exception e){if(!MediaProblem(e))throw;FinishSignal("bad");return false;}
        }
        private void SelectOutput()
        {
            if(VoicePolicy.Isolated || Output==null){FinishSignal("unavailable");return;}
            var owner=Plan;
            if(!SanityCheck.Confirm(this,"Connect output",
                "This reads all sound on the current Windows output, including calls and notifications. Analysis stays on this PC. No sound is saved.",
                "Use a silent WAV preview, or cancel. Pause, stop or close the visualiser to disconnect.") || owner!=Plan || !Playable)return;
            DropSignal(true);
            var slot=new Feed();
            try
            {
                outputLease=Output(value=>Interlocked.Exchange(ref slot.Last,value),()=>Interlocked.Exchange(ref slot.Lost,1));
                feed=slot;chooseAgain=true;lastSample=clock.Elapsed.TotalSeconds;
                Timeline.Play();ControlScene("source","live");
            }
            catch(Exception e){if(!MediaProblem(e))throw;FinishSignal("unavailable");}
        }
        private bool SignalAction(string action)
        {
            if(action=="pause"||action=="stop")
            {
                FinishSignal(action=="pause" && (selectedTrack!=null||chooseAgain)?"paused":"off");
                return true;
            }
            if(action!="play" && action!="replay" && action!="output" && action!="track")return false;
            if(!Playable||picking)return true;
            if(action=="play" && Timeline.Playing)return true;
            picking=true;
            try
            {
                if(action=="output"|| (chooseAgain && action!="track"))
                {
                    if(ReadingAudio)FinishSignal("paused");
                    SelectOutput();
                }
                else if(action!="track" && selectedTrack!=null)
                {
                    if(action=="replay"){DropSignal(false);offset=0;}
                    StartTrack(selectedTrack,true);
                }
                else if(action=="track")
                {
                    if(ReadingAudio)FinishSignal("paused");
                    if(VoicePolicy.Isolated)return true;
                    var owner=Plan;
                    using(var dialog=new OpenFileDialog{Title="Choose a track for a silent preview",Filter="Local WAV audio|*.wav",
                        Multiselect=false,RestoreDirectory=true,CheckFileExists=true})
                        if(dialog.ShowDialog(this)==DialogResult.OK && owner==Plan && Playable)StartTrack(dialog.FileName);
                }
                else ControlScene("source","choose");
                return true;
            }
            finally{picking=false;}
        }
        private void TickSignal()
        {
            var now=clock.Elapsed.TotalSeconds;
            if(now-lastSample<.039)return;
            var view=feed;
            var frame=SpectrumFrame.Silence;
            double duration=0,elapsed=0;
            if(view!=null)
            {
                if(Volatile.Read(ref view.Lost)!=0){FinishSignal("unavailable");return;}
                frame=Interlocked.Exchange(ref view.Last,null);
                if(frame==null)
                {
                    if(now-lastSample<.24)return;
                    frame=SpectrumFrame.Silence;
                    // WASAPI may deliver nothing while Windows is silent.
                    if(double.IsNegativeInfinity(lastSample))return;
                }
            }
            else if(track!=null)
            {
                elapsed=Math.Max(0,now-start);
                duration=track.Duration;
                if(elapsed>=duration){FinishSignal("end");return;}
                try{frame=track.Sample(elapsed);}
                catch(Exception e){if(!MediaProblem(e))throw;FinishSignal("bad");return;}
            }
            else return;
            lastSample=view!=null && frame==SpectrumFrame.Silence?double.NegativeInfinity:now;
            ControlScene("levels",new {level=frame.Level,bands=frame.Bands,peak=frame.PeakHz,
                time=(int)(elapsed*1000),duration=(int)(duration*1000)});
        }
    }
}
