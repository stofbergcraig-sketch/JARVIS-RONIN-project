using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // Deliberately session-only. Never put query strings in the activity log.
    internal sealed class WebDecision
    {
        internal readonly Uri Address;
        internal readonly bool SignIn;
        internal WebDecision(Uri address,bool signIn)
        {
            if (address == null || !address.IsAbsoluteUri || SiteWatch.Address(address.AbsoluteUri) == null ||
                address.Scheme != Uri.UriSchemeHttps || address.UserInfo != "" || address.Port != 443 ||
                address.AbsoluteUri.Length > 2048 || address.OriginalString.Any(Char.IsControl))
                throw new ArgumentException("Review requires a public HTTPS destination.");
            Address = address;
            SignIn = signIn;
        }
        public override string ToString() { return (SignIn ? "Sign in manually" : "Review page") + " · " + Address.IdnHost; }
        internal string Description
        {
            get
            {
                return "Destination   " + Address.IdnHost + "\r\n\r\nRequest   GET " +
                    Address.GetComponents(UriComponents.PathAndQuery,UriFormat.UriEscaped) +
                    "\r\n\r\nOpen once in the " + RoninIdentity.Display + " browser. The site may receive cookies and redirect you. " +
                    "No attachment or chat is added. Check the full address and search terms before opening. " +
                    "You handle any sign-in. Review later keeps this request until " + RoninIdentity.Display + " closes.";
            }
        }
        internal bool Matches(Uri target)
        {
            return target != null && target.IsAbsoluteUri && String.Equals(target.AbsoluteUri,Address.AbsoluteUri,StringComparison.Ordinal);
        }
        internal void Hold(List<WebDecision> list)
        {
            list.RemoveAll(r => r.Matches(Address));
            list.Insert(0,this);
            if (list.Count > 12) list.RemoveAt(12);
        }
    }

    internal sealed partial class MainWindow
    {
        private readonly List<WebDecision> websiteDecisions = new List<WebDecision>();
        private bool ReviewWebsite(Uri destination)
        {
            WebDecision request;
            try { request = new WebDecision(destination,false); }
            catch (ArgumentException) { ShowState("Check the website address before trying again."); return false; }
            using (var dialog = UtilityWindow("Review website request",new Size(610,338)))
            {
                var preview = new TextBox { Text=request.Description,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                    AccessibleName="Destination, request and access", Dock=DockStyle.Fill,BackColor=surface,ForeColor=ink };
                var bar = new FlowLayoutPanel { Dock=DockStyle.Bottom,AutoSize=true };
                var cancel = PlannerStyle.Button("Cancel",() => dialog.DialogResult=DialogResult.Cancel);
                var hold = PlannerStyle.Button("Review later",() => dialog.DialogResult=DialogResult.Retry);
                var open = PlannerStyle.Button("Open once",() => dialog.DialogResult=DialogResult.OK);
                bar.Controls.AddRange(new Control[]{cancel,hold,open});
                dialog.CancelButton=cancel;
                dialog.Controls.Add(preview);
                dialog.Controls.Add(bar);
                dialog.ResumeLayout(true);
                var choice = dialog.ShowDialog((IWin32Window)siteView ?? this);
                if (choice == DialogResult.Retry)
                {
                    request.Hold(websiteDecisions);
                    ShowState("Website held in Decision inbox until close");
                }
                if (closing || choice != DialogResult.OK || !request.Matches(destination)) return false;
                websiteDecisions.RemoveAll(p => p.Matches(destination));
                return true;
            }
        }
    }
}
