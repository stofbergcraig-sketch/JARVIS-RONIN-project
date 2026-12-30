using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private MissionWindow missionWindow;
        private Mission packWork;
        private MissionNotices notices=new MissionNotices();
        private PackRecord pack=new PackRecord();
        private Timer agendaTick;
        private bool packUnavailable;
        internal DialogueOptions LinkStyle {get{return assistant==null?null:assistant.Dialogue;}}
        internal Mission[] Jobs {get{return missions.All;}}
        internal int PackSize {get{return packUnavailable?-1:pack.Entries.Length;}}
        internal bool BuildingPack {get{return packWork!=null && packWork.Active;}}
        internal MissionNotices CurrentNotices {get{return notices.Copy();}}
        internal string MissionStatus()
        {
            string route=LocalRouting.Serving;
            string pending=(launchRequest!=null||checkpoint.Pending||SanityCheck.Open(this))?"Decision needed":
                hasTurn?"Answering":VoiceIsActive?"Voice active":"Ready";
            return pending+"    ·    Local Ollama  /  "+(route??"idle")+
                (LocalRouting.Waiting>0?"  ·  queued "+LocalRouting.Waiting:"")+
                (planWork!=null?"  ·  Local planner active":"")+
                (ResearchPending?"  ·  Public research active":"")+
                (OnlineSpeech?"    ·    Speech configured for Microsoft + local RVC":"");
        }
        private void ShowMissions()
        {
            if(assistant==null || settings==null){ShowState("Local storage is unavailable.");return;}
            if(missionWindow==null||missionWindow.IsDisposed)
            {
                missionWindow=new MissionWindow(this);
                missionWindow.Show(this);
            }
            else
            {
                if(missionWindow.WindowState==FormWindowState.Minimized)missionWindow.WindowState=FormWindowState.Normal;
                missionWindow.Activate();
            }
        }
        private bool TryMission(string text,CommandSource source)
        {
            string q=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant().TrimEnd(' ','.','!','?'));
            if(Regex.IsMatch(q,@"^(?:(?:open|show(?: me)?|bring up|start|pair) )?(?:my |the )?(?:local link|companion link|companion page)$"))
            {
                ShowMissions();
                if(missionWindow!=null && !missionWindow.IsDisposed)missionWindow.OpenLink();
                return true;
            }
            if(Regex.IsMatch(q,@"^(?:close|disconnect|stop|end|revoke) (?:my |the )?(?:local link|companion link)$"))
            {
                if(missionWindow!=null && !missionWindow.IsDisposed)missionWindow.Disconnect();
                ShowState("Local link closed. Workshop jobs are unchanged.");
                return true;
            }
            if(SystemRequest(q))return true;
            if(Regex.IsMatch(q,@"^(?:(?:open|show(?: me)?|launch|bring up) )?(?:the )?(?:mission control|background jobs|job queue)$"))
            {
                ShowMissions();return true;
            }
            if(q=="pause proactive mode"||q=="resume proactive mode")
            {
                var prefs=CurrentNotices;
                prefs.Paused=q[0]=='p';
                string message=SaveNotices(prefs);
                if(missionWindow!=null&&!missionWindow.IsDisposed)missionWindow.SyncPaused(notices.Paused);
                ReportLocalReply(message,source);return true;
            }
            var match=Regex.Match(q,@"^(prepare|start|make|build|pause|stop|cancel|resume|continue) (?:(?:my|the|a) )?workshop pack$");
            if(!match.Success)return false;
            string action=match.Groups[1].Value;
            if(action=="stop"||action=="cancel"||action=="pause")
            {
                if(!BuildingPack)ShowState("No workshop pack is running.");
                else if(action!="pause")packWork.Cancel();
                else if(packWork.CanPause){packWork.RequestPause();ShowState("Pausing after this design");}
                else ShowState("Already pausing or on the final design.");
            }
            else
            {
                ShowMissions();
                if(action=="resume"||action=="continue")
                {
                    if(PackSize<1||PackSize==3){ShowState("There is no unfinished checkpoint.");return true;}
                    RunPack(true);
                }
                else RunPack(false);
            }
            return true;
        }
        internal async void RunPack(bool resume)
        {
            if(packUnavailable||BuildingPack||closing||IsDisposed||resume&&(PackSize<1||PackSize>2))return;
            var checkpointCopy=resume?pack:new PackRecord();
            int start=checkpointCopy.Entries.Length;
            int total=WorkshopPack.Kinds.Length;
            if(!SanityCheck.Confirm(this,resume?"Resume":"Build pack",
                "FreeCAD will use memory and disk for "+(total-start)+" new editable studies in Studio. Each design runs separately. "+
                (resume?"I'll check the earlier files first.":"The next checkpoint replaces the previous bookmark. Earlier files stay on disk."),
                "Keep working without starting this job, or make a single model instead."))return;
            if(closing||IsDisposed||BuildingPack)return;
            var job=missions.Begin("Workshop pack","FreeCAD",total);
            if(job==null){ShowState("All three job slots are occupied.");return;}
            packWork=job;
            string root=assistant.DataDirectory;
            UpdateActions();
            bool checking=resume;
            try
            {
                LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"FreeCAD · local study pack"));
                if(resume)
                {
                    await missions.Run(job,()=>{
                        job.Step("Checking saved files");
                        for(int j=0;j<start;j++){job.Token.ThrowIfCancellationRequested();WorkshopPack.Reopen(root,checkpointCopy,j);}
                        return true;
                    });
                    job.Token.ThrowIfCancellationRequested();
                    job.Verified(start);checking=false;
                }
                for(int i=start;i<total;i++)
                {
                    var request=CadDesign.Make(WorkshopPack.Kinds[i]);
                    string title=request.Title;
                    string stamp=await missions.Run(job,()=>{
                        job.Step(title+" · Starting");
                        var result=EngineeringWorker.Make(root,request,null,phase=>job.Step(title+" · "+PhaseName(phase)),job.Token);
                        job.Token.ThrowIfCancellationRequested();
                        return WorkshopPack.Stamp(result.Folder);
                    });
                    job.Token.ThrowIfCancellationRequested();
                    if(closing||IsDisposed){job.End(MissionPhase.Cancelled,"Closed");return;}
                    var next=new PackRecord{Entries=checkpointCopy.Entries.Concat(new[]{stamp}).ToArray()};
                    settings.SavePack(next);
                    pack=checkpointCopy=next;
                    job.Verified(i+1);
                    if(!closing&&IsHandleCreated)BeginInvoke(new Action(SyncWorkshopActivity));
                    job.Step(title+" · Checked and saved");
                    if(job.PauseRequested && i+1<total)
                    {
                        job.End(MissionPhase.Paused,"Paused at a verified checkpoint");
                        return;
                    }
                }
                job.End(MissionPhase.Finished,"3 studies saved · Select a model below");
            }
            catch(OperationCanceledException){job.End(MissionPhase.Cancelled,"Cancelled");}
            catch(Exception e)
            {
                if(e is OutOfMemoryException)throw;
                job.End(MissionPhase.Failed,checking?"Checkpoint changed or missing. Start a new pack to keep the old files.":
                    Program.IsStorageError(e)?"Could not save or verify this step. Earlier files are intact.":JobFailure(e));
            }
            finally
            {
                if(packWork==job)packWork=null;
                if(!closing && !IsDisposed){UpdateActions();MissionCompleted(job);}
            }
        }

        internal async void OpenPack(int index)
        {
            if(closing||IsDisposed||index<0||index>=PackSize)return;
            string root=assistant.DataDirectory;
            var snapshot=pack;
            int generation=++studioGeneration;
            try
            {
                var study=await Task.Run(()=>WorkshopPack.Reopen(root,snapshot,index));
                // Post the transition through the window that owns the STA. A modal
                // approval can unwind the caller's temporary synchronisation context.
                if(closing||IsDisposed||!IsHandleCreated)return;
                BeginInvoke(new Action(()=>{
                    if(generation!=studioGeneration||closing||IsDisposed)return;
                    design=study;transmission=false;cadRevisions.Clear();BenchChanged();PresentDesign(CommandSource.Desktop);
                }));
            }
            catch(Exception error)
            {
                if(error is OutOfMemoryException)throw;
                if(closing||IsDisposed||!IsHandleCreated)return;
                try{BeginInvoke(new Action(()=>{
                    if(!closing && generation==studioGeneration && missionWindow!=null&&!missionWindow.IsDisposed)
                        missionWindow.Result("Saved files changed or unavailable. Nothing opened.");
                }));}catch(InvalidOperationException){}
            }
        }
        private void StartMissionNotices()
        {
            if(settings==null||assistant==null)return;
            agendaTick=new Timer{Interval=12000};
            agendaTick.Tick+=delegate{CheckAgenda(DateTime.Now);};
            try {pack=settings.ReadPack();}
            catch(Exception error){if(error is OutOfMemoryException)throw;packUnavailable=true;}
            try {notices=settings.ReadMissionNotices();}
            catch(Exception error)
            {
                if(error is OutOfMemoryException)throw;
                notices.Paused=true;ShowState("Automatic notices paused. Check Mission control.");return;
            }
            agendaTick.Enabled=notices.Agenda&&!notices.Paused;
            if(notices.OnLaunch && CanOfferNotice(DateTime.Now))
            {
                using(var process=Process.GetCurrentProcess())
                    AppendCore(HermesTheme.AssistantName,"Local session open · "+(process.WorkingSet64>>20)+" MiB in use · "+
                        (MicrophoneBlocked?"microphone blocked":"microphone enabled"),subdued,false);
            }
        }
        private void EndMissionNotices()
        {
            if(agendaTick!=null){agendaTick.Dispose();agendaTick=null;}
        }
        internal string SaveNotices(MissionNotices next)
        {
            try
            {
                next.LastDay=notices.LastDay;
                next.Check();
                settings.SaveMissionNotices(next);
                notices=next.Copy();
                if(agendaTick!=null)agendaTick.Enabled=notices.Agenda&&!notices.Paused;
                if((notices.Paused||!notices.Allowed(DateTime.Now))&&automaticBriefing)CancelBriefing();
                return notices.Paused?"Proactive notices paused.":"Preferences saved. Only selected notices will run.";
            }
            catch(Exception e)
            {
                if(e is OutOfMemoryException)throw;
                return "Could not save. Check local storage and choose distinct quiet hours.";
            }
        }
        private bool CanOfferNotice(DateTime local)
        {
            return !closing&&!IsDisposed&&!QuietNotifications&&notices.Allowed(local);
        }
        private void MissionCompleted(Mission job)
        {
            if(job.Phase==MissionPhase.Finished || job.Phase==MissionPhase.Failed)
                AddRecap(job.Phase==MissionPhase.Finished?"Finished":"Needs attention",job.Name,DateTime.UtcNow);
            if(job.Phase!=MissionPhase.Finished||!notices.Completion||!CanOfferNotice(DateTime.Now))return;
            ShowState(job.Name+" complete · Mission control");
            if(job.Total!=0&&!hasTurn)AppendCore(HermesTheme.AssistantName,job.Name+" complete. Open your studies in Mission control.",ink,false);
        }
        internal bool CheckAgenda(DateTime local)
        {
            if(!CanOfferNotice(local)||hasTurn||(voice!=null&&voice.IsTurnActive)||!notices.Due(local,DailyBriefing.Day(local)))return false;
            try
            {
                int count=settings.ListScheduled().Count(r=>!r.Timer && r.DueUtc.ToLocalTime().Date==local.Date);
                var sent=notices.Copy();
                sent.LastDay=DailyBriefing.Day(local);
                settings.SaveMissionNotices(sent);
                notices=sent;
                AppendCore(HermesTheme.AssistantName,"Today's agenda · "+count+(count==1?" reminder.":" reminders.")+
                    " Say “Brief me” for details.",ink,false);
                return true;
            }
            catch(Exception e)
            {
                if(e is OutOfMemoryException)throw;
                if(agendaTick!=null)agendaTick.Stop();
                ShowState("Agenda unavailable · check Mission control");return false;
            }
        }
    }
}
