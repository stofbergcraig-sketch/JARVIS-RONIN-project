using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // A visit to the composer mustn't forget which of two open views was
        // last used. No focus hooks, global keyboard handlers or extra timer.
        private Form lastPresentation;
        private void TrackPresentation(Form view)
        {
            lastPresentation=view;
            view.Activated+=delegate{lastPresentation=view;};
            view.Disposed+=delegate{if(lastPresentation==view)lastPresentation=null;};
        }
        private bool ShowingStudio {get{return studio!=null&&!studio.IsDisposed&&studio.Visible;}}
        private bool ShowingResearch {get{return topicWindow!=null&&!topicWindow.IsDisposed&&topicWindow.Visible;}}
        private bool ResearchInFront {get{return ShowingResearch && (!ShowingStudio||lastPresentation==topicWindow);}}

        private static bool ClearDeckRequest(string words)
        {
            return words=="clear the deck" || words=="clear deck" || words=="clear the decks" ||
                words=="dismiss the visuals" || words=="close the visual panels";
        }
        private void ClearDeck()
        {
            // Keep the user's own windows, grants, paired sessions, in-flight
            // work, unsent drafts and the last verified design intact.
            if(viewPlanning)CancelSessionPlan();
            StopStudio(true);
            EndResearch();
            PausePilot();
            if(visualHelp!=null && !visualHelp.IsDisposed)visualHelp.Close();
            if(siteView!=null && !siteView.IsDisposed && siteView.Guiding)
            {
                siteView.MoveTour("stop");
                if(siteView==guidedPreview && !siteView.HasWatch)siteView.Close();
            }
            if(cadShow!=null && !cadShow.IsDisposed && cadShow.IsDemo)cadShow.Close();
            if(missionWindow!=null && !missionWindow.IsDisposed && !missionWindow.LinkActive)missionWindow.Close();
            ExitDream();
            ShowState(missions.Busy?"Deck cleared · jobs continue in Mission control":
                PhoneActive?"Deck cleared · phone still connected":
                missionWindow!=null && !missionWindow.IsDisposed && missionWindow.LinkActive?
                "Deck cleared · local link still active":"Deck cleared");
        }

        private bool CancelWorkshopJob()
        {
            var running=missions.All.Where(job=>job.Active).ToArray();
            if(running.Length==0)return false;
            if(running.Length>1)
            {
                ShowMissions();
                ShowState("Choose the job to cancel in Mission control.");
            }
            else
            {
                running[0].Cancel();
                ShowState("Stopping "+running[0].Tool);
            }
            return true;
        }

        private bool SceneTransport(string q)
        {
            string op;
            switch(q)
            {
                case "pause":case "pause it":case "pause that":op="pause";break;
                case "resume":case "resume it":case "resume that":op="play";break;
                case "show that again":case "show me that again":case "replay that":case "replay":op="replay";break;
                case "stop":case "stop, "+RoninIdentity.Key:op="stop";break;
                case "cancel":case "cancel that":case "cancel the scene":case "cancel this scene":op="clear";break;
                default:return false;
            }
            bool exactScene=q.EndsWith(" scene",StringComparison.Ordinal);
            if(!exactScene && siteView!=null && !siteView.IsDisposed && siteView.Guiding &&
                (!siteView.StoppedReading || lastPresentation==siteView || !(ShowingStudio||ShowingResearch)))
            {
                if(op=="play"||op=="pause")
                {
                    if(siteView.StoppedReading==(op=="play"))siteView.MoveTour(op=="play"?"resume":"pause");
                }
                else siteView.MoveTour(op=="replay"?"start":"stop");
                return true;
            }
            if(!exactScene && ResearchInFront)
            {
                if(op=="clear" || op=="stop" && playTopic==null)EndResearch();
                else if(playTopic==null)ShowState("Still looking that up. Say “Cancel” to close it.");
                else if(op=="replay" && stepTopic!=null)stepTopic(0);
                else playTopic(op=="play");
                return true;
            }
            if(!ShowingStudio)return false;
            if(op=="clear"||op=="stop")StopStudio(op=="clear");
            else if(!studio.Action(op))ShowState("This view has no playback control available.");
            return true;
        }

        private bool SceneRequest(string q,CommandSource source)
        {
            if(SceneTransport(q))return true;
            if(q=="guide me" || q=="walk me through this" || q=="guide me on screen")
            {
                if(q!="guide me on screen" && ((siteView!=null&&!siteView.IsDisposed&&siteView.PageReady)||tourTopic!=null))
                    return TourCommand("tour this page");
                // Preserve the hands-on, cropped instruction flow when no page is in scope.
                if(q=="walk me through this")return TryVisualHelp(q,source,false);
                return ShowGuideFor("open screen guide",source,false);
            }
            if(Regex.IsMatch(q,@"^take over(?: .+)?$"))
            {
                // Opening the scope picker grants no control. An intervening
                // takeover always releases any operation currently in flight.
                var panel=OwnedForms.OfType<PilotPanel>().FirstOrDefault();
                if(panel!=null && panel.Controlling)
                {
                    panel.Offer("stop pilot");ShowState("Paused · control returned to you");return true;
                }
                if(TryPilotCommand(q,source,false))return true;
                ShowState("Choose a supported window first. Try “Take over Calculator”.");return true;
            }
            if(q=="pause"||q=="resume")
            {
                if(BuildingPack || q=="resume"&&PackSize>0&&PackSize<3 && focusCountdown.Kind==CountdownKind.None)
                    return TryMission(q+" workshop pack",source);
            }
            return false;
        }
    }
}
