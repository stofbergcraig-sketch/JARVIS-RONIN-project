using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Hermes.Core;

namespace Hermes.Storage
{
    internal sealed class DisplayProfiles : PersonalRecord
    {
        public sealed class Binding
        {
            public string Topology {get;set;}
            public string Name {get;set;}
            public string Label {get;set;}
            public string Layout {get;set;}
            public string Targets {get;set;}
            public bool Automatic {get;set;}
            public bool OtherScreens {get;set;}
            public override string ToString(){return Name+"    ·    "+Label+(Automatic?"    ·    Auto":"    ·    Manual");}
        }
        public List<Binding> Rules {get;set;}
        public DisplayProfiles(){Rules=new List<Binding>();}
        internal override void Check()
        {
            Ensure(Rules!=null && Rules.Count<=16);
            var seen=new HashSet<string>();
            foreach(var r in Rules)
            {
                Ensure(r!=null && ValidText(r.Name,100) && !String.IsNullOrEmpty(r.Name) && WorkspaceSlot.Name(r.Name)==r.Name &&
                    ValidText(r.Label,180) && new[]{r.Topology,r.Layout,r.Targets}.All(s=>s!=null && Regex.IsMatch(s,@"\A[A-F0-9]{64}\z")) && seen.Add(r.Topology));
            }
        }
        internal Binding Find(string topology){return Rules.FirstOrDefault(r=>r.Topology==topology);}
        internal static string Stamp(IEnumerable<string> rows)
        {
            string text=String.Concat(rows.Select(s=>s.Length.ToString(CultureInfo.InvariantCulture)+":"+s));
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");
        }
        internal static string LayoutStamp(IEnumerable<WorkspaceSlot> slots)
        {return Stamp(slots.Select(x=>x.Encode()));}
        internal static string TargetStamp(IEnumerable<WorkspaceSlot> slots,IDictionary<string,LaunchCandidate> apps)
        {
            var rows=new List<string>();
            foreach(var slot in slots)
            {
                LaunchCandidate app;
                if(!apps.TryGetValue(slot.Alias,out app) || app.Capability!=Capability.App || app.Alias!=slot.Alias)return null;
                rows.Add(app.Alias);rows.Add(app.Target);rows.Add(app.Identity??"");
            }
            return Stamp(rows);
        }
        internal static bool Allowed(Binding rule,string topology,IList<WorkspaceSlot> slots,
            IDictionary<string,LaunchCandidate> apps,int[] screens,bool automatic)
        {
            return rule!=null && rule.Topology==topology && (!automatic || rule.Automatic) &&
                slots!=null && slots.Count>0 && slots.Count<=8 && rule.Layout==LayoutStamp(slots) &&
                slots.All(s=>screens.Contains(s.Monitor) && WorkspaceSlot.Allowed(s.Monitor,rule.OtherScreens)) &&
                rule.Targets!=null && rule.Targets==TargetStamp(slots,apps);
        }
    }
}
