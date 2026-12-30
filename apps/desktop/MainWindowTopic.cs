using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class TopicPhoto : Control
    {
        private Bitmap image;
        private readonly Stopwatch elapsed=new Stopwatch();
        private readonly System.Windows.Forms.Timer fade=new System.Windows.Forms.Timer { Interval=24 };
        private bool animate;
        internal bool HasPhoto { get { return image!=null; } }
        internal TopicPhoto()
        {
            DoubleBuffered=true;
            Dock=DockStyle.Fill;
            Margin=new Padding(0,8,18,8);
            AccessibleRole=AccessibleRole.Graphic;
            fade.Tick+=delegate { if(Cinema || elapsed.ElapsedMilliseconds>=550)fade.Stop(); Invalidate(); };
        }
        internal void Present(Bitmap next,string description,bool motion)
        {
            fade.Stop();
            if(image!=null) image.Dispose();
            image=next;
            AccessibleName=description;
            animate=motion && (next!=null || Cinema);
            if(Cinema) SetLens();
            else if(animate){elapsed.Restart(); fade.Start();}
            Invalidate();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){fade.Dispose();ClearLens();if(studyImage!=null)studyImage.Dispose();if(assembly!=null)assembly.Dispose();if(image!=null)image.Dispose();image=null;}
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(Width<=1 || Height<=1) return;
            var g=e.Graphics;
            if(Cinema)
            {
                PaintFilm(g);
                // Schedule only after drawing. A slow display must never starve voice or clicks.
                if(elapsed.IsRunning && elapsed.ElapsedMilliseconds<14000)fade.Start();
                return;
            }
            if (sourceHost!=null && Width>100 && Height>100) { PaintSource(g); return; }
            if(image==null)
            {
                TextRenderer.DrawText(g,AccessibleName??"",Font,ClientRectangle,ForeColor,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
                return;
            }
            double t=animate?Math.Min(1,elapsed.ElapsedMilliseconds/550.0):1;
            double k=SurfaceMotion.Ease((float)t);
            double scale=Math.Min(Width/(double)image.Width,Height/(double)image.Height)*(.965+.035*k);
            int w=Math.Max(1,(int)(image.Width*scale)), h=Math.Max(1,(int)(image.Height*scale));
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(image,new Rectangle((Width-w)/2,(Height-h)/2,w,h));
            if(t<1) using(var wash=new SolidBrush(Color.FromArgb((int)(255*(1-k)),BackColor))) g.FillRectangle(wash,ClientRectangle);
        }
    }

    internal sealed partial class MainWindow
    {
        private Form topicWindow;
        private int researchCardCount;
        private CancellationTokenSource topicWork;
        private Action<int> stepTopic;
        private Action showTopicSource;
        private Action<bool> playTopic;
        private bool advancingTopics;
        private bool ResearchPending { get { return topicWork!=null || advancingTopics; } }

        private void EndResearch()
        {
            var work=topicWork;
            topicWork=null;
            if(work!=null) work.Cancel();
            if(topicWindow!=null && !topicWindow.IsDisposed) topicWindow.Close();
        }

        private bool TopicNavigation(string text)
        {
            if(topicWindow==null || topicWindow.IsDisposed) return false;
            string words=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('.','?','!').ToLowerInvariant());
            switch(words)
            {
                case "inspect this": case "inspect this model": if(inspectChapter==null)return false; inspectChapter();return true;
                case "close showreel": case "close the showreel": case "close research": case "close the research": case "close the research window": EndResearch(); return true;
                case "pause showreel": case "pause slides": case "pause research": if(playTopic!=null) playTopic(false); return true;
                case "resume showreel": case "play slides": case "resume slides": case "resume research": if(playTopic!=null) playTopic(true); return true;
                case "next chapter": case "next picture": case "next slide": case "next result": if(stepTopic!=null) stepTopic(1); return true;
                case "previous chapter": case "previous picture": case "previous slide": case "previous result": if(stepTopic!=null) stepTopic(-1); return true;
                case "open the source": case "open this source": if(showTopicSource!=null) showTopicSource(); return true;
                default: return false;
            }
        }

        // Index links are pre-filtered, and Brave still requires one-time review.
        private void ReviewSource(string url)
        {
            if(closing || hasTurn || launchRequest!=null || RoutineActive || InboxActive || checkpoint.Pending) return;
            EndResearch();
            Submit("Open "+url+" in Brave",CommandSource.Desktop);
        }

        private async Task ResearchTopic(TopicSearch search, string words, CommandSource source)
        {
            EndResearch();
            if(studio!=null&&!studio.IsDisposed)studio.Action("pause");
            songPicks=null;
            StopCadShow();
            Append("You",words,ink);
            var lifetime=new CancellationTokenSource();
            var token=lifetime.Token;
            topicWork=lifetime;
            var panel=UtilityWindow(RoninIdentity.Display + "   ·   Research",new Size(846,466));
            panel.Name="TopicResearch";
            panel.Icon=Icon;
            topicWindow=panel;
            TrackPresentation(panel);
            panel.StartPosition=FormStartPosition.Manual;
            panel.FormBorderStyle=FormBorderStyle.Sizable;
            panel.MaximizeBox=true;
            panel.MinimumSize=new Size(490,390);
            panel.KeyPreview=true;
            var layout=Grid(2,4);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,47));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,53));
            foreach(int height in new[]{38,0,38,50})layout.RowStyles.Add(height==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));
            var header=MakeLabel((search.Extended?"SOURCES    /    ":"WIKIPEDIA    /    ")+search.Topic,11,FontStyle.Bold,accent,ContentAlignment.MiddleLeft);
            header.UseMnemonic=false;
            header.AutoEllipsis=true;
            header.Dock=DockStyle.Fill;
            var progress=MakeLabel("Looking up the topic…",10,FontStyle.Regular,subdued,ContentAlignment.MiddleRight);
            progress.Dock=DockStyle.Fill;
            var photo=new TopicPhoto {BackColor=surface,ForeColor=subdued,AccessibleName="Loading",Name="ResearchPicture"};
            var reading=Grid(1,2);
            reading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            reading.RowStyles.Add(new RowStyle(SizeType.Absolute,67));
            reading.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var title=MakeLabel("Researching…",18,FontStyle.Bold,ink,ContentAlignment.MiddleLeft);
            title.Name="ResearchTitle";
            title.Dock=DockStyle.Fill;
            title.UseMnemonic=false;
            title.AutoEllipsis=true;
            var body=new TextBox { Dock=DockStyle.Fill, Name="ResearchExcerpt",ReadOnly=true, Multiline=true,BorderStyle=BorderStyle.None,
                ScrollBars=ScrollBars.None,BackColor=BackColor,ForeColor=ink,Font=new Font("Segoe UI",Font.Size*1.18f),
                AccessibleName="Public source extract",Text=search.Extended ? "Checking public sources…" : "Looking for an introduction and related topics." };
            EventHandler fitExcerpt=delegate {
                if(body.Width<25 || body.Height<20)return;
                int height=TextRenderer.MeasureText(body.Text,body.Font,new Size(body.Width-10,int.MaxValue),
                    TextFormatFlags.TextBoxControl|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height;
                body.ScrollBars=height>=body.Height-4 ? ScrollBars.Vertical : ScrollBars.None;
            };
            body.SizeChanged+=fitExcerpt;
            body.TextChanged+=fitExcerpt;
            reading.Controls.Add(title,0,0); reading.Controls.Add(body,0,1);
            var credit=MakeLabel("",9,FontStyle.Regular,subdued,ContentAlignment.MiddleLeft);
            credit.UseMnemonic=false;credit.AutoEllipsis=true;credit.Dock=DockStyle.Fill;
            var attribution=MakeLabel("Wikipedia contributors   ·   CC BY-SA   ·   Excerpt",9,FontStyle.Regular,subdued,ContentAlignment.MiddleLeft);
            attribution.Dock=DockStyle.Fill;
            var buttons=Grid(8,1);
            bool movie=search.Present && assistant.Preferences.FilmResearch && !SystemInformation.HighContrast;
            bool motion=!assistant.Preferences.ReduceMotion && DesktopButton.SurfaceMotionEnabled;
            var advance=new System.Windows.Forms.Timer { Interval=14000 };
            var play=MakeButton("Play",false);
            play.Name="PlayResearch";
            play.AccessibleName="Play or pause slides";
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var previous=MakeButton("Back",false);
            bool focusTour=search.Blender || search.Example!=null;
            var next=MakeButton("Next",!focusTour);
            var view=MakeButton("Source",false);
            view.Name="OpenResearchSource";
            var tour=MakeButton("Tour",focusTour);
            tour.Name="TourSource";
            tour.AccessibleName="Guide this public page in a private browser";
            var imageInfo=MakeButton("Image info",false);
            var web=MakeButton("Search web",false);
            var close=MakeButton("Close",false);
            int i=0;
            foreach(var b in new[]{previous,play,next,view,tour,imageInfo,web,close})
            {
                buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/8));
                buttons.Controls.Add(b,i++,0);
                b.Enabled=b==close || b==web;
            }
            layout.Controls.Add(header,0,0); layout.Controls.Add(progress,1,0);
            layout.Controls.Add(photo,0,1); layout.Controls.Add(reading,1,1);
            layout.Controls.Add(credit,0,2);layout.Controls.Add(attribution,1,2);
            layout.Controls.Add(buttons,0,3);layout.SetColumnSpan(buttons,2);
            panel.Controls.Add(layout);
            if(movie)
            {
                panel.Padding=Padding.Empty;
                panel.FormBorderStyle=FormBorderStyle.None;
                panel.AutoScaleMode=AutoScaleMode.None;
                layout.RowStyles[0].Height=ScalePixels(40);
                layout.RowStyles[2].Height=ScalePixels(42);
                layout.RowStyles[3].Height=ScalePixels(50);
                reading.RowStyles[0].Height=ScalePixels(76);
                panel.Bounds=Screen.FromControl(this).WorkingArea;
                var read=MakeButton("Read",false);
                read.AccessibleName="Switch between film and reading view";
                buttons.ColumnCount=9;
                buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/9));
                foreach(ColumnStyle column in buttons.ColumnStyles)column.Width=100f/9;
                buttons.Controls.Add(read,8,0);
                var stage=Grid(1,2);
                stage.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                stage.RowStyles.Add(new RowStyle(SizeType.Absolute,Math.Max(48,Math.Min(90,panel.Height/15))));
                stage.BackColor=Color.Black;
                panel.Controls.Add(stage);
                Action<bool> cinema=on=>{
                    panel.SuspendLayout();
                    layout.SuspendLayout();stage.SuspendLayout();
                    photo.FilmMode(on,accent,motion);
                    if(on){
                        layout.SetColumnSpan(buttons,1);
                        stage.Controls.Add(photo,0,0);
                        stage.Controls.Add(buttons,0,1);
                    } else {
                        layout.Controls.Add(photo,0,1);
                        layout.Controls.Add(buttons,0,3);
                        layout.SetColumnSpan(buttons,2);
                    }
                    layout.Visible=!on;
                    stage.Visible=on;
                    read.Text=on?"Read":"Film";
                    stage.ResumeLayout(true);layout.ResumeLayout(true);
                    panel.ResumeLayout(true);
                };
                Font buttonFont=null;
                panel.Disposed+=delegate {if(buttonFont!=null)buttonFont.Dispose();};
                EventHandler sizeFilm=delegate {
                    int margin=Math.Max(4,panel.ClientSize.Width/18);
                    stage.Padding=new Padding(0,0,0,Math.Max(5,panel.ClientSize.Height/45));
                    buttons.Margin=new Padding(margin,0,margin,0);
                    int pixels=Math.Max(11,Math.Min(24,panel.ClientSize.Width/95));
                    if(buttonFont==null || buttonFont.Size!=pixels)
                    {
                        var previousFont=buttonFont;
                        buttonFont=new Font("Segoe UI",pixels,FontStyle.Regular,GraphicsUnit.Pixel);
                        foreach(Control button in buttons.Controls)button.Font=buttonFont;
                        if(previousFont!=null)previousFont.Dispose();
                    }
                };
                panel.SizeChanged+=sizeFilm;
                sizeFilm(null,null);
                read.Click+=delegate{if(playTopic!=null)playTopic(false);cinema(!photo.Cinema);};
                photo.Chapter(search.Topic,"Finding the opening story…",0,0);
                cinema(true);
            }
            panel.FormClosed+=delegate {
                advance.Dispose();
                if(topicWindow!=panel)return;
                playTopic=null;advancingTopics=false;
                researchCardCount=0;
                topicWindow=null;stepTopic=null;showTopicSource=null;tourTopic=null;
                if(topicWork==lifetime){topicWork=null;lifetime.Cancel();}
                if(!closing && !IsDisposed)UpdateActions();
            };
            close.Click+=delegate {panel.Close();};
            web.Click+=delegate {ReviewSource(search.WebUrl);};
            panel.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Escape)panel.Close();
                else if(stepTopic!=null && (e.KeyCode==Keys.Right || e.KeyCode==Keys.Left))
                    stepTopic(e.KeyCode==Keys.Right ? 1 : -1);
                else return;
                e.Handled=e.SuppressKeyPress=true;
            };
            panel.ResumeLayout(true);
            panel.Shown+=delegate {
                var area=Screen.FromControl(this).WorkingArea;
                if(movie){panel.Bounds=area;return;}
                panel.Size=new Size(Math.Min(panel.Width,area.Width),Math.Min(panel.Height,area.Height));
                panel.Location=new Point(area.X+(area.Width-panel.Width)/2,area.Y+(area.Height-panel.Height)/2);
            };
            panel.Show(this);
            body.Font=new Font("Segoe UI",Math.Max(11,title.Font.SizeInPoints*.67f));
            UpdateActions();
            try
            {
                var pages=await search.Read(token);
                if(token.IsCancellationRequested || closing || panel.IsDisposed)return;
                if(pages.Count==0)throw new InvalidDataException();
                researchCardCount=pages.Count;
                RememberReference(search.Example);
                if(!pages[0].Article)
                {
                    bool multiple=pages.Count>1;
                    for(int n=0;n<8;n++)
                    {
                        bool visible=n!=5 && (n>2 || multiple);
                        buttons.GetControlFromPosition(n,0).Visible=visible;
                        buttons.ColumnStyles[n].SizeType=visible?SizeType.Percent:SizeType.Absolute;
                        buttons.ColumnStyles[n].Width=visible?100f/(multiple?7:4):0;
                    }
                    var study=VisibleDesign;
                    if(search.Example!=null && study!=null && study.Scene.CardModel!=null && studioProduct==search.Topic)
                        photo.LinkStudy(study.Scene.CardModel,study.Design);
                }
                int index=0;
                var photos=new Bitmap[pages.Count];
                int displayedImage=-1;
                bool[] ready=new bool[pages.Count];
                panel.FormClosed+=delegate{foreach(var bmp in photos) if(bmp!=null) bmp.Dispose();};
                Action updatePicture=()=>{
                    displayedImage=index;
                    var entry=pages[index];
                    if (!entry.Article)
                    {
                        var link=new Uri(entry.Link);
                        photo.Source(entry,search.Example!=null && entry.Kind=="REFERENCE"?search.Topic:null,accent,motion);
                        photo.AccessibleDescription=entry.extract;
                        imageInfo.Enabled=false;
                        credit.Text=link.IdnHost+(entry.CheckedUtc==default(DateTime) || entry.Kind=="REFERENCE"?"":"    ·    "+entry.CheckedUtc.ToLocalTime().ToString("HH:mm:ss"));
                        attribution.Text=entry.Status;
                        return;
                    }
                    // Keep the original article even when it has no freely usable lead photograph.
                    // A related illustration gets its own title and its own credit link.
                    if (ready[index] && photos[index]==null)
                    {
                        int related=Array.FindIndex(photos,b=>b!=null);
                        if(related>=0) displayedImage=related;
                    }
                    var p=pages[displayedImage];
                    var image=photos[displayedImage];
                    photo.Credit=image==null?"":(displayedImage==index?"Wikimedia Commons":"Related image  /  "+p.title);
                    photo.AccessibleDescription=title.Text+" — "+body.Text;
                    photo.Present(image==null ? null : new Bitmap(image),image==null ? ready[index] ? "No image available" : "Loading image…" : (displayedImage==index ? "" : "Related image: ")+p.title,motion);
                    credit.Text=image==null ? "" : (displayedImage==index ? "Wikimedia Commons   ·   "+p.pageimage : "Related   ·   "+p.title);
                    imageInfo.Enabled=image!=null;
                };
                Action<int> display=delta=>{
                    index=(index+pages.Count+delta)%pages.Count;
                    var p=pages[index];
                    progress.Text=(index+1).ToString("00")+"    /    "+pages.Count.ToString("00");
                    header.Text=(p.Article?"WIKIPEDIA":p.Kind)+"    /    "+search.Topic;
                    progress.Text=(search.Notice==null?"":search.Notice+"     ·     ")+progress.Text;
                    progress.AutoEllipsis=attribution.AutoEllipsis=true;
                    tour.Enabled=p.Status!="Restricted" && TopicSearch.ReadOnlyLink(p.Link)!=null;
                    title.Text=p.title;
                    body.Text=p.extract;
                    body.Select(0,0);
                    if(movie)photo.Chapter(p.title,p.extract,index+1,pages.Count);
                    updatePicture();
                };
                playTopic=enabled=>{
                    advancingTopics=enabled && pages.Count>1;
                    play.Text=advancingTopics ? "Pause" : "Play";
                    advance.Enabled=advancingTopics;
                    if(movie)photo.Hold(!enabled);
                    UpdateActions();
                };
                stepTopic=delta=>{playTopic(false); display(delta);};
                play.Enabled=next.Enabled=previous.Enabled=pages.Count>1;
                play.Click+=delegate {playTopic(!advancingTopics);};
                advance.Tick+=delegate {
                    if(!advancingTopics || topicWindow!=panel || panel.WindowState==FormWindowState.Minimized ||
                        !panel.ContainsFocus || (voice!=null && voice.IsTurnActive) || !ready[(index+1)%pages.Count])return;
                    if(index==pages.Count-1) playTopic(false);
                    else display(1);
                };
                previous.Click+=delegate{stepTopic(-1);};
                next.Click+=delegate{stepTopic(1);};
                showTopicSource=()=>ReviewSource(pages[index].Link);
                tourTopic=()=>OpenGuidedPage(pages[index]);
                tour.Click+=delegate { if(tourTopic!=null)tourTopic(); };
                view.Enabled=true;
                view.Click+=delegate{showTopicSource();};
                imageInfo.Click+=delegate{ReviewSource(pages[displayedImage].Credit);};
                display(0);
                assistant.Engine.ProjectUpdate(movie ? "Opened a public research presentation." : "Looked up a public article.",true);
                // The user may already have chosen Read while the network request was in flight.
                playTopic(photo.Cinema && motion && assistant.Preferences.AdvanceFilm);
                var first=pages[0];
                string intro=first.extract;
                if(first.Article)
                    ReportLocalReply("Wikipedia · "+first.title+Environment.NewLine+intro,source,
                        "According to Wikipedia, "+(movie ? TopicPhoto.Narration(intro) : intro), saveFullText:true);
                else
                {
                    string spoken=search.Example!=null ? search.Example.Name+" is a real example. "+search.Example.Difference :
                        first.Kind=="RELEASE INDEX" ? intro : first.Kind=="DOCUMENTATION" ?
                        "I couldn't confirm the latest release. The official manual is available." :
                        "I found "+pages.Count+" public "+(pages.Count==1?"source.":"sources.")+" Check the dates before relying on them.";
                    ReportLocalReply(first.title+" · "+new Uri(first.Link).IdnHost+Environment.NewLine+intro+Environment.NewLine+
                        first.Status,source,spoken);
                }
                for(int n=0;n<pages.Count;n++)
                {
                    if(!pages[n].Article) {ready[n]=true;continue;}
                    Bitmap image=null;
                    try { image=await TopicSearch.Picture(pages[n],token); }
                    catch(Exception e) { if(!SearchFailure(e) && !(e is OutOfMemoryException)) throw; }
                    if(token.IsCancellationRequested || closing || panel.IsDisposed)
                    {
                        if(image!=null)image.Dispose();
                        return;
                    }
                    photos[n]=image;ready[n]=true;
                    if(index==n || (ready[index] && image!=null && !photo.HasPhoto))updatePicture();
                    if(n+1<pages.Count) await Task.Delay(260,token);
                }
            }
            catch(Exception e)
            {
                if(!SearchFailure(e)) throw;
                if(token.IsCancellationRequested || closing || panel.IsDisposed)return;
                title.Text="No article available";
                progress.Text=e is TopicSearch.RateLimit ? "Try again later" : "Try another topic";
                attribution.Text="";
                photo.Present(null,"No preview",false);
                body.Text=e is TopicSearch.RateLimit ? "Wikipedia has temporarily limited requests. Try again later or use Search web." :
                    e is InvalidDataException ? "I couldn’t find an article for those words. Try a shorter topic or Search web." :
                    "Wikipedia didn’t respond. Check the connection or try Search web.";
                if(movie){photo.Chapter(title.Text,body.Text,0,0);photo.Hold(true);}
                ReportLocalReply(body.Text,source);
            }
            finally
            {
                if(topicWork==lifetime)topicWork=null;
                lifetime.Dispose();
                if(!closing && !IsDisposed)UpdateActions();
            }
        }

        private static bool SearchFailure(Exception e)
        {
            return e is HttpRequestException || e is OperationCanceledException || e is IOException ||
                e is InvalidOperationException || e is ArgumentException || e is InvalidDataException ||
                e is FormatException || e is OverflowException || e is System.Runtime.InteropServices.ExternalException;
        }
    }
}
