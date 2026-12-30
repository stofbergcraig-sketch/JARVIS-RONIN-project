using System;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private CaptionCursor ReadCaptionPosition()
        {
            if(closing || mediaSession==null || mediaTimeline==null || !mediaTimeline.HasDuration ||
                mediaTitle==null || String.IsNullOrWhiteSpace(mediaTitle.Text))return null;
            var elapsed=mediaTimeline.Position(DateTimeOffset.UtcNow,mediaPlaying)-mediaTimeline.Start;
            return new CaptionCursor(mediaSession,mediaTitle.Text,elapsed.TotalMilliseconds,mediaPlaying);
        }
        private bool CaptionCommand(string q,string request,CommandSource source)
        {
            if(studio!=null&&!studio.IsDisposed&&studio.Plan!=null && studio.Plan.Kind=="captions")
            {
                var transport=Regex.Match(q,@"^(pause|stop|close|pin|unpin|play|resume|restart|replay) (?:the |my )?(?:live )?(?:captions|subtitles|caption overlay|translation)$");
                if(Regex.IsMatch(q,@"^(?:show|use) (?:the )?(?:original|translated) (?:captions|subtitles)$"))
                    return studio.Action(q.Contains("original")?"original":"translated");
                if(transport.Success)
                {
                    var op=transport.Groups[1].Value;
                    return studio.Action(op=="close"?"clear":op=="resume"?"play":op=="restart"?"replay":op);
                }
            }
            var ask=Regex.Match(q,@"^(?:please )?(?:(?:can|could|would) you )?(?:(?:start|show|open|enable|turn on|bring up) (?:me )?(?:the |my )?)?(?:(?:live |local |video |audio )?(?:captions|subtitles)|caption overlay|caption (?:this |my |the )?(?:video|audio|wav|clip)|(?<tr>translate (?:this |my |the )?(?:(?<lang>[a-z]{2,22}) )?(?:speech|audio|video|wav|clip|(?:live )?captions|subtitles)(?: (?:in)?to (?<dest>[a-z]{2,22}))?))$");
            if(!ask.Success)return false;
            string dest=ask.Groups["dest"].Value,lang=ask.Groups["lang"].Value;
            bool translating=ask.Groups["tr"].Success,pack=Platform.CaptionLanguage.Installed;
            bool timed=translating && (q.Contains("captions")||q.Contains("subtitles"));
            if(translating && dest=="")dest=lang=="english"?"spanish":"english";
            string language;
            switch(lang)
            {
                case "english":language="en";break;
                case "spanish":language="es";break;
                case "french":language="fr";break;
                case "german":language="de";break;
                case "portuguese":language="pt";break;
                case "italian":language="it";break;
                case "dutch":language="nl";break;
                case "chinese":language="zh";break;
                case "japanese":language="ja";break;
                case "russian":language="ru";break;
                case "live":case "":language=dest=="spanish"?"en":timed?"es":"auto";break;
                default:language="unsupported";break;
            }
            if(translating && (language=="unsupported" || (timed && language!="es" && language!="en") ||
                (dest=="spanish" && language!="en") || (dest!="english" && dest!="spanish") || lang==dest || (!pack && (dest=="spanish" || timed))))
            {
                ReportLocalReply(pack?"I can translate between English and Spanish here, or translate supported WAV speech into English.":
                    "I can translate WAV speech into English here if the multilingual model is available. For other languages, choose existing subtitles.",source);
                return true;
            }
            Append("You",request,ink);++studioGeneration;
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Studio · local captions"));
            ShowStudio(new ScenePlan("captions",translating?(dest=="spanish"?"Translate into Spanish":"Translate into English"):"Live captions",
                "On this PC  ·  No recording","Follow a player or preview silently",
                new string[0],new[]{SceneAsset.Json("data",new {translating,language,pack,available=Platform.LocalSpeech.CanCaption})},
                new SceneBeat("Choose a local file","Use existing subtitles or generate captions from a WAV.",60,speech:"")),source);
            return true;
        }
    }
}
