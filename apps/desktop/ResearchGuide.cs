using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private Action tourTopic;
        private SiteWatchWindow guidedPreview;

        private void OpenGuidedPage(TopicSearch.Page target)
        {
            if (closing || assistant==null || target==null || hasTurn || launchRequest!=null || checkpoint.Pending) return;
            var uri=TopicSearch.ReadOnlyLink(target.Link);
            if(uri==null || target.Status=="Restricted")
            { ShowState("Choose another readable public source."); return; }
            if(studio!=null&&!studio.IsDisposed)studio.Action("pause");
            if(playTopic!=null) playTopic(false);
            bool newPreview=siteView==null || siteView.IsDisposed;
            ShowSiteWatch("");
            if(newPreview)guidedPreview=siteView;
            if (siteView==null || siteView.IsDisposed) return;
            var reviewed=target.Article || target.Kind=="REFERENCE" || target.Kind=="DOCUMENTATION" || target.Kind=="RELEASE INDEX";
            if (!siteView.TourAddress(uri.AbsoluteUri,reviewed))
                ShowState("Tour not started. Finish any active watch and review the destination first.");
        }

        private bool TourCommand(string input)
        {
            string phrase=IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(input).TrimEnd('.', '!', '?').ToLowerInvariant());
            switch(phrase)
            {
                case "tour this source": case "take me through this source": case "tour this result":
                    if(tourTopic==null) return false;
                    tourTopic(); return true;
                case "show off this page": case "show off this website": case "show me around this website":
                case "show off the current website": case "show off this site":
                case "give me a tour of this page": case "talk me through this page":
                case "guide me through this page": case "guide me through the page":case "walk me through this page":
                case "guide me through this site":case "guide me through this website": case "tour this page": case "tour this website":
                case "start a tour": case "start the tour": case "narrate this page":
                    if (siteView!=null && !siteView.IsDisposed && siteView.PageReady) siteView.MoveTour("start");
                    else if (tourTopic!=null) tourTopic();
                    else ShowState("Open a public page in Website watch or use Tour on a research card.");
                    return true;
            }
            if(siteView==null || siteView.IsDisposed) return false;
            if(phrase=="show page links" || phrase=="point out the buttons" || phrase=="guide the links")
            { siteView.MoveTour("links"); return true; }
            if(!siteView.Guiding) return false;
            switch(phrase)
            {
                case "next section":case "next heading":case "next link":case "next stop":siteView.MoveTour("next");break;
                case "previous section":case "previous heading":case "previous link":case "back a section":siteView.MoveTour("back");break;
                case "read this section":case "read the heading": siteView.MoveTour("read");break;
                case "pause tour":case "pause the tour":if(!siteView.StoppedReading)siteView.MoveTour("pause");break;
                case "resume tour":case "resume the tour":if(siteView.StoppedReading)siteView.MoveTour("resume");break;
                case "stop tour":case "stop the tour":case "end tour":case "end the tour":case "clear tour":case "clear highlight":
                    siteView.MoveTour("stop");break;
                default:return false;
            }
            return true;
        }
    }

    internal sealed partial class TopicPhoto
    {
        private string sourceHost, category, summary;
        private bool productModel;

        private Bitmap studyImage;
        private string studyCaption;
        internal bool HasStudy { get { return studyImage!=null; } }

        internal void LinkStudy(EngineeringModel model,CadDesign design)
        {
            if(model==null || HasStudy || design.Kind=="step")return;
            // Rasterise once at twice the nominal display size. Repainting or
            // paging never walks the geometry or takes a desktop screenshot.
            var surface=new Bitmap(680,452,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                using(var view=new EngineeringViewport { BackColor=Color.Black })
                using(var g=Graphics.FromImage(surface))
                {
                    g.TranslateTransform(340,226);
                    view.SetModel(model);
                    bool bracket=design.Kind=="bracket";
                    if(design.Kind=="gearbox")
                        view.DrawAssembly(g,.42f,.84f,0,628,414);
                    else view.DrawAssembly(g,bracket?2.34f:.58f,.45f,bracket?.37f:.92f,628,414);
                }
                var values=design.Dimensions;
                var note=design.Kind=="surface"?"Reference mesh":design.Kind=="catalogue"?"Faceted illustration":design.Kind=="bracket"? values["Spacing"]+" mm centres" : values["Bore"]+" mm bore";
                studyCaption=(design.Kind=="gearbox" ? "Gear train" : model.Parts.Length+" parts")+"   ·   "+note;
                studyImage=surface;
            }
            finally { if(studyImage==null)surface.Dispose(); }
        }

        internal void Source(TopicSearch.Page page,string demo,Color accent,bool motion)
        {
            sourceHost=new Uri(page.Link).IdnHost;
            category=page.Kind;
            summary=page.Detail;
            light=accent;
            productModel=!String.IsNullOrEmpty(demo);
            if(productModel && HasStudy)summary=studyCaption;
            if(productModel && !HasStudy && assembly==null)
            {
                var model=EngineeringModel.Demo.Make(demo.ToLowerInvariant());
                if(model!=null)
                {
                    assembly=new EngineeringViewport { BackColor=Color.Black };
                    assembly.SetModel(model.Mesh);
                }
            }
            // A plain source icon is a document, never a drawing of the product.
            if(productModel && !HasStudy && assembly==null)
            {
                productModel=false;
                summary=sourceHost;
            }
            AccessibleName=sourceHost+" · "+summary;
            animate=motion;
            fade.Stop();
            if(animate){elapsed.Restart();fade.Start();}
            Invalidate();
        }

        private void PaintSource(Graphics g)
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var t=animate?Ease(Math.Min(1,elapsed.Elapsed.TotalMilliseconds/530)):1;
            float unit=Math.Min(Width,Height)/320f;
            float cx=Width*.5f, cy=Height*.46f;
            var box=new Rectangle(0,0,Width,Height);
            using(var wash=new LinearGradientBrush(box,Color.FromArgb(35,light),Color.FromArgb(2,light),135f))
                g.FillRectangle(wash,box);
            var before=g.Save();
            g.TranslateTransform(cx,cy);
            float k=(float)(unit*(.83+.17*t));
            g.ScaleTransform(k,k);
            using(var orbit=new Pen(Color.FromArgb(78,light),1f))
            using(var edge=new Pen(light,2.2f))
            {
                g.DrawEllipse(orbit,-104,-104,208,208);
                CoreGraphic.DrawRingArc(g,edge,104,22,(float)(60*t));
                CoreGraphic.DrawRingArc(g,edge,104,202,(float)(60*t));
                if(productModel && HasStudy)
                {
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(studyImage,new Rectangle(-170,-113,340,226));
                }
                else if(productModel && assembly!=null)
                {
                    g.ScaleTransform(.51f,.51f);
                    assembly.DrawAssembly(g,(float)(.66+t*.2),-.35f,.18f,370,350);
                }
                else
                {
                    var points=new[]{new PointF(-48,-69),new PointF(22,-69),new PointF(48,-43),new PointF(48,69),new PointF(-48,69)};
                    g.DrawPolygon(edge,points);
                    g.DrawLines(orbit,new[]{points[1],new PointF(22,-43),points[2]});
                    for(int n=0;n<5;n++)g.DrawLine(n==0?edge:orbit,-29,n*17-26,n==4?11:29,n*17-26);
                }
            }
            g.Restore(before);
            var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
            var line=new Rectangle(8,(int)(Height*.817),Width-16,(int)(Height*.09));
            TextRenderer.DrawText(g,productModel?"CAD   /   ILLUSTRATION":category,Font,line,light,flags);
            line.Offset(0,line.Height);
            TextRenderer.DrawText(g,summary??sourceHost,Font,line,ForeColor,flags);
        }
    }
}
