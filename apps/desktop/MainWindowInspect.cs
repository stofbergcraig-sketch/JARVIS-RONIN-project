using Hermes.Core;
using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // Match a complete, local movement before the more general "dissect
        // <subject>" request. Spoken variants apply only to an open assembly.
        internal static int? AssemblySeparation(string q,CommandSource source)
        {
            if(string.IsNullOrWhiteSpace(q) || q.Length>92)return null;
            switch(q)
            {
                case "explode":case "dissect it":case "dissect this":case "take it apart":
                case "dissect this model":case "dissect this assembly":case "dissect the model":case "dissect the assembly":
                case "explode this model":case "explode this assembly":
                case "explode it":case "explode the assembly":case "explode the model":return 100;
                case "reassemble this model":case "reassemble this assembly":
                case "reassemble the model":case "reassemble the assembly":case "put that back together":
                case "reassemble it":case "reassemble":case "put it back together":return 0;
            }
            if(source==CommandSource.Voice)
            {
                if(q=="disseq this")return 100;
                if(q=="reassembly it" || q=="reassemble the module")return 0;
                if(q.StartsWith("exploded to ",StringComparison.Ordinal))q="explode it"+q.Substring("exploded".Length);
            }
            if(!q.StartsWith("set ",StringComparison.Ordinal) && !q.StartsWith("explode ",StringComparison.Ordinal))return null;
            // Normalise only the number in a complete movement command. A
            // minus sign, fraction, compound or unrelated sentence must fail.
            var amount=Regex.Match(q,@"\A(?:set (?:the )?separation|explode (?:it|(?:the|this) (?:assembly|model))) (?:to |by )?(?<n>[0-9]{1,3}|[a-z]+(?:[ -][a-z]+){0,2})\s*(?:%|per ?cent)\z");
            if(!amount.Success)return null;
            string value=amount.Groups["n"].Value;
            if(value[0]>='0' && value[0]<='9')return int.Parse(value,CultureInfo.InvariantCulture);
            int number;
            return LocalIntents.TrySpokenNumber(value,out number)?(int?)number:null;
        }

        // Resolve the name against the displayed asset. Dictation does not
        // supply file names, mesh indices, markup or executable actions.
        private bool InspectComponent(string q,CommandSource source)
        {
            var active=studio;
            if(active==null || active.IsDisposed || !active.Ready || active.Plan.Kind!="assembly" || q.Length>168)return false;
            var plan=active.Plan;
            if(q=="undo preview" || q=="undo view" || q=="undo the preview")return active.Action("preview-undo");
            var amount=AssemblySeparation(q,source);
            if(amount.HasValue)
            {
                int n=amount.Value;
                if(n>100 || plan.Parts.Count<2)ReportLocalReply(n>100?"Choose a separation from zero to one hundred per cent.":"This model has one part. You can rotate it to inspect the other side.",source);
                else active.ControlScene("separate",n/100.0);
                return true;
            }
            if(q=="scan"||q=="scan it"||q=="scan this"||q=="scan this model"||q=="scan the model"||q=="scan the assembly"||
                q=="scan the "+plan.Title.ToLowerInvariant()||q=="scan "+plan.Title.ToLowerInvariant() ||
                (q=="scan the gearbox"&&plan.Title=="Two-stage gearbox") || (q=="scan the bracket" && plan.Title=="Wall bracket"))
            {
                active.ControlScene("select","");
                active.Action("scan");
                var count=plan.Parts.Count;
                ReportLocalReply("The model contains "+count+(count==1?" part.":" parts.")+
                    (VisibleDesign!=null && VisibleDesign.Design.Editable?" I've marked its dimensions in the inspector.":" I'm showing the model data only."),source);
                return true;
            }
            var match=Regex.Match(q,@"^(?<op>show me|highlight|select|inspect|isolate|hide|reveal|scan|explain|what does|what is|what's) (?:the |this )?(?<part>[a-z0-9 -]{1,75}?)(?: do| for)?$");
            if(!match.Success)return false;
            string verb=match.Groups["op"].Value;
            string name=match.Groups["part"].Value;
            if(name=="all parts" || name=="everything")return false;
            StudioPart part;
            if(name=="that part" || name=="selected part" || name=="part" || name=="that component" ||
                name=="this part" || name=="selected component" || (name=="it" && (verb=="hide"||verb=="isolate"||verb=="reveal")))
            {
                if(!plan.Inventory.TryGetValue(active.Selected??"",out part))
                {ShowState("Select a component first.");active.Action("inspect");return true;}
            }
            else
            {
                name=Regex.Replace(name,@"\b(one|two|three|four|five|six|seven|eight|nine|ten)$",m=>
                    Array.IndexOf(new[]{"","one","two","three","four","five","six","seven","eight","nine","ten"},m.Value).ToString(CultureInfo.InvariantCulture));
                if(name=="lid"&&plan.Inventory.ContainsKey("lid"))name="housing cover";
                var found=plan.Inventory.Values.Where(p=>p.Name.Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(found.Length==0)
                {
                    found=plan.Inventory.Values.Where(p=>p.Name.StartsWith(name+" ",StringComparison.OrdinalIgnoreCase)).ToArray();
                    if(found.Length==0)return false;
                }
                if(found.Length>1)
                {
                    active.Action("inspect");ReportLocalReply("Which one? "+string.Join(", ",found.Take(4).Select(p=>p.Name))+".",source);
                    return true;
                }
                part=found[0];
            }
            active.ControlScene("select",part.Id);
            if(verb=="hide" || verb=="isolate" || verb=="reveal")return active.Action(verb);
            if(verb=="scan")active.Action("scan");
            if(verb=="scan" || verb=="explain" || verb.StartsWith("what",StringComparison.Ordinal))
                ReportLocalReply(part.Name+". "+part.Purpose,source);
            return true;
        }
    }
}
