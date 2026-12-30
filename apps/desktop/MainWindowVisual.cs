using System;
using System.Linq;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private bool DiagramCommand(string q,CommandSource source)
        {
            if(studio==null||studio.IsDisposed||!studio.Ready||studio.Plan.Kind!="diagram")return false;
            if(q=="expand the map"||q=="expand the diagram"||q=="collapse the diagram"||q=="collapse the map"||
                q=="show as a list"||q=="show the whole diagram")
            {
                studio.Action("pause");
                studio.ControlScene(q.StartsWith("expand")?"expand":q.StartsWith("collapse")?"collapse":q=="show as a list"?"list":"map");
                return true;
            }
            var ask=Regex.Match(q,@"^(?<cmd>what is|what's|what does|tell me about|explain|highlight|select|zoom in on|focus on|how does) (?:the |a |an )?(?<item>[\w -]{1,42}?)(?: do| work| in detail)?$");
            if(!ask.Success)return false;
            var name=ask.Groups["item"].Value;
            string selected=studio.Selected;
            string term=name=="it"||name=="that"||name=="this"||name=="that node"||name=="selected node"?selected:
                name=="graphics processor"||name=="graphics card"?"gpu":name=="processor"?"cpu":name=="memory" && studio.Plan.Parts.Contains("ram")?"ram":name;
            var part=studio.Plan.Inventory.Values.FirstOrDefault(p=>p.Id==term || p.Name.Equals(term,StringComparison.OrdinalIgnoreCase));
            if(part==null)return false;
            int index=Array.FindIndex(studio.Plan.Beats,b=>b.Selection==part.Id);
            if(index<0)return false;
            studio.Timeline.Seek(index,0,false);
            string cmd=ask.Groups["cmd"].Value;
            if(cmd=="zoom in on" || cmd=="focus on")studio.ControlScene("focus",part.Id);
            else if(cmd!="select" && cmd!="highlight")ReportLocalReply(part.Purpose,source);
            return true;
        }

        private bool VisualCommand(string text,string q,CommandSource source)
        {
            if(studio!=null && !studio.IsDisposed && studio.Plan!=null &&
                (studio.Plan.Kind=="signal"||studio.Plan.Kind=="environment"))
            {
                var op=Regex.Match(q,@"^(pause|play|resume|stop|close) (?:the |this )?(?:(?:music )?visuali[sz]er|ambient view|wallpaper(?: preview)?|environment)$");
                if(op.Success)
                {
                    string cmd=op.Groups[1].Value;
                    return studio.Action(cmd=="resume"?"play":cmd=="close"?"clear":cmd);
                }
            }
            if(CaptionCommand(q,text,source) || DiagramCommand(q,source) || AtlasCommand(text,q,source) || CompareCommand(text,q,source))return true;
            var choice=VisualRequest.Plan(q);
            if(choice==null)return false;
            switch(choice.Mode)
            {
                case VisualMode.Music:
                case VisualMode.EnvironmentPreview:
                    Append("You",text,ink);++studioGeneration;
                    bool audio=choice.Mode==VisualMode.Music;
                    LocalRouting.Note(new RoutePlan(ReplyTier.Direct,audio?"Studio · music visualiser":"Studio · environment preview"));
                    ShowStudio(new ScenePlan(audio?"signal":"environment",audio?"Music visualiser":"Horizon",
                        audio?"Local analysis  ·  No recording":"Wallpaper preview  ·  Local scene",
                        audio?"Control playback in your media player":"Windows settings unchanged",
                        new string[0],new[]{SceneAsset.Json("data",new {ambient=!audio})},
                        new SceneBeat(audio?"Choose a source":"An evening tide",
                          audio?"Open a WAV for a silent preview, or connect to the sound playing on your PC.":"This is a preview. Try the different colours or use full screen. Escape brings you back.",60,speech:"")),source);
                    return true;
                case VisualMode.Screen:
                    return ShowGuideFor("open screen guide",source,false);
                case VisualMode.NamePart:
                    ReportLocalReply("Select a part in the workshop, or say “Scan the screen” and mark an area.",source);return true;
                case VisualMode.Private:
                    ReportLocalReply("Name a public topic, or attach the item to inspect it locally.",source);return true;
                case VisualMode.Clarify:
                    ReportLocalReply("Which subject would you like to see?",source);return true;
                case VisualMode.Manual:
                    OpenGuidedPage(new TopicSearch.Page {SourceUrl=TopicSearch.Manual,Kind="DOCUMENTATION",title="Blender reference manual"});
                    return true;
                case VisualMode.ExistingPage:return TourCommand("tour this website");
                case VisualMode.Assembly:
                    Append("You",text,ink);
                    PresentAssembly(choice.Model,source);return true;
                case VisualMode.Diagram:
                    Append("You",text,ink);
                    ++studioGeneration;
                    LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Studio · cited concept map"));
                    ShowStudio(choice.Map,source);
                    return true;
                case VisualMode.Read:
                    // Live encyclopaedia results keep their image credits,
                    // quota handling, browser review and film preference.
                    ReadVisual(choice.Subject,text,source);return true;
                default:return false;
            }
        }

        private async void ReadVisual(string topic,string text,CommandSource source)
        {
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Studio · public subject · Wikipedia"));
            var search=new TopicSearch{Topic=topic,Present=true};
            await ResearchTopic(search,text,source);
        }
    }
}
