using System;
using System.IO;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private WorkChatWindow workChat;
        // Only after Talk has already captured a command. Do not add name
        // variants to wake listening, editable drafts, or general chat.
        internal static string CapturedDeskRequest(string input,CommandSource source)
        {
            if(source!=CommandSource.Voice || string.IsNullOrWhiteSpace(input) || input.Length>120)return input;
            var match=Regex.Match(input,@"\A(?:ronan|runen), +(?<request>.+)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!match.Success)return input;
            string request=match.Groups["request"].Value;
            string town;
            if((Regex.IsMatch(request,@"\A(?:reopen|open|connect|reconnect|go to|show|bring up) ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)
                    && WorkChatRequest(request)) ||
                (Regex.IsMatch(request,@"\A(?:check|get|show|give|tell|read|what(?:['’]s)?|how(?:['’]s)?) ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)
                    && DailyWeather.Request(request,out town) && town==""))
                return RoninIdentity.Spoken+", "+request;
            return input;
        }

        // Exact local intents only. The conversation URL is never composed from
        // speech, pasted draft text or a provider response.
        internal static bool WorkChatRequest(string text)
        {
            if (String.IsNullOrWhiteSpace(text)||text.Length>115) return false;
            var q=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text)
                .TrimEnd(' ','.','!','?').ToLowerInvariant());
            // The speech recogniser can add a full stop after the name, join
            // “open ChatGPT” or hear “connect a”. Only correct a complete
            // request to open this window, never a message or a link.
            q=Regex.Replace(q,@"\A(?:hey,? )?"+RoninIdentity.Key+@"[.!?] +","");
            q=Regex.Replace(q,@"\Aopen(?=chat ?g ?p ?t work(?: chat)?\z)","open ");
            q=Regex.Replace(q,@"\Aconnect a (?=work[ -]?chat\z)","connect to ");
            return Regex.IsMatch(q,@"\A(?:(?:can|could|would) you (?:please )?)?(?:(?:(?:re)?open|launch|show(?: me)?|start|bring up|go to|take me to|return to|(?:re)?connect(?: me)? (?:to|with)) (?:the |my |our )?)?(?:work[ -]?chat|chat ?g ?p ?t work(?: chat)?|work conversation)\z");
        }
        private bool TryWorkChat(string text,CommandSource source,bool composer)
        {
            if(!WorkChatRequest(text))return false;
            if(composer)command.Clear();
            Append("You",text,ink);
            LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Work chat · manual"));
            bool reuse=workChat!=null && !workChat.IsDisposed;
            string message;
            if(!RevealWorkChat())message="Work chat couldn't open. Check the Work link in Settings.";
            else if(workChat.LinkChanged)message="Your Work page is still open. Choose Switch to open the saved link.";
            else if(reuse)message="Your Work window is back.";
            else message=workChat.Linked ? "Opening your linked Work chat." :
                "Opening ChatGPT. Choose Work, then use Link chat to save the conversation.";
            ReportLocalReply(message,source);
            return true;
        }

        private void ShowWorkChat()
        {
            if(!RevealWorkChat())ShowState("Work chat couldn't open. Check the Work link in Settings.");
        }
        private bool RevealWorkChat()
        {
            if (assistant==null || closing || launchRequest!=null) return false;
            try
            {
                if (workChat==null || workChat.IsDisposed)
                {
                    var address=workShortcut==null ? null : workShortcut.Load();
                    workChat=new WorkChatWindow(assistant.DataDirectory,address??WorkShortcut.DefaultAddress);
                    workChat.LinkRequested=()=>EditWorkShortcut(workChat);
                }
                workChat.DraftRequested=DictateForWork;
                workChat.Reveal();
                return true;
            }
            catch(Exception error)
            {
                if(!Program.IsStorageError(error))throw;
                return false;
            }
        }

        // An explicit button moves focus back to the existing local composer.
        // No web page gets a microphone, clipboard, keystrokes or a transcript.
        private void DictateForWork()
        {
            if(closing || IsDisposed || !Enabled || draft!=null || launchRequest!=null)return;
            if(minimalBox.Checked)minimalBox.Checked=false;
            if(!Visible)Show();
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            Activate();
            if(!command.Focus() || !ContainsFocus || ((ThinkingComposer)command).Composing)return;
            if(command.TextLength!=0)
            {
                DraftNote("Review your existing draft first. Copy and paste it into Work yourself.");
                return;
            }
            string issue=DraftConflict();
            if(issue!=null){DraftNote(issue,true);return;}
            StartDraft(true);
        }
    }

    internal sealed class WorkChatWindow : Form
    {
        private readonly WebView2 view;
        private readonly Label notice;
        private string initial,saved;
        private Task init;
        private readonly DesktopButton retry;
        internal Action LinkRequested, DraftRequested;
        internal bool Linked {get{return initial!=WorkShortcut.DefaultAddress;}}
        internal bool LinkChanged {get{return initial!=saved;}}
        // Read only the visible page address on the user's link action. Never
        // inspect page contents, cookies, workspace names or authentication.
        internal string ConversationAddress()
        {
            try
            {
                if(!loaded || failed || view.IsDisposed || view.Source==null)return null;
                return WorkShortcut.Validate(view.Source.AbsoluteUri);
            }
            catch(Exception error)
            {
                if(!Program.IsStorageError(error))throw;
                return null;
            }
        }
        internal void SetSavedAddress(string address)
        {
            saved=String.IsNullOrEmpty(address)?WorkShortcut.DefaultAddress:WorkShortcut.Validate(address);
            if(saved==ConversationAddress())initial=saved;
            Notice();
        }

        private bool failed,loaded;
        private void Notice()
        {
            if(IsDisposed || Disposing)return;
            retry.Text=LinkChanged?"Switch":"Retry";
            retry.Visible=LinkChanged||failed;
            notice.Text=LinkChanged ? "Link changed. Switch replaces the page. Save any draft first." :
                failed ? "Work couldn't load. Retry or use Browser." :
                !loaded ? "Opening Work. Only you can send messages." :
                Linked ? "Work chat. Only you can send messages." :
                    "Choose Work in ChatGPT, then Link chat.";
        }

        internal WorkChatWindow(string profile, string address)
        {
            saved=initial = address == WorkShortcut.DefaultAddress ? address : WorkShortcut.Validate(address);
            BackColor = HermesTheme.Canvas;
            ForeColor = HermesTheme.Ink;
            Text = RoninIdentity.Display + " · ChatGPT Work";
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            Size = new Size(950,690);
            MinimumSize=new Size(550,315);
            StartPosition = FormStartPosition.CenterScreen;
            Font=new Font("Segoe UI",10f);
            WindowEntrance.Prepare(this);
            var tools=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=5,RowCount=2,Height=64,
                Padding=new Padding(12,6,10,6),BackColor=SystemInformation.HighContrast?SystemColors.Window:Paper.Control};
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int width in new[]{86,118,106,99})tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,width));
            tools.RowStyles.Add(new RowStyle(SizeType.Absolute,0));
            tools.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            notice = new Label {Dock=DockStyle.Fill,AccessibleName="Work connection",AutoEllipsis=true,
                Text="Opening Work. Only you can send messages.", TextAlign=ContentAlignment.MiddleLeft};
            retry=new DesktopButton{Text="Retry",Name="RetryWork",Dock=DockStyle.Fill,Visible=false};
            var dictate=new DesktopButton{Text="Voice draft",Name="WorkDraft",Dock=DockStyle.Fill,
                AccessibleName="Dictate a local draft in RONIN. Review and paste into Work yourself."};
            var link=new DesktopButton{Text="Link chat",Name="LinkWork",Dock=DockStyle.Fill};
            var browser=new DesktopButton{Text="Browser",Name="WorkBrowser",AccessibleName="Open Work in your default browser",Dock=DockStyle.Fill};
            tools.Controls.Add(notice,0,1);
            tools.Controls.Add(retry,1,1);
            tools.Controls.Add(dictate,2,1);
            tools.Controls.Add(link,3,1);
            tools.Controls.Add(browser,4,1);
            Action fit=()=>{
                bool stack=ClientSize.Width<840*DeviceDpi/96;
                tools.SuspendLayout();
                tools.SetRow(notice,stack?0:1);
                tools.SetColumnSpan(notice,stack?5:1);
                tools.RowStyles[0].Height=stack?36*DeviceDpi/96:0;
                tools.Height=(stack?100:64)*DeviceDpi/96;
                tools.ResumeLayout(true);
            };
            ClientSizeChanged+=delegate{fit();};
            DpiChanged+=delegate{fit();};
            dictate.Click+=delegate{if(DraftRequested!=null)DraftRequested();};
            link.Click+=delegate{if(LinkRequested!=null)LinkRequested();};
            browser.Click+=delegate{
                if(!WorkShortcut.Open(saved))notice.Text="Windows couldn't open the browser.";
            };
            view = new WebView2 { Dock=DockStyle.Fill, CreationProperties=new CoreWebView2CreationProperties {
                UserDataFolder=Program.ValidateDataDirectory(Path.Combine(profile,"WorkBrowser"))
            }};
            Controls.Add(view);
            Controls.Add(tools);
            retry.Click+=delegate{
                if(LinkChanged)
                {
                    if(MessageBox.Show(this,"Switch to the saved destination? Any unsent text on this page could be lost.",
                            "Switch Work chat",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                    initial=saved;
                }
                OpenPage(true);
            };
            Shown+=delegate{fit();dictate.Enabled=DraftRequested!=null;OpenPage(false);};
        }
        private async void OpenPage(bool again)
        {
            failed=loaded=false;
            Notice();
            try
            {
                if(again && init!=null && !init.IsCompleted)await init;
                else if(again && init!=null && init.Status==TaskStatus.RanToCompletion && view.CoreWebView2!=null)
                    view.CoreWebView2.Navigate(initial);
                else
                {
                    if(again)init=null;
                    await Ready();
                }
            }
            catch(Exception)
            {
                if(IsDisposed || Disposing)return;
                failed=true; Notice();
            }
        }
        internal void Reveal()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState=FormWindowState.Normal;
            Activate();
        }
        private Task Ready() { return init ?? (init=Initialize()); }
        private async Task Initialize()
        {
            await view.EnsureCoreWebView2Async(null);
            if (IsDisposed) throw new OperationCanceledException();
            var core=view.CoreWebView2;
            core.IsMuted=true;
            view.AllowExternalDrop=false;
            core.Settings.IsGeneralAutofillEnabled=false;
            core.Settings.IsPasswordAutosaveEnabled=false;
            core.LaunchingExternalUriScheme += (s,e) => e.Cancel=true;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsWebMessageEnabled=false;
            core.PermissionRequested += (s,e) => e.State=CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (s,e) => e.Handled=true;
            core.DownloadStarting += (s,e) => e.Cancel=true;
            core.NavigationStarting += (s,e) => {
                Uri target;
                if (!Uri.TryCreate(e.Uri,UriKind.Absolute,out target) || target.Scheme!="https" || !target.IsDefaultPort || target.UserInfo.Length!=0)
                {
                    e.Cancel=true;
                    notice.Text="Work blocked that address.";
                    return;
                }
                failed=loaded=false;Notice();
            };
            core.NavigationCompleted += (s,e) => {
                if (IsDisposed) return;
                bool ok=e.IsSuccess && e.HttpStatusCode<400;
                failed=!ok;loaded=ok;Notice();
            };
            core.Navigate(initial);
        }
    }
}
