using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MissionWindow
    {
        private readonly CheckBox shareText=Option("Allow a shared text conversation, including your chosen name","AllowSharedText");
        private readonly CheckBox allowStops=Option("Accept stop requests for local review","AllowStopRequests");
        private readonly TextBox sharedThread=Readout("Shared link conversation");
        private readonly TextBox entry=new TextBox {Name="SharedInput",AccessibleName="Shared question",MaxLength=220,
            Dock=DockStyle.Top,Margin=new Padding(4,6,4,2)};
        private readonly TextBox address=new TextBox {Name="LocalAddress",AccessibleName="Local address",
            Width=215,ReadOnly=true,BorderStyle=BorderStyle.None,Margin=new Padding(5,9,7,0)};
        private readonly Label linkHelp=PlannerStyle.Text(""),pairCode=PlannerStyle.Text(""),consent=PlannerStyle.Text("");
        private Button issue,revoke,accept,allow,decline,submit;
        private CancellationTokenSource closeLink;
        private LinkSession link;
        private int linkTab;
        private bool failedLink;
        private Control composer,pairMenu;
        internal void Disconnect(){if(link!=null)EndLink();}
        internal bool LinkActive {get{return link!=null;}}
        internal void OpenLink(){tabs.SelectedIndex=linkTab;SyncLink();}
        private void SetupLink()
        {
            linkTab=tabs.TabCount;
            var page=Page(tabs,"Local link",0,0,0,0,0,0,-100,0);
            issue=PlannerStyle.Button("Start local link",StartLink);issue.Name="StartLink";
            revoke=PlannerStyle.Button("Disconnect",EndLink);revoke.Name="EndLink";
            accept=PlannerStyle.Button("Numbers match",()=>{if(link!=null){link.Approve();SyncLink();}});accept.Name="AcceptLink";
            allow=PlannerStyle.Button("Stop job",()=>{if(link!=null){link.Review(true);SyncLink();}});allow.Name="AllowJobStop";
            decline=PlannerStyle.Button("Keep running",()=>{if(link!=null){link.Review(false);SyncLink();}});decline.Name="DenyJobStop";
            submit=PlannerStyle.Button("Send",AskOnPC);submit.Name="ShareQuestion";
            consent.ForeColor=pairCode.ForeColor=SystemInformation.HighContrast?SystemColors.WindowText:Paper.Ink;
            pairCode.Name="CompareNumber";
            pairCode.AccessibleName="One-time pairing number";
            linkHelp.Name="LinkHelp";
            PlannerStyle.Field(address);PlannerStyle.Field(entry);
            foreach(var b in new[]{issue,revoke,accept,allow,decline,submit}){b.Height=33;b.Width+=16;}
            page.Controls.Add(linkHelp,0,0);
            page.Controls.Add(shareText,0,1);
            page.Controls.Add(allowStops,0,2);
            page.Controls.Add(Row(issue,revoke),0,3);
            pairMenu=Row(address,pairCode,accept);page.Controls.Add(pairMenu,0,4);
            page.Controls.Add(Row(consent,decline,allow),0,5);
            page.Controls.Add(sharedThread,0,6);
            var box=new TableLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};
            box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));box.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            box.Controls.Add(entry,0,0);box.Controls.Add(submit,1,0);
            composer=box;page.Controls.Add(box,0,7);
            entry.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.Handled=e.SuppressKeyPress=true;AskOnPC();}};
            pulse.Tick+=delegate {if(link!=null)SyncLink();};
            tabs.SelectedIndexChanged+=delegate {if(tabs.SelectedIndex==linkTab)SyncLink();};
            page.SizeChanged+=delegate {
                int width=Math.Max(230,page.ClientSize.Width-page.Padding.Horizontal-30);
                foreach(Control c in new Control[]{linkHelp,consent,shareText,allowStops})c.MaximumSize=new Size(width,0);
            };
            SyncLink();
        }

        private void AskOnPC()
        {
            if(link==null || !link.Ask(entry.Text,true))return;
            entry.Clear();SyncLink();
        }
        private void SyncLink()
        {
            if(IsDisposed||Disposing)return;
            if(link!=null)
            {
                link.Tick();
                if(link.Phase=="ended"){EndLink();return;}
            }
            string phase=link==null?"off":link.Phase;
            bool open=phase=="connected",show=open&&link.TextAllowed,review=phase=="review";
            issue.Visible=shareText.Visible=allowStops.Visible=link==null;
            issue.Enabled=link==null && LinkBridge.Installed;
            revoke.Visible=link!=null;
            pairMenu.Visible=phase=="pairing"||review;accept.Visible=review;
            address.Text=link==null?"":link.Address;
            pairCode.Text=link==null||open?"":(review?"Check  ":"Code  ")+link.Code;
            sharedThread.Visible=composer.Visible=show;
            string task=link==null?"":link.Prompt;
            allow.Visible=decline.Visible=task!="";
            consent.Text=task!=""?"Stop "+task+"? Unfinished work will be cancelled.":link==null?"":link.Notice;
            string shown=show?link.Thread.Replace("\n","\r\n"):"";
            if(shown!=sharedThread.Text)
            {
                sharedThread.Text=shown;
                sharedThread.SelectionStart=shown.Length;
                sharedThread.ScrollToCaret();
            }
            string duration=link==null?"":TimeSpan.FromSeconds(link.Seconds).ToString(@"mm\:ss");
            linkHelp.Text=link==null?
                (!issue.Enabled?"The verified local link runtime is missing.":failedLink?"The link closed. Start again with a new code.":
                "Share live workshop progress with one browser on this PC for 15 minutes. No phone or LAN access. Close Mission control to disconnect."):
                phase=="starting"?"Starting on this PC…":
                phase=="pairing"?"Type this address and code in a browser on this PC. Don’t share them.   "+duration:
                review?"Confirm only if the number matches your browser. Otherwise disconnect.   "+duration:
                "Connected on this PC   ·   "+duration+(show?"   ·   Shared chat only. No personal history.":"   ·   No chat shared.");
            if(tabs.SelectedIndex==linkTab)
                Result(link==null?"No listener. Sharing starts only when you press Start local link.":
                    "Disconnect closes this link. Workshop jobs stay on the PC.");
        }

        private void EndLink()
        {
            var lease=closeLink;closeLink=null;
            if(link!=null)link.Close();
            link=null;
            if(lease!=null)lease.Cancel();
            if(!IsDisposed && !Disposing)
            {
                entry.Clear();shareText.Checked=allowStops.Checked=false;
                SyncLink();
            }
        }

        private void StartLink()
        {
            if(link!=null || tabs.SelectedIndex!=linkTab || !Visible || IsDisposed || !LinkBridge.Installed)return;
            if(host.PhoneActive){Result("Disconnect the phone in Personal tools before pairing a local browser.");return;}
            failedLink=false;
            var watch=Stopwatch.StartNew();
            var session=new LinkSession(()=>host.Jobs,()=>host.LinkStyle,()=>watch.ElapsedMilliseconds,shareText.Checked,allowStops.Checked);
            var lease=new CancellationTokenSource(TimeSpan.FromMinutes(18));
            closeLink=lease;link=session;
            SyncLink();
            var prior=SynchronizationContext.Current;
            if(!(prior is WindowsFormsSynchronizationContext))
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            try{ServeLink(lease,session);}
            finally{SynchronizationContext.SetSynchronizationContext(prior);}
        }
        private async void ServeLink(CancellationTokenSource lease,LinkSession owner)
        {
            var token=lease.Token;
            try
            {
                await Task.Run(()=>LinkBridge.Run((op,value,port)=>{
                    var answer=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                    BeginInvoke((Action)(()=>{
                        try
                        {
                            if(token.IsCancellationRequested || link!=owner || IsDisposed || Disposing)
                            {answer.TrySetResult(null);return;}
                            var state=owner.Handle(op,value,port);
                            if(owner.Phase!="ended")SyncLink();
                            answer.TrySetResult(state);
                        }
                        catch(Exception){answer.TrySetResult(null);}
                    }));
                    return answer.Task.Wait(4000,token)?answer.Task.Result:null;
                },token),token);
            }
            catch(Exception error)
            {
                // Deliberately omit request details, pairing numbers and endpoints.
                if(!(error is IOException || error is InvalidOperationException || error is ArgumentException ||
                    error is OperationCanceledException || error is UnauthorizedAccessException ||
                    error is System.ComponentModel.Win32Exception || error is NotSupportedException))
                    Debug.WriteLine("Local link ended: "+error.GetType().Name);
            }
            finally
            {
                if(closeLink==lease)
                {
                    failedLink=owner.Phase!="ended"&&!token.IsCancellationRequested;
                    EndLink();
                }
                lease.Dispose();
            }
        }
    }
}
