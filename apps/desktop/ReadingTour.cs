using System;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Hermes.Core;
using Microsoft.Web.WebView2.Core;

namespace Hermes.Desktop
{
    internal sealed class ReadingStep
    {
        public string state {get;set;} public string url {get;set;}
        public string title {get;set;} public string summary {get;set;} public string role {get;set;}
        public int count {get;set;} public int index {get;set;}
        public int left {get;set;} public int top {get;set;} public int width {get;set;} public int height {get;set;}

        internal static ReadingStep Parse(string raw, Uri expected)
        {
            if (raw==null || raw.Length>5500 || expected==null) return null;
            ReadingStep s;
            try { s=new JavaScriptSerializer{MaxJsonLength=5500,RecursionLimit=3}.Deserialize<ReadingStep>(raw); }
            catch(Exception e) { if (e is ArgumentException || e is InvalidOperationException || e is FormatException || e is OverflowException) return null; throw; }
            if (s==null || s.state!="ready" || s.url!=expected.AbsoluteUri || TopicSearch.ReadOnlyLink(s.url)==null ||
                (s.role!="heading" && s.role!="button" && s.role!="link") || s.index<0 || s.index>=s.count || s.count>40 ||
                s.left<0 || s.top<0 || s.width<4 || s.height<4 || s.left>16000 || s.top>16000 ||
                s.width>16000 || s.height>16000) return null;
            s.title=TopicSearch.CleanSnippet(s.title,95);
            s.summary=TopicSearch.CleanSnippet(s.summary,220);
            if (s.title.Length==0) return null;
            return s;
        }

        internal string Caption { get {
            return String.Format("{0} / {1}    {2}   ·   {3}",index+1,count,role,title);
        } }

        internal string Spoken()
        {
            // A guide may use the selected network voice. Never send arbitrary
            // page text, addresses, selection, URL parameters or private data
            // to it. Match public documentation to reviewed local descriptions.
            if (url==TopicSearch.Manual && role=="heading")
            {
                if(Regex.IsMatch(title,@"\ABlender [0-9]{1,2}\.[0-9]{1,2} Reference Manual\z"))
                    return "This is the Blender reference manual. Next, I’ll point out where to begin.";
                if(title=="Getting Started") return "Getting Started covers the setup and the first steps in Blender.";
                if(title=="Sections") return "Here are the manual’s main sections. Switch to Links to inspect individual chapters.";
                if(title=="Get Involved") return "This section explains how to help with the manual.";
            }
            return "I’ve highlighted "+(role=="heading"?"section":role)+" "+(index+1)+" of "+count+". "+
                (role=="heading"?"The heading is in the guide bar.":"I haven’t activated it.");
        }
    }

    internal sealed partial class SiteWatchWindow
    {
        private static readonly Lazy<string> TourScript=new Lazy<string>(()=>{
            using(var resource=typeof(SiteWatchWindow).Assembly.GetManifestResourceStream("Ronin.ReadingTour.js"))
            using(var reader=new StreamReader(resource))return reader.ReadToEnd();
        });
        private readonly string tourMarker=Guid.NewGuid().ToString("N");
        private Button beginRead, readBack, readNext, readLinks, holdRead, endRead;
        private Uri afterLoad;
        private int tourEpoch, tourPosition, tourCount;
        private bool tourActive, tourHeld, tourBusy, showLinks, readOnlyPage;
        private string tourHost;
        private TableLayoutPanel pageGrid;
        private float[] watchRowHeights;
        private int watchRowDpi;
        internal Action<string> Cue;
        internal bool QuietMotion { get;set; }
        internal ReadingStep CurrentStep { get;private set; }
        internal bool Guiding { get { return tourActive || afterLoad!=null; } }
        internal bool StoppedReading { get { return tourHeld; } }
        internal string BrowserStatus { get { return status.Text; } }
        internal bool PageReady { get { return loaded; } }
        internal string VisibleSource { get { return loaded && browser.Source!=null? browser.Source.AbsoluteUri : null; } }

