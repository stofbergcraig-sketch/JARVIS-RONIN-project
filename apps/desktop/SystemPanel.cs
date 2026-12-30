using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed class SystemPanel : Control
    {
        private readonly List<double?[]> series=new List<double?[]>();
        internal MachineSample Sample {get;private set;}
        internal int Observations {get;private set;}
        private readonly Stopwatch elapsed=Stopwatch.StartNew();
        private CancellationTokenSource sampling;
        private long next;
        private bool paused;
        internal bool Active {get{return sampling!=null;}}
        private string state="Reading local counters…";
        internal SystemPanel()
        {
            Name="System samples";AccessibleName="Current system readings";
            Dock=DockStyle.Fill;MinimumSize=new Size(330,210);
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.ResizeRedraw,true);
        }
        internal void Pause(bool suspend)
        {
            paused=suspend;
            if(suspend)SuspendSample();
            else next=0;
            Invalidate();
        }
        internal void SuspendSample()
        {
            if(sampling!=null)sampling.Cancel();
        }
        internal void DisallowMemory()
        {
            if(Sample!=null){Sample.Ram=null;Sample.MayReadRam=false;}
            foreach(var row in series)row[1]=null;
            SuspendSample();ApplyDescription();Invalidate();
        }
        private void ApplyDescription()
        {
            AccessibleDescription=Sample==null?state:string.Join(", ",Sample.Labels.Zip(Sample.Values,(k,v)=>k+" "+v))+". "+Sample.Detail;
        }
        internal async void UpdateVisible(bool permission)
        {
            if(!Visible||IsDisposed||paused||sampling!=null||elapsed.ElapsedMilliseconds<next)return;
            using(var work=new CancellationTokenSource())
            {
                sampling=work;
                try
                {
                    var snap=await Task.Run(()=>MachineSample.Capture(permission,work.Token));
                    if(work.IsCancellationRequested||IsDisposed||!Visible||paused)return;
                    Sample=snap;Observations++;series.Add(snap.Fractions);
                    if(series.Count>42)series.RemoveAt(0);
                    state="Observed at "+snap.At.ToString("HH:mm:ss")+"    ·    bars show usage";
                    ApplyDescription();Invalidate();
                }
                catch(OperationCanceledException){}
                catch(Exception e)
                {
                    if(e is OutOfMemoryException)throw;
                    state="Latest reading unavailable.";
                    if(!IsDisposed){Sample=null;ApplyDescription();Invalidate();}
                }
                finally
                {
                    next=elapsed.ElapsedMilliseconds+(work.IsCancellationRequested?0:Sample!=null&&Sample.Adapter!=null?2000:5000);
                    sampling=null;
                }
            }
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if(!Visible)SuspendSample();
            base.OnVisibleChanged(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)SuspendSample();
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            bool high=SystemInformation.HighContrast;
            Color ink=ForeColor,muted=high?ink:Paper.Note,gold=high?SystemColors.Highlight:Paper.Ink;
            float scale=DeviceDpi/96f;
            int w=Width,h=Height,head=Font.Height+6;
            TextRenderer.DrawText(g,paused?"Paused    ·    last sample retained":state,Font,new Rectangle(0,0,w,head),gold,
                TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            var reading=Sample;if(reading==null)return;
            int footer=Font.Height*(w<560*scale?3:2)+5;
            int row=(h-head-footer)/5;
            var label=reading.Labels;var value=reading.Values;var plot=reading.Fractions;
            int left=(int)(w*.28),right=(int)(w*.65),width=right-left;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var line=new Pen(gold,Math.Max(1,scale*1.4f)))
            using(var track=new SolidBrush(high?SystemColors.GrayText:Paper.Shade(70)))
            using(var bright=new SolidBrush(gold))
            {
                for(int i=0;i<5;i++)
                {
                    int y=head+row*i;
                    var flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
                    TextRenderer.DrawText(g,label[i],Font,new Rectangle(0,y,left,row),ink,flags);
                    TextRenderer.DrawText(g,value[i],Font,new Rectangle(right+3,y,w-right-3,row),ink,flags|TextFormatFlags.Right);
                    if(!plot[i].HasValue)continue;
                    float mid=y+.67f*row;
                    g.FillRectangle(track,left,mid,width,Math.Max(2,scale*2.5f));
                    g.FillRectangle(bright,left,mid,(float)(width*plot[i].Value),Math.Max(2,scale*2.5f));
                    if(i!=0&&i!=2)continue;
                    PointF? previous=null;
                    for(int n=0;n<series.Count;n++)
                    {
                        var p=series[n][i];
                        if(!p.HasValue){previous=null;continue;}
                        var point=new PointF(left+width*(42-series.Count+n)/41f,mid-4-(float)(row*.48*p.Value));
                        if(previous.HasValue)g.DrawLine(line,previous.Value,point);
                        previous=point;
                    }
                }
            }
            TextRenderer.DrawText(g,reading.Detail,Font,new Rectangle(0,h-footer+3,w,footer-3),muted,
                TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
    }
}
