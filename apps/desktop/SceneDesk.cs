using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Hermes.Desktop
{
    internal sealed partial class SceneDesk : Form
    {
        private const string Origin="https://ronin.invalid/";
        private const string Headers="\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n"+
            "Referrer-Policy: no-referrer\r\nPermissions-Policy: camera=(), microphone=(), geolocation=(), fullscreen=(), display-capture=()\r\n"+
            "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; "+
            "img-src 'self'; base-uri 'none'; form-action 'none'; object-src 'none'; frame-ancestors 'none'";
        internal readonly WebView2 Browser;
        internal SceneClock Timeline { get; private set; }
        internal ScenePlan Plan { get; private set; }
        private string forecast;
        internal Action<string> CountrySelected;
        private bool? pendingDaylight;
        internal void GlobeDaylight(bool on)
        {
            if (Plan == null || Plan.Kind != "earth") return;
            if (Ready) ControlScene("day", on);
            else pendingDaylight = on;
        }
        internal void Weather(string value)
        {
            forecast=value;
            if(Ready && Plan.Kind=="earth")ControlScene("weather",value);
        }
        private bool? lastHidden;
        private Task<bool> pressure;
        private int request;
        internal Func<bool> MetricsAllowed;
        internal static bool LighterView(RouteBudget budget)
        {
            return budget!=null && (budget.AvailableMiB>=0 && budget.AvailableMiB<2200 ||
                budget.GpuMiB>=0 && budget.GpuMiB<1400 || budget.GpuLoad>=90);
        }
        private static bool CheckPressure()
        {
            try {return LighterView(RouteBudget.Now());}
            catch(Exception error)
            {
                if(error is OutOfMemoryException)throw;
                return false; // The graphics budget is a hint, never an opening requirement.
            }
        }
        private async void SendPlan()
        {
            int ticket=request;
            bool light=SystemInformation.TerminalServerSession ||
                (Environment.GetEnvironmentVariable("HERMES_TEST_PRIVATE_DESKTOP")=="1" && Environment.GetEnvironmentVariable("RONIN_ATLAS_ECO")=="1");
            var check=pressure;
            if(!light && check!=null)
            {
                if(!check.IsCompleted)await Task.WhenAny(check,Task.Delay(160));
                if(ticket!=request || disposed || Failed)return;
                light=check.Status==TaskStatus.RanToCompletion && check.Result;
            }
            Post(Plan.Start(quiet,light,muted));
        }
        private void AdjustViewBudget()
        {
            if(disposed || Failed || Browser.CoreWebView2==null)return;
            bool hidden=!Visible || WindowState==FormWindowState.Minimized;
            if(lastHidden==hidden)return;
            try
            {
                Browser.CoreWebView2.MemoryUsageTargetLevel=hidden?
                    CoreWebView2MemoryUsageTargetLevel.Low:CoreWebView2MemoryUsageTargetLevel.Normal;
                lastHidden=hidden;
            }
            catch(Exception e)
            {
                if(!(e is COMException || e is InvalidOperationException || e is NotImplementedException || e is NotSupportedException))throw;
            }
        }
        internal string Selected { get; private set; }
        internal bool Ready { get; private set; }
        internal bool Failed { get; private set; }
        internal int Denied { get; private set; }
        internal int Permissions { get; private set; }
        internal bool Full { get; private set; }
        internal Func<string,object> Say;
        internal Func<object,bool> Busy;
        internal Action<object> Silence;
        internal Action<string> Notice, Reference;
        internal Func<bool> Allowed;
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly Timer timer=new Timer { Interval=33 };
        private readonly Label status;
        private bool prepared,disposed,quiet,muted,failedPost,holdStart;
        private Rectangle windowed;
        private FormWindowState previous;
        internal System.Threading.Tasks.Task Released=System.Threading.Tasks.Task.FromResult(false);
        private double timeout;

        internal SceneDesk(string profile)
        {
            Text=RoninIdentity.Display+" · Studio";
            Name="RoninStudio";
            // WebView2 owns a child HWND. Align it before preparing the
            // surface, without changing opacity during browser initialisation.
            Load+=delegate{WindowEntrance.FitOwnedDialog(this);};
            SuspendLayout();
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            MinimumSize=new Size(375,440);
            ClientSize=new Size(1070,725);
            BackColor=Color.FromArgb(9,9,9);
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            Browser=new WebView2 {Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor,
                AllowExternalDrop=false,CreationProperties=new CoreWebView2CreationProperties {
                UserDataFolder=Program.ValidateDataDirectory(Path.Combine(profile,"StudioBrowser")),
                IsInPrivateModeEnabled=true}};
            status=new Label {Dock=DockStyle.Fill,ForeColor=Color.Wheat,Text="Preparing the studio…",
                Padding=new Padding(25),TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Segoe UI",13)};
            Controls.Add(Browser);Controls.Add(status);status.BringToFront();
            ResumeLayout(true);
            Shown+=Prepare;
            VisibleChanged+=delegate{
                if(!Visible && !disposed && Ready && (Timeline.Playing || ReadingAudio || CaptionBusy))Action("pause");
                AdjustViewBudget();
            };
            Resize+=delegate{
                if(WindowState==FormWindowState.Minimized && Timeline!=null && (Timeline.Playing || CaptionBusy))Action("pause");
                AdjustViewBudget();
            };
            timer.Tick+=delegate{
                if(disposed || Failed)return;
                if(pendingFolder>=0)ExpireFolderReview();
                if(!Ready && timeout>0 && clock.Elapsed.TotalSeconds>timeout){Fail("The studio took too long to load.");return;}
                if(Ready && Timeline!=null && Timeline.Playing)
                {
                    if(Plan.Kind=="captions")TickCaptions();
                    else if(Plan.Kind=="signal")TickSignal();
                    else if(Plan.Kind!="environment")Timeline.Tick();
                }
            };
        }

        private async void Prepare(object sender,EventArgs args)
        {
            timer.Start();
            try
            {
                await Browser.EnsureCoreWebView2Async(null);
                if(disposed || Failed)return;
                var core=Browser.CoreWebView2;
                Released=SiteWatchWindow.ObserveExit(core);
                core.IsMuted=true;
                AdjustViewBudget();
                var settings=core.Settings;
                settings.AreHostObjectsAllowed=false;
                settings.IsWebMessageEnabled=true;
                settings.AreDefaultContextMenusEnabled=false;
                settings.AreBrowserAcceleratorKeysEnabled=false;
                settings.AreDevToolsEnabled=false;
                settings.IsPasswordAutosaveEnabled=false;
                settings.IsGeneralAutofillEnabled=false;
                settings.AreDefaultScriptDialogsEnabled=false;
                settings.IsStatusBarEnabled=false;
                core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
                core.WebResourceRequested+=Request;
                core.NavigationStarting+=(s,e)=>e.Cancel=e.Uri!=Origin || prepared;
                core.FrameNavigationStarting+=(s,e)=>e.Cancel=true;
                core.PermissionRequested+=(s,e)=>{Permissions++;e.State=CoreWebView2PermissionState.Deny;};
                core.NewWindowRequested+=(s,e)=>e.Handled=true;
                core.BasicAuthenticationRequested+=(s,e)=>e.Cancel=true;
                core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
                core.DownloadStarting+=(s,e)=>e.Cancel=true;
                core.ProcessFailed+=(s,e)=>Fail("The local view stopped responding.");
                core.NavigationCompleted+=(s,e)=>{if (!e.IsSuccess && !prepared) Fail("The local view could not open.");};
                core.WebMessageReceived+=MessageFromPage;
                core.Navigate(Origin);
            }
            catch(Exception ex)
            {
                if(ex is OutOfMemoryException) throw;
                Fail("WebView2 couldn’t start. You can still use chat.");
            }
        }
        internal bool Resolve(string address,out Stream stream,out string mime)
        {
            mime=null;stream=null;
            if(disposed || address==null || address.Length>180 || !address.StartsWith(Origin,StringComparison.Ordinal))return false;
            string resource;
            switch(address.Substring(Origin.Length))
            {
                case "":resource="Ronin.Stage.html";mime="text/html; charset=utf-8";break;
                case "scene.js":resource="Ronin.Stage.js";mime="text/javascript; charset=utf-8";break;
                case "scene.css":resource="Ronin.Stage.css";mime="text/css; charset=utf-8";break;
                case "wing.png":resource="Ronin.Wings.png";mime="image/png";break;
                default:
                    if(Plan==null)return false;
                    string prefix=Origin+"asset/"+Plan.Id+"/";
                    if(Plan.Kind=="files" && address.StartsWith(prefix,StringComparison.Ordinal) &&
                        PreviewAsset(address.Substring(prefix.Length),out stream)){mime="image/png";return true;}
                    SceneAsset asset;
                    if(!address.StartsWith(prefix,StringComparison.Ordinal) ||
                        !Plan.Assets.TryGetValue(address.Substring(prefix.Length),out asset))return false;
                    stream=new MemoryStream(asset.Bytes,false);mime=asset.Mime;return true;
            }
            stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
            return stream!=null;
        }
        private void Request(object sender,CoreWebView2WebResourceRequestedEventArgs e)
        {
            var core=(CoreWebView2)sender;
            Stream bytes;string type;
            if(e.Request.Method=="GET" && Resolve(e.Request.Uri,out bytes,out type))
                e.Response=core.Environment.CreateWebResourceResponse(bytes,200,"OK","Content-Type: "+type+Headers);
            else
            {
                if(e.Request.Uri!=Origin+"favicon.ico")Denied++;
                e.Response=core.Environment.CreateWebResourceResponse(null,403,"Local resources only","Content-Type: text/plain"+Headers);
            }
        }
        private void Fail(string message)
        {
            if(disposed||Failed)return;
            Ready=false;Failed=true;timer.Stop();DropSignal(true);ReleaseCaptions();ForgetFolder();
            if(Timeline!=null)Timeline.Dispose();
            ShowUnavailable(message);
            if(Notice!=null)Notice(message);
        }
        private void ShowUnavailable(string message)
        {
            // A failed WebView is still a native child window. Leaving it in front
            // of a label can produce an entirely blank fallback on some displays.
            Browser.Visible=false;
            if(Full)ToggleSize();
            bool contrast=SystemInformation.HighContrast;
            if(contrast)BackColor=SystemColors.Window;
            var sheet=new Panel{Dock=DockStyle.Fill,BackColor=BackColor};
            var mark=new PictureBox {Image=RoninEmblem.Wings,SizeMode=PictureBoxSizeMode.Zoom,TabStop=false};
            var title=PlannerStyle.Text(Plan==null?RoninIdentity.Display:Plan.Title);
            title.Font=new Font("Segoe UI",18,FontStyle.Bold);
            title.Disposed+=delegate{title.Font.Dispose();};
            title.ForeColor=contrast?SystemColors.WindowText:HermesTheme.Ink;
            var summary=PlannerStyle.Text(Plan==null?"":Plan.Beats[0].Caption+"\r\n\r\n"+Plan.Source);
            summary.Font=new Font("Segoe UI",11);
            summary.Disposed+=delegate{summary.Font.Dispose();};
            summary.ForeColor=contrast?SystemColors.WindowText:HermesTheme.Muted;
            status.Dock=DockStyle.None;status.Padding=Padding.Empty;status.UseMnemonic=false;
            status.ForeColor=contrast?SystemColors.WindowText:HermesTheme.Apricot;
            status.Text=message;status.AccessibleName=message;
            title.Name="SceneSubject";summary.Name="SceneSummary";
            var back=PlannerStyle.Button("Back to "+RoninIdentity.Spoken,Close);
            back.Name="ClosePreview";
            foreach(var label in new[]{status,title,summary})
            {
                label.TextAlign=ContentAlignment.MiddleCenter;
                label.AutoSize=false;
                label.Visible=true;
            }
            sheet.Controls.AddRange(new Control[]{mark,title,status,summary,back});
            Controls.Add(sheet);sheet.BringToFront();
            Action arrange=()=>{
                if(disposed||sheet.IsDisposed)return;
                double scale=DeviceDpi/96.0;
                Func<int,int> px=value=>(int)Math.Round(value*scale);
                int width=Math.Max(1,Math.Min(px(520),sheet.Width-px(48)));
                int height=px(62+17+8+18+25+40);
                foreach(var label in new[]{title,status,summary})
                {
                    label.Size=new Size(width,label.GetPreferredSize(new Size(width,0)).Height+px(3));
                    height+=label.Height;
                }
                // Leave the right margin for a vertical scroll bar on long captions.
                // Re-evaluate against the actual window, not the previous scroll extent.
                bool scroll=height+px(36)>sheet.Height;
                int left=Math.Max(0,(sheet.Width-width-(scroll?SystemInformation.VerticalScrollBarWidth:0))/2);
                if(sheet.AutoScroll!=scroll)sheet.AutoScroll=scroll;
                int top=Math.Max(px(18),(sheet.Height-height)/2)+(scroll?sheet.AutoScrollPosition.Y:0);
                mark.SetBounds(left,top,width,px(62));
                title.Location=new Point(left,mark.Bottom+px(17));
                status.Location=new Point(left,title.Bottom+px(8));
                summary.Location=new Point(left,status.Bottom+px(18));
                back.SetBounds(left+(width-px(174))/2,summary.Bottom+px(25),px(174),px(40));
            };
            sheet.SizeChanged+=delegate{arrange();};
            sheet.AutoScrollMargin=new Size(0,18);
            arrange();CancelButton=back;AcceptButton=back;
            if(ContainsFocus)back.Focus();
        }
        private void Post(string json)
        {
            if(disposed || !prepared || Failed || failedPost)return;
            try {Browser.CoreWebView2.PostWebMessageAsJson(json);}
            catch(Exception error)
            {
                if(!(error is InvalidOperationException || error is COMException))throw;
                failedPost=true;
                Fail("The local view disconnected.");
            }
        }
        internal void ControlScene(string action,object value=null)
        {
            if(!Ready)return;
            Post(ScenePlan.Encode(new {version=ScenePlan.Version,scene=Plan.Id,command=action,value}));
        }
        private bool openSeparated;
        internal void Present(ScenePlan plan,bool reduce,bool silent)
        {
            StartPlan(plan,reduce,silent,false);
        }
        internal void StartPlan(ScenePlan plan,bool reduce,bool silent,bool separate)
        {
            if(plan==null || disposed || Failed)return;
            DropSignal(true);ReleaseCaptions();ForgetFolder();
            if(Timeline!=null){Timeline.Dispose();Timeline=null;}
            CountrySelected=null;
            Ready=false;holdStart=false;forecast=null;pendingDaylight=null;Plan=plan;quiet=reduce;muted=silent;Selected="";
            openSeparated=separate && Plan.Kind=="assembly" && Plan.Parts.Count>1;
            ++request;
            bool uses3d=plan.Kind=="assembly" || plan.Kind=="earth" || plan.Kind=="signal" || plan.Kind=="environment";
            if(!uses3d || MetricsAllowed==null || !MetricsAllowed())pressure=null;
            else if(pressure==null || pressure.IsCompleted)pressure=Task.Run((Func<bool>)CheckPressure);
            Text=RoninIdentity.Display+" · "+Plan.Title;
            timeout=clock.Elapsed.TotalSeconds+30;
            if(prepared)SendPlan();
        }
        private void MessageFromPage(object sender,CoreWebView2WebMessageReceivedEventArgs e)
        {
            if(disposed || Failed || e.Source!=Origin || Plan==null)return;
            string raw;
            try{raw=e.TryGetWebMessageAsString();}
            catch(ArgumentException){return;}
            if(raw==null || raw.Length>150)return;
            var parts=raw.Split('|');
            if(parts.Length!=4 || parts[0]!="1")return;
            if(!prepared && raw=="1||ready|")
            {
                prepared=true;SendPlan();
                return;
            }
            if(!prepared || parts[1]!=Plan.Id)return;
            if(parts[2]=="failure"){Fail("The local view could not draw this scene.");return;}
            if(!Ready && parts[2]=="loaded")
            {
                Ready=true;status.Visible=false;
                Timeline=new SceneClock(Plan,()=>clock.Elapsed.TotalSeconds,Post,
                    line=>Say!=null && (Allowed==null || Allowed())?Say(line):null,
                    lease=>Busy!=null && Busy(lease),lease=>{if(Silence!=null)Silence(lease);},muted);
                bool visibleStart=!holdStart && WindowState!=FormWindowState.Minimized;
                Timeline.Begin(Plan.Kind!="files" && Plan.Kind!="captions" && Plan.Kind!="signal" && !openSeparated && visibleStart);
                if(holdStart)Timeline.Stop();
                else if(visibleStart && openSeparated)ControlScene("separate",1);
                else if(Plan.Kind=="files")StartFiles();
                if(forecast!=null)Weather(forecast);
                if(pendingDaylight.HasValue)GlobeDaylight(pendingDaylight.Value);
                return;
            }
            if(!Ready)return;
            if(Plan.Kind=="files"){FileMessage(parts[2],parts[3]);return;}
            if(parts[2]=="select" && (parts[3]=="" || Plan.Parts.Contains(parts[3]))) {Selected=parts[3];return;}
            if(Plan.Kind=="earth" && parts[2]=="country")
            {
                // Never treat a WebView message as free-form command text.
                if(CountrySelected!=null && parts[3].Length==2 && parts[3][0]>='A' && parts[3][0]<='Z' &&
                    parts[3][1]>='A' && parts[3][1]<='Z') CountrySelected(parts[3]);
                return;
            }
            if(parts[2]=="cite")
            {
                string url;
                if(Reference!=null && Plan.Citations.TryGetValue(parts[3],out url)) {Timeline.Pause();Reference(url);}
                return;
            }
            if(parts[2]=="chapter" && Plan.Parts.Contains(parts[3]))
            {
                int index=Array.FindIndex(Plan.Beats,b=>b.Selection==parts[3]);
                if(index>=0)Timeline.Seek(index,0,false);
                return;
            }
            if(Plan.Kind=="captions" && CaptionMessage(parts[2],parts[3]))return;
            if(parts[2]=="seek" && Plan.Kind!="captions" && Plan.Kind!="environment" && Plan.Kind!="signal")
            {
                int n;
                if(!int.TryParse(parts[3],out n)||n<0||n>1000)return;
                double t=n/1000.0*Plan.Beats.Length;
                int i=Math.Min(Plan.Beats.Length-1,(int)t);
                Timeline.Seek(i,t-i,false);
            }
            else if(parts[3]=="")Action(parts[2]);
        }
        internal bool Action(string action)
        {
            if(disposed)return false;
            if(action=="clear"){Close();return true;}
            if(action=="escape"){if(Full)ToggleSize();else Close();return true;}
            if(action=="full"){ToggleSize();return true;}
            if(!Ready || Timeline==null)
            {
                if(action=="stop" || action=="pause"){holdStart=true;return true;}
                if(action=="silent"){muted=true;return true;}
                return false;
            }
            if(Plan.Kind=="files")
            {
                if(action=="stop" || action=="reset"){ClearFileView(false);return true;}
                return false;
            }
            if(Plan.Kind=="signal" && SignalAction(action))return true;
            if(Plan.Kind=="captions" && CaptionAction(action))return true;
            if((Plan.Kind=="environment" || Plan.Kind=="signal" || Plan.Kind=="captions") && action=="skip")return false;
            switch(action)
            {
                case "replay":Timeline.Replay();break;
                case "play":Timeline.Play();break;
                case "skip":Timeline.Next();break;
                case "pause":Timeline.Pause();break;
                case "stop":Timeline.Stop();break;
                case "mute":case "silent":case "sound":
                    var silent=action=="mute"?!Timeline.Muted:action=="silent";
                    if(!silent && Allowed!=null && !Allowed())
                    {
                        if(Notice!=null)Notice("Enable sound and spoken replies in "+RoninIdentity.Display+" first.");
                        silent=true;
                    }
                    Timeline.Mute(silent);break;
                case "reset":case "inspect":case "xray":case "isolate":case "all":case "scan":
                case "hide":case "reveal":case "preview-undo":ControlScene(action);break;
                default:return false;
            }
            return true;
        }
        private void ToggleSize()
        {
            if(!Full)
            {
                previous=WindowState;
                var screen=Screen.FromControl(this);
                WindowState=FormWindowState.Normal;windowed=Bounds;
                FormBorderStyle=FormBorderStyle.None;
                Bounds=screen.Bounds;
            }
            else
            {
                FormBorderStyle=FormBorderStyle.Sizable;Bounds=windowed;WindowState=previous;
            }
            Full=!Full;ControlScene("full",Full);
        }
        protected override void OnShown(EventArgs e)
        {
            var area=Screen.FromControl(Owner??this).WorkingArea;
            var scale=DeviceDpi/96.0;
            Width=Math.Min((int)(1080*scale),area.Width-12);
            Height=Math.Min((int)(750*scale),area.Height-10);
            Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
            base.OnShown(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !disposed)
            {
                timer.Stop();timer.Dispose();DropSignal(true);ReleaseCaptions();ForgetFolder();Output=null;FolderGrants=null;MetricsAllowed=null;pressure=null;
                if(Timeline!=null) Timeline.Dispose();
                disposed=true;Timeline=null;Plan=null;Say=null;Busy=null;Silence=null;
                if(status!=null)status.Font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