        private void BuildReadingBar(TableLayoutPanel grid,Color surface,Color ink)
        {
            pageGrid=grid;
            var bar=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=6,RowCount=1,Margin=Padding.Empty };
            beginRead=ActionButton("Tour",surface,ink);
            readBack=ActionButton("Back",surface,ink);
            readNext=ActionButton("Next",surface,ink);
            readLinks=ActionButton("Links",surface,ink);
            holdRead=ActionButton("Pause",surface,ink);
            endRead=ActionButton("Stop tour",surface,ink);
            int index=0;
            foreach(var button in new[]{beginRead,readBack,readNext,readLinks,holdRead,endRead})
            {
                string action=new[]{"start","back","next","links","pause","stop"}[index];
                button.Name="Reading_"+action;
                button.AccessibleName="Page guide · "+button.Text;
                button.Click+=delegate{MoveTour(action);};
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/6));
                bar.Controls.Add(button,index++,0);
            }
            grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
            grid.Controls.Add(bar,0,grid.RowCount-1);
            grid.SetColumnSpan(bar,4);
            KeyPreview=true;
            KeyDown+=(sender,e)=>{
                if(!Guiding)return;
                if(e.KeyCode==Keys.Escape)MoveTour("stop");
                else if(e.Alt && e.KeyCode==Keys.Right)MoveTour("next");
                else if(e.Alt && e.KeyCode==Keys.Left)MoveTour("back");
                else return;
                e.Handled=e.SuppressKeyPress=true;
            };
        }

        // Collapse watch, area search, source comparison and tab tools while reading.
        // Keep the address and the tour controls visible, including while paused.
        private void FitReadingArea()
        {
            if(Guiding == (watchRowHeights != null))return;
            bool reading=Guiding;
            int[] rows={1,5,6,7};
            pageGrid.SuspendLayout();
            try
            {
                if(reading)
                {
                    watchRowHeights=new float[rows.Length];
                    watchRowDpi=Math.Max(1,DeviceDpi);
                }
                foreach(Control control in pageGrid.Controls)
                    if(Array.IndexOf(rows,pageGrid.GetRow(control))>=0)
                        control.Visible=!reading;
                for(int i=0;i<rows.Length;i++)
                {
                    var row=pageGrid.RowStyles[rows[i]];
                    if(reading)watchRowHeights[i]=row.Height;
                    row.Height=reading ? 0 : watchRowHeights[i]*DeviceDpi/watchRowDpi;
                }
                if(!reading)watchRowHeights=null;
                Text=RoninIdentity.Display+(reading ? "  ·  Page guide" : "  ·  Website watch");
            }
            finally { pageGrid.ResumeLayout(true); }
        }

        private void SyncGuideBar()
        {
            if(shuttingDown || IsDisposed)return;
            FitReadingArea();
            bool ready=loaded && monitor==null && !tourBusy && browser.Source!=null &&
                TopicSearch.ReadOnlyLink(browser.Source.AbsoluteUri)!=null;
            beginRead.Enabled=ready && !tourActive;
            readLinks.Enabled=ready && !tourHeld;
            readLinks.Text=showLinks?"Headings":"Links";
            readBack.Enabled=ready && tourActive && !tourHeld && tourPosition>0;
            readNext.Enabled=ready && tourActive && !tourHeld && tourPosition+1<tourCount;
            holdRead.Enabled=tourActive;
            holdRead.Text=tourHeld?"Resume":"Pause";
            readLinks.AccessibleName="Guide "+readLinks.Text;
            holdRead.AccessibleName=holdRead.Text+" tour";
            endRead.Enabled=Guiding;
        }

        private void RestrictGuideRequests(CoreWebView2 core)
        {
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested+=(sender,e)=>{
                if (!readOnlyPage || shuttingDown) return;
                var req=e.Request;
                if((req.Method=="GET" || req.Method=="HEAD") && req.Uri.StartsWith("https://",StringComparison.OrdinalIgnoreCase)
                    && SiteWatch.Address(req.Uri)!=null) return;
                e.Response=core.Environment.CreateWebResourceResponse(null,403,"Read-only visit","Content-Type: text/plain");
            };
            core.LaunchingExternalUriScheme+=(sender,e)=>e.Cancel=true;
            core.FrameNavigationStarting+=(sender,e)=>{
                if (readOnlyPage && TopicSearch.ReadOnlyLink(e.Uri)==null) e.Cancel=true;
            };
            core.DocumentTitleChanged+=delegate{
                if(!shuttingDown && tourActive && Regex.IsMatch(core.DocumentTitle??"",
                    @"captcha|sign in|checking your browser|access denied|log in",RegexOptions.IgnoreCase))
                    FinishTour("Guide stopped on a restricted page.");
            };
        }

        internal bool TourAddress(string link,bool reviewed)
        {
            var uri=TopicSearch.ReadOnlyLink(link);
            if(uri==null || monitor!=null || shuttingDown || IsDisposed || (!reviewed && !ReviewDestination(uri)))return false;
            Offer(uri.AbsoluteUri);
            afterLoad=uri;
            status.Text="Opening a read-only tour…";
            SyncGuideBar();
            if(go.Enabled) NavigateTour();
            return true;
        }

        private void NavigateTour()
        {
            var target=afterLoad;
            if(target==null || browser.CoreWebView2==null || shuttingDown)return;
            pendingDestination=target.AbsoluteUri;
            readOnlyPage=true;
            tourHost=target.IdnHost;
            try { browser.CoreWebView2.Navigate(pendingDestination); }
            catch(Exception e)
            {
                if(!BrowserError(e)) throw;
                FinishTour("The public address could not open.");
            }
        }

        private bool CheckTourNavigation(string target,bool redirected)
        {
            if(!readOnlyPage) return true;
            var uri=TopicSearch.ReadOnlyLink(target);
            if(uri!=null && uri.IdnHost==tourHost && (redirected || target==pendingDestination))return true;
            status.Text="That navigation needs a separate review. Choose Page links to inspect its address.";
            return false;
        }

        private static bool BrowserError(Exception e)
        {
            return e is InvalidOperationException || e is ArgumentException || e is System.Runtime.InteropServices.COMException ||
                e is OperationCanceledException || e is System.IO.IOException || e is NotSupportedException;
        }

        private Task<string> RunGuideScript(string action)
        {
            var config=new JavaScriptSerializer().Serialize(new {marker=tourMarker,action=action,index=tourPosition,
                buttons=showLinks,reduce=QuietMotion || SystemInformation.HighContrast || !SystemInformation.IsMenuAnimationEnabled});
            return browser.ExecuteScriptAsync(TourScript.Value+"("+config+")");
        }

        private async void ClearRing()
        {
            try { if(!shuttingDown && !IsDisposed && browser.CoreWebView2!=null) await RunGuideScript("clear"); }
            catch(Exception e) { if(!BrowserError(e))throw; }
        }

        internal void FinishTour(string message)
        {
            bool pending=afterLoad!=null, active=Guiding;
            afterLoad=null;
            ++tourEpoch;
            tourBusy=tourActive=tourHeld=showLinks=false;
            CurrentStep=null;
            tourCount=tourPosition=0;
            if(active && Cue!=null) Cue(null);
            if (shuttingDown || IsDisposed) return;
            if(pending)
            {
                pendingDestination=null;navigation=0;
                try { if(browser.CoreWebView2!=null)browser.CoreWebView2.Stop(); }
                catch(Exception e){ if(!BrowserError(e))throw; }
            }
            if(active)
            {
                ClearRing();
                if(message!=null)status.Text=message;
                changes.Text="Guide off. You can still scroll or choose another public page.";
            }
            SyncGuideBar();
        }

        internal async void MoveTour(string action)
        {
            if (shuttingDown || IsDisposed) return;
            if (action=="stop") { FinishTour("Tour stopped."); return; }
            if (!loaded || monitor!=null || browser.Source==null || TopicSearch.ReadOnlyLink(browser.Source.AbsoluteUri)==null)
            {status.Text="Open a public page and finish any active watch first.";return;}
            if(action=="pause" && tourHeld) action="resume";
            if(action=="pause" && tourActive)
            {
                tourHeld=true;tourBusy=false;++tourEpoch;
                if(Cue!=null)Cue(null);
                ClearRing();
                status.Text="Paused. Scroll freely or resume at the current section.";
                SyncGuideBar();return;
            }
            if (tourBusy || (tourHeld && action!="resume")) return;
            if (action=="links" || action=="start")
            {
                showLinks=action=="links" && !showLinks;
                tourPosition=0;
            }
            else if(!tourActive) return;
            else if(action=="next" && tourPosition+1<tourCount) ++tourPosition;
            else if(action=="back" && tourPosition>0) --tourPosition;
            else if(action!="resume" && action!="read") return;
            readOnlyPage=true;
            var source=browser.Source;
            tourHost=source.IdnHost;
            tourActive=tourBusy=true;
            tourHeld=false;
            int epoch=++tourEpoch, page=generation;
            CurrentStep=null;
            if(Cue!=null) Cue(null);
            SyncGuideBar();
            try
            {
                var operation=RunGuideScript(action);
                var winner=await Task.WhenAny(operation,Task.Delay(5000));
                if(shuttingDown || IsDisposed || epoch!=tourEpoch)return;
                if(page!=generation || browser.Source!=source || winner!=operation)
                {FinishTour("The page changed or took too long. Try again when it settles.");return;}
                string json=await operation;
                var step=ReadingStep.Parse(json,source);
                if(step==null)
                {
                    FinishTour(json!=null && json.Contains("restricted") ?
                        "This page requires access. The guide won’t inspect it." :
                        "No clear target here. Try Links or scroll the page manually.");
                    return;
                }
                CurrentStep=step;
                tourPosition=step.index;
                tourCount=step.count;
                status.Text=step.Caption;
                changes.Text=step.summary.Length>0 ? step.summary : "Read only   ·   Scroll freely   ·   Alt + arrows for sections   ·   Esc stops";
                if(Cue!=null) Cue(step.Spoken());
            }
            catch(Exception e)
            {
                if(!BrowserError(e)) throw;
                if(epoch==tourEpoch) FinishTour("The page was unavailable. The guide has stopped.");
            }
            finally { if(epoch==tourEpoch){tourBusy=false;SyncGuideBar();} }
        }
    }
}
