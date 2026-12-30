using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed class StudyCanvas : Control
    {
        private WorkshopStudy source;
        private float yaw=.62f,pitch=.5f,zoom=1,spread;
        private int highlight=-1,other=-1;
        private CancellationTokenSource job;
        private StudyFrame frame;
        private Bitmap picture;
        private int revision,drawn;
        private Point down,last;
        private Point? crosshair;
        private bool drag,moved;
        private Vector3? a,b;
        private readonly Stopwatch turn=new Stopwatch();
        private System.Windows.Forms.Timer clock;
        private long separationStart,measurementStart;
        private float separationFrom,separationTo,measurement=1;
        private string distance;
        private int turnFrames,turnIndex;
        private float export=-1;
        internal Action PreviewChanged {get;set;}
        internal bool Playing {get{return turn.IsRunning;}}
        internal Action<Vector3,int> Pick {get;set;}
        internal Action<string> PickHint {get;set;}
        internal bool Ready {get{return frame!=null && drawn==revision;}}
        internal float Yaw {get{return yaw;}}
        internal bool Catalogue {get;set;}
        internal StudyCanvas()
        {
            DoubleBuffered=true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable,true);
            BackColor=Color.FromArgb(8,10,13);ForeColor=Paper.Ink;TabStop=true;
            Dock=DockStyle.Top;Height=252;
            Cursor=Cursors.Hand;AccessibleName="Model preview";
            AccessibleDescription="Drag to orbit. Arrow keys rotate. Plus and minus change magnification. Home resets.";
        }
        internal void Model(WorkshopStudy study,bool reset)
        {
            StopPreview();
            if(Catalogue && study!=source)
            {
                if(picture!=null){picture.Dispose();picture=null;}
                frame=null;Invalidate();
            }
            source=study;highlight=other=-1;a=b=null;distance=null;
            if(reset){spread=0;ResetView();}
            else Redraw();
        }
        internal void ResetView()
        {
            if(turnFrames!=0)Turntable(turnFrames);
            else if(Catalogue)Aim(-.66f,.4f);
            else Aim(source!=null && source.Design!=null && source.Design.Kind=="bracket"?2.52f:.62f,.5f);
        }
        internal void Aim(float angle,float tilt)
        {
            StopPreview();
            crosshair=null;
            yaw=angle;pitch=tilt;zoom=1;Redraw();
        }
        internal void Turntable(int count)
        {
            turnFrames=count;
            Aim(StudyTurntable.Angle(source,0,count),StudyTurntable.Tilt);
        }
        internal void Preview()
        {
            if(Playing){StopPreview();return;}
            if(turnFrames==0 || source==null || IsDisposed)return;
            if(!DesktopButton.SurfaceMotionEnabled)
            {
                Aim(yaw+(float)(Math.PI/2),StudyTurntable.Tilt);
                return;
            }
            Turntable(turnFrames);
            turnIndex=0;
            turn.Restart();StartClock();
            if(PreviewChanged!=null)PreviewChanged();
        }
        private void StartClock()
        {
            if(clock==null)
            {
                clock=new System.Windows.Forms.Timer{Interval=25};
                clock.Tick+=Advance;
            }
            clock.Start();
        }
        internal void StopPreview()
        {
            bool spinning=Playing;
            turn.Stop();
            if(clock!=null)clock.Stop();
            if(separationStart!=0)
            {
                separationStart=0;spread=separationTo;
                if(!Disposing && !IsDisposed)Redraw();
            }
            if(measurementStart!=0){measurementStart=0;measurement=1;Invalidate();}
            if(spinning && PreviewChanged!=null)PreviewChanged();
        }
        private void Advance(object sender,EventArgs e)
        {
            var window=FindForm();
            if(!Visible || window==null || window.WindowState==FormWindowState.Minimized ||
                !DesktopButton.SurfaceMotionEnabled){StopPreview();return;}
            if(measurementStart!=0)
            {
                measurement=SurfaceMotion.Progress(measurementStart,420);
                if(measurement>=1)measurementStart=0;
                Invalidate();
            }
            bool movingParts=separationStart!=0 && job==null;
            if(movingParts)
            {
                float t=SurfaceMotion.Progress(separationStart,510);
                spread=separationFrom+(separationTo-separationFrom)*SurfaceMotion.Pace(t);
                if(t>=1){spread=separationTo;separationStart=0;}
            }
            if(!Playing)
            {
                if(movingParts)Redraw();
                if(measurementStart==0 && separationStart==0)clock.Stop();
                return;
            }
            long ms=turn.ElapsedMilliseconds;
            if(ms>=StudyTurntable.LoopMs){Turntable(turnFrames);return;}
            // Keep one worker. On a heavy mesh skip elapsed poses without
            // cancelling an unfinished render or building a backlog.
            if(job!=null)return;
            int next=turnIndex;
            while(next+1<turnFrames && StudyTurntable.At(next+1,turnFrames)*10<=ms)next++;
            if(next==turnIndex && !movingParts)return;
            turnIndex=next;
            yaw=StudyTurntable.Angle(source,next,turnFrames);
            Redraw();
        }
        internal void ExportProgress(float fraction)
        {
            if(export==fraction)return;
            export=fraction;
            Invalidate(new Rectangle(0,Math.Max(0,Height-BarHeight),Width,BarHeight));
        }
        private int BarHeight {get{return Math.Max(3,4*DeviceDpi/96);}}
        internal void Separate(float amount)
        {
            // The preview may already be rotating. Sample both actions from
            // the existing clock and let the single mesh worker finish.
            if((turnFrames==0 && !Catalogue) || !Visible || !IsHandleCreated || !DesktopButton.SurfaceMotionEnabled)
            {separationStart=0;spread=amount;Redraw();return;}
            separationFrom=spread;separationTo=amount;
            separationStart=Stopwatch.GetTimestamp();StartClock();
        }
        internal void Mark(Vector3? first,Vector3? second,string label)
        {
            a=first;b=second;distance=label;measurement=1;measurementStart=0;
            if(b.HasValue && Visible && IsHandleCreated && DesktopButton.SurfaceMotionEnabled)
            {measurement=0;measurementStart=Stopwatch.GetTimestamp();StartClock();}
            Invalidate();
        }
        internal void SelectParts(int first,int second)
        {highlight=first;other=second;Redraw();}
        protected override void OnResize(EventArgs e){base.OnResize(e);crosshair=null;Redraw();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Redraw();}
        protected override void OnHandleDestroyed(EventArgs e){StopPreview();base.OnHandleDestroyed(e);}
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                PreviewChanged=null;separationStart=measurementStart=0;StopPreview();
                if(clock!=null){clock.Dispose();clock=null;}
                if(job!=null)job.Cancel();
                if(picture!=null){picture.Dispose();picture=null;}
                source=null;frame=null;
            }
            base.Dispose(disposing);
        }
        // One render at a time. Rapid slider and mouse changes replace pending
        // views rather than queuing a task and a pixel buffer per message.
        private void Redraw()
        {
            revision++;
            if(job!=null){job.Cancel();return;}
            RenderLatest();
        }
        private async void RenderLatest()
        {
            if(IsDisposed || !IsHandleCreated || source==null || Width<32 || Height<32)return;
            int stamp=revision;
            int w=Math.Min(1400,Width*3/2),h=Math.Min(820,Height*3/2);
            float factor=Math.Min((float)w/Width,(float)h/Height);
            w=Math.Max(1,(int)(Width*factor));h=Math.Max(1,(int)(Height*factor));
            bool spin=turnFrames!=0;
            if(spin)
            {
                int unit=Math.Max(1,Math.Min(120,Math.Min(w/4,h/3)));
                w=unit*4;h=unit*3;
            }
            var model=source;float angle=yaw,tilt=pitch,magnification=zoom,separation=spread;
            int selected=highlight,second=other;
            var pending=new CancellationTokenSource();job=pending;
            StudyFrame next=null;
            try
            {
                var img=await Task.Run(()=>{
                    pending.Token.ThrowIfCancellationRequested();
                    next=new StudyFrame(w,h);
                    next.Render(model,angle,tilt,magnification,separation,selected,second,spin,pending.Token);
                    pending.Token.ThrowIfCancellationRequested();
                    return next.Image();
                },pending.Token);
                if(stamp!=revision || IsDisposed)img.Dispose();
                else
                {
                    if(picture!=null)picture.Dispose();
                    picture=img;frame=next;drawn=stamp;Invalidate();
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex)
            {
                if(!IsDisposed && stamp==revision)
                {
                    StopPreview();
                    if(picture!=null){picture.Dispose();picture=null;}
                    frame=null;AccessibleDescription="Preview unavailable. "+ex.GetType().Name;Invalidate();
                }
            }
            finally
            {
                job=null;pending.Dispose();
                if(!IsDisposed && stamp!=revision)RenderLatest();
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            if(picture==null)
            {
                TextRenderer.DrawText(g,source==null?(Catalogue?"No matching model":"Select a design"):"Rendering…",Font,ClientRectangle,Paper.Note,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);return;
            }
            g.InterpolationMode=InterpolationMode.HighQualityBilinear;
            var bounds=ClientRectangle;
            if(turnFrames!=0)
            {
                int unit=Math.Min(Width/4,Height/3);
                bounds=new Rectangle((Width-unit*4)/2,(Height-unit*3)/2,unit*4,unit*3);
            }
            g.DrawImage(picture,bounds);
            if(export>=0)
            {
                using(var pen=new SolidBrush(SystemInformation.HighContrast?SystemColors.Window:Paper.Edge))
                    g.FillRectangle(pen,0,Height-BarHeight,Width,BarHeight);
                using(var pen=new SolidBrush(PersonalDesk.Accent))
                    g.FillRectangle(pen,0,Height-BarHeight,(int)(export*Width),BarHeight);
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(a.HasValue && frame!=null)
            {
                var first=Marker(a.Value);
                using(var pen=new Pen(Color.FromArgb(100,235,230),2.3f))
                using(var border=new Pen(Color.FromArgb(175,0,0,0),5))
                {
                    if(b.HasValue)
                    {
                        var second=Marker(b.Value);
                        float u=SurfaceMotion.Ease(SurfaceMotion.Unit(measurement/.65));
                        var end=new PointF(first.X+(second.X-first.X)*u,first.Y+(second.Y-first.Y)*u);
                        g.DrawLine(border,first,end);pen.DashStyle=DashStyle.Dash;g.DrawLine(pen,first,end);
                        Dot(g,second,PersonalDesk.Accent);
                        DrawDistance(g,first,second);
                    }
                    Dot(g,first,pen.Color);
                }
            }
            if(Focused && Pick!=null)
            {
                var point=Target;
                int r=9*DeviceDpi/96;
                using(var outline=new Pen(Color.Black,4))
                using(var line=new Pen(Color.White,1.5f))
                foreach(var pen in new[]{outline,line})
                {
                    g.DrawLine(pen,point.X-r,point.Y,point.X+r,point.Y);
                    g.DrawLine(pen,point.X,point.Y-r,point.X,point.Y+r);
                }
            }
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-2,-2));
        }
        private void DrawDistance(Graphics g,PointF first,PointF second)
        {
            if(string.IsNullOrEmpty(distance) || measurement<=.3f)return;
            float pop=SurfaceMotion.Settle(SurfaceMotion.Unit((measurement-.3)/.7));
            int pad=Math.Max(4,DeviceDpi/16);
            var size=TextRenderer.MeasureText(g,distance,Font);
            int w=size.Width+2*pad,h=size.Height+pad;
            if(w+2*pad>Width || 2*h+pad>Height)return;
            int x=(int)((first.X+second.X-w)*.5f);
            int y=(int)((first.Y+second.Y)*.5f)+(int)((1-pop)*pad);
            y=y>=h+4*pad?y-h-3*pad:y+3*pad;
            var box=new Rectangle(Math.Min(Width-w-pad,Math.Max(pad,x)),Math.Min(Height-h-pad,Math.Max(pad,y)),w,h);
            using(var shape=Glass.Round(box,pad*2))
            using(var fill=new SolidBrush(Paper.Card))
            using(var rim=new Pen(PersonalDesk.Accent,Math.Max(1f,DeviceDpi/96f)))
            {
                g.FillPath(fill,shape);g.DrawPath(rim,shape);
                TextRenderer.DrawText(g,distance,Font,box,Paper.Ink,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine);
            }
        }
        private void Dot(Graphics g,PointF point,Color colour)
        {
            float r=5*DeviceDpi/96f;
            g.FillEllipse(Brushes.Black,point.X-r-2,point.Y-r-2,2*r+4,2*r+4);
            using(var brush=new SolidBrush(colour))g.FillEllipse(brush,point.X-r,point.Y-r,r*2,r*2);
        }
        private PointF Marker(Vector3 point)
        {
            var p=frame.Projection(point);
            return new PointF(p.X*Width/frame.Width,p.Y*Height/frame.Height);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            StopPreview();Focus();down=last=e.Location;drag=true;moved=false;Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);if(!drag)return;
            if(!moved && Math.Abs(e.X-down.X)+Math.Abs(e.Y-down.Y)<5)return;
            moved=true;Orbit((e.X-last.X)*.009f,(e.Y-last.Y)*.009f);last=e.Location;
        }
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture && Control.MouseButtons!=MouseButtons.None)drag=false;}
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);if(!drag || e.Button!=MouseButtons.Left)return;
            drag=false;Capture=false;
            if(!moved && Pick!=null && ClientRectangle.Contains(e.Location)){crosshair=e.Location;Invalidate();PickTarget();}
        }
        private Point Target {get{return crosshair??new Point(Width/2,Height/2);}}
        private void PickTarget()
        {
            if(Pick==null || spread!=0 || Width==0 || Height==0)return;
            if(!Ready){if(PickHint!=null)PickHint("Wait for the model to finish drawing, then try again.");return;}
            int part;Vector3 pos;
            var point=Target;
            if(frame.Hit(point.X*(float)frame.Width/Width,point.Y*(float)frame.Height/Height,out pos,out part))Pick(pos,part);
            else if(PickHint!=null)PickHint("Move the crosshair onto a visible surface and press Enter.");
        }
        private void Orbit(float dx,float dy)
        { StopPreview();yaw+=dx;pitch=Math.Min(1.57f,Math.Max(-1.57f,pitch+dy));Redraw(); }
        private void Zoom(float by){StopPreview();zoom=Math.Max(.5f,Math.Min(4,zoom*by));Redraw();}
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(!Focused){base.OnMouseWheel(e);return;}
            Zoom(e.Delta>0?1.12f:.89f);var h=e as HandledMouseEventArgs;if(h!=null)h.Handled=true;
        }
        protected override bool IsInputKey(Keys keyData)
        {
            Keys code=keyData & Keys.KeyCode;
            return keyData==Keys.Home || Pick!=null && keyData==Keys.Enter ||
                (keyData==code || MovesTarget(keyData)) && IsArrow(code) || base.IsInputKey(keyData);
        }
        private static bool IsArrow(Keys code)
        {return code==Keys.Left || code==Keys.Right || code==Keys.Up || code==Keys.Down;}
        private bool MovesTarget(Keys data)
        {return Pick!=null && (data & Keys.Shift)!=0 && (data & Keys.Alt)==0;}
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(IsArrow(e.KeyCode) && MovesTarget(e.KeyData))
            {
                var point=Target;
                int step=e.Control?1:Math.Max(1,6*DeviceDpi/96);
                int dx=e.KeyCode==Keys.Left?-step:e.KeyCode==Keys.Right?step:0;
                int dy=e.KeyCode==Keys.Up?-step:e.KeyCode==Keys.Down?step:0;
                crosshair=new Point(Math.Max(0,Math.Min(Width-1,point.X+dx)),Math.Max(0,Math.Min(Height-1,point.Y+dy)));
                Invalidate();e.SuppressKeyPress=true;return;
            }
            if(e.KeyData==Keys.Enter && Pick!=null){PickTarget();e.SuppressKeyPress=true;return;}
            switch(e.KeyCode)
            {
                case Keys.Up:Orbit(0,.13f);break;case Keys.Down:Orbit(0,-.13f);break;
                case Keys.Left:Orbit(-.13f,0);break;case Keys.Right:Orbit(.13f,0);break;
                case Keys.Add:case Keys.Oemplus:Zoom(1.2f);break;case Keys.Subtract:case Keys.OemMinus:Zoom(.83f);break;
                case Keys.Home:ResetView();break;
                default:base.OnKeyDown(e);return;
            }
            e.Handled=true;
        }
    }
}
