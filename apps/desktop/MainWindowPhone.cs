using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Timer=System.Windows.Forms.Timer;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private PhoneView phone;
        internal bool PhoneActive {get{return phone!=null && phone.Active;}}

        private void PhoneRequest(string prompt,CommandSource source,ref bool handled)
        {
            var m=Regex.Match(prompt,@"^(?:(open|show(?: me)?|bring up|start|pair|connect|link|close|disconnect|stop|end|revoke|unpair) )?(?:my |the )?i?phone(?: companion| link)?$",RegexOptions.IgnoreCase);
            if(!m.Success || (m.Groups[1].Length==0 && prompt.IndexOf(' ')<0))return;
            handled=true;
            if(Regex.IsMatch(m.Groups[1].Value,@"^(?:close|disconnect|stop|end|revoke|unpair)$",RegexOptions.IgnoreCase))
            {
                StopPhoneLink();
                ShowState("Phone disconnected. Workshop jobs are unchanged.");
            }
            else OpenPersonalTool(PersonalTool.Phone);
        }
        private void PhonePage(ToolSheet p)
        {
            var view=new PhoneView(this,p);
            phone=view;
            p.Disposed+=delegate {view.Dispose();if(phone==view)phone=null;};
        }
        private void StopPhoneLink(){if(phone!=null)phone.Stop();}

        // A phone is never paired by a voice/text request alone. Leaving this
        // page, suspending the PC or closing Ronin revokes the invitation.
        internal sealed class PhoneView : IDisposable
        {
            private readonly MainWindow host;
            private readonly ToolSheet sheet;
            private readonly CheckBox text,stops,muteSpeech;
            private readonly Label help,code,pending;
            private readonly TextBox url,chat,entry;
            private readonly Button start,end,confirm,allow,decline,send,local;
            private readonly Timer tick=new Timer {Interval=400};
            private CancellationTokenSource lease;
            private LinkSession session;
            private string address="";
            private bool disposed;
            internal bool Active {get{return session!=null;}}

            internal PhoneView(MainWindow owner,ToolSheet p)
            {
                host=owner;sheet=p;
                p.Section("One phone   /   15 minutes");
                help=p.Label("Use Safari with Tailscale on both devices. Only basic Workshop progress is shared by default.");
                text=p.Check("Allow short local questions and share my chosen name",false);
                stops=p.Check("Allow job stop requests for me to approve on this PC",false);
                muteSpeech=p.Check("Let my phone mute Ronin’s speech",false);
                start=p.Button("Start private link",delegate {
                    if(!PhoneRelay.Available || !p.Confirm("Share job progress with one approved browser via private Tailscale HTTPS for up to 15 minutes? The PC’s Tailscale name can appear in public certificate records. No files, microphone or desktop control."))return;
                    Connect(ownerLease=>new PhoneRelay(ownerLease));
                });
                end=p.Button("Disconnect",Stop);
                local=p.Button("Test on this PC",()=>host.TryMission("Open local link",CommandSource.Desktop));
                p.Line(start,local,end);
                url=p.Field("Private phone address","");url.ReadOnly=true;
                code=p.Section("");code.AccessibleName="Invitation";
                confirm=p.Button("Numbers match",delegate {if(Active){session.Approve();Sync();}});
                allow=p.Button("Stop this job",delegate {if(Active){session.Review(true);Sync();}});
                decline=p.Button("Keep running",delegate {if(Active){session.Review(false);Sync();}});
                pending=p.Label("");
                p.Line(confirm,decline,allow);
                chat=p.Readout("Private conversation",145);
                entry=p.Field("Send to this phone","",220);
                send=p.Button("Send to link",delegate {if(Active && session.Ask(entry.Text,true)){entry.Clear();Sync();}});
                p.Line(send);
                entry.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;send.PerformClick();}};
                p.Section("How to connect");
                p.Label("1. Sign in to the same private Tailscale network on this PC and iPhone. Use a personal device with HTTPS enabled for the network.");
                p.Label("2. Start the link here. Type the address in Safari, then the nine digits. Compare the four numbers before confirming.");
                p.Label("3. Keep this page open. Changing tools ends sharing. Nothing can turn on a microphone, open your files or unmute speech.");
                tick.Tick+=delegate {Sync();};
                Sync();
                p.Note(!LinkBridge.Installed?"The verified browser runtime is unavailable.":
                       !PhoneRelay.Available?"Private link unavailable here. Test on this PC needs no network or phone.":
                       "Disconnected. Pairing starts only when you choose Start private link.");
            }
            internal void Connect(Func<CancellationTokenSource,IPhoneRelay> factory)
            {
                if(Active || disposed || !LinkBridge.Installed)return;
                if(host.missionWindow!=null&&!host.missionWindow.IsDisposed&&host.missionWindow.LinkActive)
                {sheet.Note("Disconnect Local link in Mission control before pairing a phone.");return;}
                var watch=Stopwatch.StartNew();
                session=new LinkSession(()=>host.Jobs,()=>host.LinkStyle,()=>watch.ElapsedMilliseconds,text.Checked,stops.Checked,
                    muteSpeech.Checked?(Action)(()=>host.mute.Checked=true):null);
                lease=new CancellationTokenSource(TimeSpan.FromMinutes(18));
                tick.Start();Sync();
                Run(session,lease,factory);
            }
            private async void Run(LinkSession owner,CancellationTokenSource current,Func<CancellationTokenSource,IPhoneRelay> factory)
            {
                var token=current.Token;
                string failure="The link ended. Check private HTTPS and the PC’s Tailscale connection.";
                try
                {
                    await Task.Run(()=>{
                        using(var relay=factory(current))
                        {
                            string hostName=null;
                            LinkBridge.Run((op,value,port)=>{
                                var result=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
                                sheet.BeginInvoke((Action)delegate {
                                    if(disposed || session!=owner || token.IsCancellationRequested || host.closing || sheet.IsDisposed)
                                    {result.TrySetResult(null);return;}
                                    try
                                    {
                                        if(op=="ready")address="https://"+hostName+"/";
                                        var reply=owner.Handle(op,value,port);
                                        if(owner.Phase!="ended")Sync();
                                        result.TrySetResult(reply);
                                    }
                                    catch(Exception){result.TrySetResult(null);}
                                });
                                return result.Task.Wait(4000,token)?result.Task.Result:null;
                            },token,port=>hostName=relay.Start(port));
                        }
                    },token);
                }
                catch(InvalidDataException){failure="Couldn’t verify a private link. Check Tailscale and any existing Serve configuration.";}
                catch(Exception error)
                {
                    // Never copy an endpoint, code or request into logs.
                    Debug.WriteLine("Phone link ended · "+error.GetType().Name);
                }
                finally
                {
                    if(lease==current)
                    {
                        bool expected=owner.Phase=="ended";
                        Stop();
                        if(!expected && !disposed)sheet.Note(failure);
                    }
                    current.Dispose();
                }
            }
            private void Sync()
            {
                if(disposed || sheet.IsDisposed || sheet.Disposing)return;
                if(Active)
                {
                    session.Tick();
                    if(session.Phase=="ended"){Stop();return;}
                }
                string phase=Active?session.Phase:"off";
                bool connecting=phase=="pairing",review=phase=="review",ready=phase=="connected";
                bool shared=ready && session.TextAllowed,decision=ready && session.Prompt!="";
                start.Visible=local.Visible=text.Visible=stops.Visible=muteSpeech.Visible=!Active;
                local.Enabled=LinkBridge.Installed;
                start.Enabled=local.Enabled && PhoneRelay.Available;
                end.Visible=Active;
                url.Visible=connecting;code.Visible=connecting||review;
                url.Text=connecting?address:"";
                code.Text=connecting?"Pairing code    "+session.Code:review?"Compare    "+session.Code:"";
                confirm.Visible=review;
                pending.Text=decision?"Stop "+session.Prompt+"? Any unfinished work will be cancelled.":ready?session.Notice:"";
                pending.Visible=pending.Text!="";
                decline.Visible=allow.Visible=decision;
                chat.Visible=entry.Visible=send.Visible=shared;
                string thread=shared?session.Thread.Replace("\n","\r\n"):"";
                if(chat.Text!=thread){chat.Text=thread;chat.SelectionStart=thread.Length;chat.ScrollToCaret();}
                help.Text=!Active?"Use Safari with Tailscale on both devices. Only basic Workshop progress is shared by default.":
                    connecting?"Type this private address and the one-time code in Safari.":
                    review?"If the numbers differ, disconnect. No access until you approve.":
                    ready?"Private link active. "+(shared?"Only the conversation below is shared.":"No conversation shared."):"Checking private HTTPS…";
                if(Active)sheet.Note(phase=="starting"?"Starting a private link…":
                    (ready?"Connected":"Pairing")+"   ·   "+TimeSpan.FromSeconds(session.Seconds).ToString(@"mm\:ss")+" remaining");
            }
            internal void Stop()
            {
                tick.Stop();
                if(session!=null)session.Close();
                session=null;address="";
                var old=lease;lease=null;if(old!=null)old.Cancel();
                if(disposed || sheet.IsDisposed || sheet.Disposing)return;
                text.Checked=stops.Checked=muteSpeech.Checked=false;
                entry.Clear();Sync();
                sheet.Note("Disconnected. Jobs stay on the PC.");
            }
            public void Dispose(){if(disposed)return;disposed=true;Stop();tick.Dispose();}
        }
    }
}
