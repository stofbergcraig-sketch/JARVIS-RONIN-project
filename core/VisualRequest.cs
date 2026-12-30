using System;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal enum VisualMode { Diagram, Assembly, Read, ExistingPage, Manual, Screen, NamePart, Private, Clarify, Music, EnvironmentPreview }

    // The job-specific parsers (editable CAD, geo, comparisons and local
    // attachments) have first refusal. A visual helper never guesses an
    // executable, public URL or device based on a noun.
    internal sealed class VisualRequest
    {
        internal readonly string Subject;
        internal readonly VisualMode Mode;
        internal readonly ScenePlan Map;
        internal readonly EngineeringModel.Demo Model;

        private VisualRequest(VisualMode mode,string topic="",ScenePlan map=null,EngineeringModel.Demo model=null)
        {Mode=mode;Subject=topic;Map=map;Model=model;}

        private const string Intro=@"^(?:please )?(?:(?:could|can|would|will) you (?:please )?)?";
        private static readonly Regex Action=new Regex(Intro+
            @"(?<verb>show off|dissect|break down|visualise|visualize|show me (?:how|inside)|give me (?:an? )?(?:visual tour|diagram|visual breakdown) of|scan) (?:me )?(?<target>.+)$");
        private static readonly Regex AvoidPublication=new Regex(
            @"\b(?:current|own|confidential|private|this|that|these|those|myself|your|yours|him|her|us|me|account|emails?|draft|file|spreadsheet|folder|document|desktop|screenshot|photo|notes?|medical|history of my|computer screen|window|monitor|clipboard|credentials?|messages?|password|login|contact|webcam|camera feed|web site|website|device|screen|attachment|phone number|recording|patient|customer|client|invoice|address|unreleased)\b|\.[a-z]{2,6}\b");
        internal static bool PublicSubject(string target)
        {
            return PublicQuery.Safe(target) && target.Length<=80 &&
                Regex.IsMatch(target,@"\A[\p{L}][\p{L}\p{M}\d '’\-]{1,79}\z") &&
                !AvoidPublication.IsMatch(target.ToLowerInvariant());
        }
        internal static VisualRequest Plan(string q)
        {
            if(String.IsNullOrWhiteSpace(q)||q.Length>240||Regex.IsMatch(q,@"[\p{C}]"))return null;
            if(Regex.IsMatch(q,Intro+@"(?:(?:open|show|start|launch) (?:the |a )?music visuali[sz]er|music visuali[sz]er|(?:show off|visuali[sz]e) (?:the |this |my |current |this current )?(?:track|song|audio|music)(?: playing)?)$"))
                return new VisualRequest(VisualMode.Music);
            if(Regex.IsMatch(q,Intro+@"(?:change (?:my|the) environment|(?:(?:set|open|preview|show|change to) (?:me )?(?:my |a |the )?)?(?:dynamic|animated|living) wallpaper(?: preview)?|wallpaper preview)$"))
                return new VisualRequest(VisualMode.EnvironmentPreview);
            // An explicit request for public material can use the card reader.
            // Plain filenames, aliases and personal pictures stay local.
            var read=Regex.Match(q,Intro+@"(?:bring|pull) up (?:the |some |a |an )?(?:public |online )?(?:pictures?|images?|facts?|sources?|public references?|articles?|research|information) (?:of|about|on|for) (?<topic>.+)$");
            if(read.Success)
            {
                string topic=read.Groups["topic"].Value.Trim();
                if(!PublicSubject(topic) || Regex.IsMatch(topic,@"\b(?:we|i|mine|ours|yesterday|personal|selfie|family|mother|mum|dad|sister|brother|neighbour|workplace|house|home|local|folder|downloads|project|client|my|our|work|assignment)\b"))
                    return new VisualRequest(VisualMode.Private);
                return new VisualRequest(VisualMode.Read,topic=="aluminum"?"aluminium":topic);
            }
            if(Regex.IsMatch(q,Intro+@"(?:bring|pull) up (?:the )?blender (?:manual|docs|website|documentation|reference manual)$"))
                return new VisualRequest(VisualMode.Manual);
            var m=Action.Match(q);
            if(!m.Success)return null;
            var verb=m.Groups["verb"].Value;
            var target=m.Groups["target"].Value.Trim();
            if(verb=="scan")
            {
                if(Regex.IsMatch(target,@"^(?:(?:on )?(?:the |my |this |current |active |selected )*)?(?:desktop|screen(?: area)?|display|window|monitor|error|screen selection|region)$"))
                    return new VisualRequest(VisualMode.Screen);
                if(Regex.IsMatch(target,@"\b(?:apps|file|document|attachments?|virus|folder|computer|drive|reminders|notes|code|network|disk|messages|text)\b"))return null;
                return new VisualRequest(VisualMode.NamePart);
            }
            if(Regex.IsMatch(target,@"^(?:(?:the |this |current |open )+)(?:page|site|website)$"))return new VisualRequest(VisualMode.ExistingPage);
            if(Regex.IsMatch(target,@"^(?:the )?blender (?:website|manual|documentation|reference manual)$"))
                return new VisualRequest(VisualMode.Manual);
            if(Regex.IsMatch(target,@"^(?:(?:your |my )?(?:cad|research|online research|engineering|mechanical engineering|drawing) (?:skills?|abilities|capabilities)|(?:your |online )?research |(?:the |a )?topic |what you know |(?:this|the) (?:song|music|track(?! rod\b))|(?:a |the )?(?:movie|flight) (?:to|from))"))return null;
            string subject=Regex.Replace(target,@"^(?:how |what makes |the inside of |inside |the internals of )?(?:an? |the )?","");
            // Preserve the original CPU walkthrough. Explicit requests for a
            // 3D model or exploded view still select the desktop assembly.
            if(verb=="show off" && (subject=="computer"||subject=="pc"||subject=="computers"))
                return new VisualRequest(VisualMode.Diagram,subject,ConceptScene.For(subject));
            // In a noun phrase, "public works" and "piece of work" are complete
            // subjects. Only discard a trailing verb after checking that reading.
            if((verb=="show off" || verb.StartsWith("visual",StringComparison.Ordinal)) &&
                !target.StartsWith("how ",StringComparison.Ordinal) && Regex.IsMatch(subject,@" (?:works?|ticks?)$"))
            {
                var complete=ConceptScene.Offline(subject);
                if(complete!=null)return new VisualRequest(VisualMode.Diagram,subject,complete);
            }
            subject=Regex.Replace(subject,@"(?: works?| ticks?| in (?:3d|detail)| is made| from the inside)$","").Trim();
            if(verb=="show off" && !target.StartsWith("how ",StringComparison.Ordinal) &&
                !Regex.IsMatch(target,@" (?:works?|ticks?|is made)$"))
            {
                var built=EngineeringModel.Demo.Make(subject);
                if(built!=null && !Regex.IsMatch(subject,@"^(?:|something|part|product|assembly|model)$"))
                    return new VisualRequest(VisualMode.Assembly,subject,null,built);
            }
            var map=ConceptScene.For(subject);
            if(map!=null)return new VisualRequest(VisualMode.Diagram,subject,map);
            if(!Regex.IsMatch(subject,@"^(?:|something|part|product|assembly|model)$"))
            {
                var demo=EngineeringModel.Demo.Make(subject);
                if(demo!=null)return new VisualRequest(VisualMode.Assembly,subject,null,demo);
            }
            if(verb=="show off" || verb.StartsWith("visual",StringComparison.Ordinal))
            {
                map=ConceptScene.Offline(subject);
                if(map!=null)return new VisualRequest(VisualMode.Diagram,subject,map);
            }
            if(verb=="break down" || verb.StartsWith("show me ",StringComparison.Ordinal))return null;
            if(!PublicSubject(subject))return new VisualRequest(VisualMode.Private);
            if(Regex.IsMatch(subject,@"^(?:it|that|something|part|product|assembly|model|a topic|anything|a design|topic|stuff)$"))
                return new VisualRequest(VisualMode.Clarify);
            return new VisualRequest(VisualMode.Read,subject=="aluminum"?"aluminium":subject);
        }
    }
}
