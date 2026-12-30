using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private SceneDesk studio;
        private int studioGeneration;
        private string studioProduct;
        private int exampleGeneration=-1;
        private bool exampleIsSurface;
        private bool studioVoice;
        private bool StudioSpeakingAllowed()
        {
            return !closing && !QuietSpeech && !ScreenInUse && !VoicePolicy.Isolated && voice!=null &&
                (studioVoice || assistant.Preferences.ReadTypedReplies) && assistant.Preferences.VoiceVolume>0;
        }
        private void ShowStudio(ScenePlan plan,CommandSource source,string product=null,bool separate=false)
        {
            if(closing||IsDisposed||assistant==null)return;
            CancelForecast();
            placeQuestion=null;journey=null;
            if(studio==null || studio.IsDisposed || studio.Failed)
            {
                if(studio!=null && !studio.IsDisposed)studio.Close();
                SceneDesk view;
                try {view=new SceneDesk(assistant.DataDirectory){Icon=Icon};}
                catch(Exception error)
                {
                    if(!Program.IsStorageError(error))throw;
                    ShowState("Studio couldn't open its private folder.");return;
                }
                studio=view;
                TrackPresentation(view);
                view.Allowed=StudioSpeakingAllowed;
                view.MetricsAllowed=()=>allowed;
                view.Output=outputMeter.Spectrum;
                view.CaptionPosition=ReadCaptionPosition;
                if(settings!=null)view.FolderGrants=()=>settings.ListGrants(Capability.Folder);
                view.Reference=url=>{if(TopicSearch.ReadOnlyLink(url)!=null)ReviewSource(url);};
                view.Notice=line=>{if(!closing)ShowState(line);};
                view.Say=line=>!hasTurn && !voice.SpeechInFlight ? voice.ReadCue(line):null;
                view.Busy=lease=>voice!=null && voice.PlayingCue(lease);
                view.Silence=lease=>{if(voice!=null)voice.EndCue(lease);};
                view.HandleCreated+=delegate{ApplyDarkFrame(view.Handle);};
                view.Disposed+=delegate{
                    if(studio!=view)return;
                    CancelForecast();journey=null;studio=null;studioProduct=null;
                    if(!closing)UpdateActions();
                };
            }
            if(playTopic!=null)playTopic(false);
            if(siteView!=null&&!siteView.IsDisposed&&siteView.Guiding)siteView.MoveTour("pause");
            studioVoice=source==CommandSource.Voice;
            lastPresentation=studio;
            studioProduct=product;
            exampleGeneration=-1;
            studio.StartPlan(plan,assistant.Preferences.ReduceMotion || !DesktopButton.SurfaceMotionEnabled,!StudioSpeakingAllowed(),separate);
            if(!studio.Visible)studio.Show(this);
            if(studio.WindowState==FormWindowState.Minimized)studio.WindowState=FormWindowState.Normal;
            studio.Activate();
            ShowState("Studio · "+plan.Title);
        }
        private async void PresentAssembly(EngineeringModel.Demo demo,CommandSource source,bool separate=false)
        {
            var generation=++studioGeneration;
            ShowState("Preparing "+demo.Title.ToLowerInvariant()+"…");
            try
            {
                var plan=await Task.Run(()=>demo.Mesh.Showcase(demo.Title,demo.Explanation,demo.IsSurface?"CC0 geometry · "+demo.SurfaceAuthor:"Local geometry · "+RoninIdentity.Display+" workshop",demo.IsSurface));
                if(!closing && !IsDisposed && generation==studioGeneration)
                {
                    ShowStudio(plan,source,demo.Title,separate && plan.Parts.Count>1);
                    if(studio!=null && !studio.IsDisposed && studio.Plan==plan)
                    {
                        exampleGeneration=generation;
                        exampleIsSurface=demo.IsSurface;
                    }
                    if(separate && plan.Parts.Count==1)
                        ReportLocalReply("This model has one mesh group. I’ve opened it for inspection.",source);
                }
            }
            catch(Exception e)
            {
                if(!(e is InvalidDataException || e is ArgumentException || e is IOException || e is InvalidOperationException))throw;
                if(!closing&&!IsDisposed&&generation==studioGeneration)ShowState("That assembly couldn't be displayed.");
            }
        }
        private void StopStudio(bool clear)
        {
            ++studioGeneration;
            CancelForecast();placeQuestion=null;
            if(studio!=null && !studio.IsDisposed)studio.Action(clear?"clear":"stop");
        }
        private bool StudioCommand(string text,CommandSource source)
        {
            var q=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant().TrimEnd(' ','.','!','?'));
            if(q=="what can you show off" || q=="what can you demonstrate" || q=="what models can you show" ||
                q=="what can you explode" || q=="what can you show me in cad")
            {
                Append("You",text,ink);
                OfferCatalogue(source);
                return true;
            }
            if(q=="show the model catalogue" || q=="show model catalogue" || q=="open model catalogue" ||
                q=="show the model catalog" || q=="show the cad catalogue" || q=="show me your models")
            {
                Append("You",text,ink);
                ChooseCatalogueModel(source);
                return true;
            }
            if(SceneRequest(q,source))return true;
            if(q=="clear the studio"||q=="dismiss the scene"||q=="close studio"||
                q=="close the studio"||q=="close the workshop")
            {
                StopStudio(true);
                ShowState("Studio cleared");return true;
            }
            // “Show the CAD files” refers to this export. A general filename
            // search here would replace the assembly and its playback position.
            if(ShowWorkshopOutput(q) || BrowseDocuments(q,source))return true;
            if(InspectComponent(q,source) || WorkshopCommand(text,q,source))return true;
            // A request to take an object apart must never become a public
            // search for the entire sentence. Look only in our local catalogue.
            string productToOpen;
            if(WorkshopRequest.Inspect(q,out productToOpen))
            {
                var demo=EngineeringModel.Demo.Make(productToOpen);
                Append("You",text,ink);
                workQuestion=null;
                if(demo==null)OfferCatalogue(source);
                else PresentAssembly(demo,source,true);
                return true;
            }
            if(VisualCommand(text,q,source))return true;
            var intro=Regex.Match(q,@"^(?:(?:show|open|launch|start|play) (?:the )?(?:3d |cinematic )?(?:studio|workshop)(?: (?:demo|scene))?(?: (?:of|with|for))?|show (?:me )?(?:the |a |an )?(?:cinematic|interactive) (?:model|assembly|view) of)(?: (?:the |a |an )?(?<item>[a-z -]{1,44}))?$");
            if(intro.Success)
            {
                var product=intro.Groups["item"].Value.Trim();
                var demo=EngineeringModel.Demo.Make(product==""?"bearing":product);
                if(demo==null)return false;
                Append("You",text,ink);
                PresentAssembly(demo,source);return true;
            }
            if(studio==null||studio.IsDisposed)return false;
            switch(q)
            {
                case "pause the scene":case "pause scene":case "pause the presentation":case "pause workshop":return studio.Action("pause");
                case "play the scene":case "resume the scene":case "resume scene":case "continue the presentation":return studio.Action("play");
                case "stop the scene":case "stop scene":case "stop the presentation":StopStudio(false);return true;
                case "mute the scene":case "mute narration":return studio.Action("silent");
                case "unmute the scene":case "unmute narration":return studio.Action("sound");
                case "next chapter":case "skip this chapter":case "next scene":return studio.Action("skip");
                case "replay the scene":case "replay scene":case "replay the presentation":return studio.Action("replay");
                case "reset view":case "reset the view":case "reset the scene":return studio.Action("reset");
                case "inspect the scene":case "inspect":case "show the parts":return studio.Action("inspect");
                case "full screen studio":case "full screen scene":if(!studio.Full)studio.Action("full");return true;
                case "window the studio":if(studio.Full)studio.Action("full");return true;
            }
            if(!studio.Ready || studio.Plan.Kind!="assembly")return false;
            switch(q)
            {
                case "xray":case "x ray it":case "x-ray it":case "toggle x-ray":case "x-ray mode":case "x ray":case "x-ray":case "x ray mode":return studio.Action("xray");
                case "isolate that part":case "isolate it":return studio.Action("isolate");
                case "show all parts":case "reveal everything":return studio.Action("all");
            }
            return false;
        }
    }
}
