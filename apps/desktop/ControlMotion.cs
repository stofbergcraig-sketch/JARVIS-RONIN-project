using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // Short, reversible feedback shared by controls that draw their own
    // labels and icons. Only paint changes. No delayed Click or second action.
    internal sealed class ButtonResponse
    {
        private readonly Control owner;
        private Timer timer;
        private long start;
        private float from;
        private bool held, clicked;
        internal ButtonResponse(Control control)
        {
            owner=control;
            owner.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)Hold(true);};
            owner.MouseUp+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)Hold(false);};
            owner.MouseCaptureChanged+=delegate{if(!owner.Capture)Hold(false);};
            owner.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyData==Keys.Space)Hold(true);};
            owner.KeyUp+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Space)Hold(false);};
            owner.LostFocus+=delegate{Hold(false);};
            owner.Click+=Trigger;
            owner.HandleDestroyed+=delegate{Stop();};
            owner.VisibleChanged+=delegate{if(!owner.Visible)Stop();};
            owner.EnabledChanged+=delegate{if(!owner.Enabled)Stop();};
        }
        private void Trigger(object sender,EventArgs e)
        {
            Animate(false,true);
        }
        private void Hold(bool down)
        {
            if(down!=held)Animate(down,false);
        }
        private int Duration {get{return held?SurfaceMotion.Press:SurfaceMotion.Release;}}
        private void Animate(bool down,bool click)
        {
            if(!owner.IsHandleCreated || !owner.Visible || !owner.Enabled || !DesktopButton.MotionAllowed){Stop();return;}
            from=Travel;
            // A quick tap or PerformClick can land before the first timer tick.
            // Give it a visible impulse. A long hold releases from its current depth.
            clicked=click && from<.6f;
            held=down;
            start=Stopwatch.GetTimestamp();
            if(timer==null)
            {
                timer=new Timer{Interval=15};
                timer.Tick+=delegate{
                    if(!DesktopButton.MotionAllowed)Stop();
                    else if(SurfaceMotion.Progress(start,Duration)>=1)StopTimer();
                    if(!owner.IsDisposed)owner.Invalidate();
                };
            }
            timer.Start();
            owner.Invalidate();
        }
        internal float Travel
        {
            get
            {
                if((timer==null && !held) || !DesktopButton.MotionAllowed)return 0;
                if(timer==null)return 1;
                float t=SurfaceMotion.Progress(start,Duration);
                if(held)return from+(1-from)*SurfaceMotion.Ease(t);
                return clicked ? Press(t) : from*(1-SurfaceMotion.Settle(t));
            }
        }
        internal static float Press(float t)
        {
            // A quick compression followed by a small settling movement.
            return t<.18f ? .6f+.4f*SurfaceMotion.Ease(t/.18f) : 1f-SurfaceMotion.Settle((t-.18f)/.82f);
        }
        private void Stop()
        {
            held=false;
            StopTimer();
        }
        private void StopTimer()
        {
            if(timer!=null){timer.Dispose();timer=null;}
        }
    }

    // A small reversible movement. No idle clock and no retained control
    // when a menu, mood picker or viewer goes away part-way through a hover.
    internal sealed class HoverBlend
    {
        private readonly Control owner;
        private readonly bool slider;
        private Timer clock;
        private long stamp;
        private float start,end;
        private bool inside;
        private float amount;
        internal float Amount {get{return amount==0 || !Enabled?0:amount;} private set{amount=value;}}
        internal HoverBlend(Control owner,bool slider=false)
        {
            this.owner=owner;
            this.slider=slider;
            owner.MouseEnter+=delegate{inside=true;Update();};
            owner.MouseLeave+=delegate{inside=false;Update();};
            owner.MouseCaptureChanged+=delegate{Update();};
            owner.HandleDestroyed+=delegate{Reset();};
            owner.VisibleChanged+=delegate{if(!owner.Visible)Reset();};
            owner.EnabledChanged+=delegate{if(!owner.Enabled)Reset();};
        }
        private void Reset()
        {
            if(clock!=null){clock.Dispose();clock=null;}
            inside=false;Amount=end=0;
        }
        private bool Enabled {get{return slider?DesktopButton.SurfaceMotionEnabled:DesktopButton.MotionAllowed;}}
        private void Update()
        {
            if(!owner.Visible||!owner.Enabled||!owner.IsHandleCreated||owner.IsDisposed)return;
            float next=owner.Capture?1f:inside?.68f:0;
            if(next==end)return;
            start=Amount;end=next;stamp=Stopwatch.GetTimestamp();
            if(!Enabled){Reset();owner.Invalidate();return;}
            if(clock==null)
            {
                clock=new Timer{Interval=15};
                clock.Tick+=delegate{
                    if(!Enabled){Reset();owner.Invalidate();return;}
                    float t=SurfaceMotion.Progress(stamp,end==1?SurfaceMotion.Press:SurfaceMotion.Hover);
                    Amount=start+(end-start)*SurfaceMotion.Ease(t);
                    if(t>=1){Amount=end;clock.Dispose();clock=null;}
                    owner.Invalidate();
                };
            }
            clock.Start();
        }
    }

    internal sealed class MoodButton : Button
    {
        private readonly HoverBlend glow;
        private readonly ButtonResponse press;
        internal MoodButton(){DoubleBuffered=true;Cursor=Cursors.Hand;glow=new HoverBlend(this);press=new ButtonResponse(this);}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float depth=press.Travel, light=Math.Max(glow.Amount,depth);
            if(light<=0 || !Enabled || SystemInformation.HighContrast || Width<14 || Height<14)return;
            int margin=2+(int)Math.Round((1-light)*2+depth*3);
            using(var path=Glass.Round(Rectangle.Inflate(ClientRectangle,-margin,-margin),10))
            using(var pen=new Pen(Color.FromArgb((int)(220*light),Paper.Title),Math.Max(1,DeviceDpi/96f+depth)))
            {
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                e.Graphics.DrawPath(pen,path);
            }
        }
    }

    // Like the Material Web switch, separate thumb travel from the width of
    // the pressed handle. A reversal starts at the current visual position.
    internal sealed partial class HermesCheckBox
    {
        private Timer slide;
        private float from, position;
        private bool down, over;
        private long started;

        private bool CanSlide
        {
            get { return !ReturnFace && DesktopButton.MotionAllowed && Enabled && Visible && IsHandleCreated; }
        }

        internal bool SwitchFace { get; set; }
        internal float SwitchPosition { get { return slide == null ? (Checked ? 1f : 0f) : position; } }

        protected override void OnCheckedChanged(EventArgs e)
        {
            if(CanSlide)
            {
                from = slide == null ? (Checked ? 0f : 1f) : position;
                position = from;
                started = Stopwatch.GetTimestamp();
                if(slide==null)
                {
                    slide=new Timer { Interval=15 };
                    slide.Tick += AdvanceSlide;
                }
                slide.Start();
            }
            else FinishSlide();
            base.OnCheckedChanged(e);
            if (!IsDisposed) Invalidate();
        }

        private void AdvanceSlide(object sender,EventArgs e)
        {
            if(slide==null) return;
            float t=SurfaceMotion.Progress(started,SurfaceMotion.Control);
            if(t>=1 || !CanSlide) FinishSlide();
            else
            {
                float ease=SurfaceMotion.Settle(t);
                position=from+((Checked ? 1f : 0f)-from)*ease;
            }
            Invalidate();
        }

        private void FinishSlide()
        {
            if(slide!=null) { slide.Stop(); slide.Dispose(); slide=null; }
        }
        protected override void OnHandleDestroyed(EventArgs e) { FinishSlide(); base.OnHandleDestroyed(e); }
        protected override void OnEnabledChanged(EventArgs e) { if(!Enabled) {FinishSlide();down=over=false;} base.OnEnabledChanged(e); }
        protected override void OnVisibleChanged(EventArgs e) { if(!Visible) {FinishSlide();down=over=false;} base.OnVisibleChanged(e); }
        protected override void OnMouseEnter(EventArgs e) {over=true; Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e) {over=false; Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e) {down=e.Button==MouseButtons.Left; Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseCaptureChanged(EventArgs e) {if(!Capture) down=false; Invalidate();base.OnMouseCaptureChanged(e);}
        protected override void OnMouseUp(MouseEventArgs e) {down=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnKeyDown(KeyEventArgs e) {if(e.KeyCode==Keys.Space) down=true;Invalidate();base.OnKeyDown(e);}
        protected override void OnKeyUp(KeyEventArgs e) {down=false;Invalidate();base.OnKeyUp(e);}
        protected override void OnLostFocus(EventArgs e) {down=false;Invalidate();base.OnLostFocus(e);}

        private void DrawSwitch(Graphics g,Rectangle box,int diameter)
        {
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float pos=SwitchPosition;
            int blend=(int)(Math.Max(0,Math.Min(1,pos))*(Enabled ? 255 : 140));
            float inset=Math.Max(.5f,Math.Min(diameter*.22f,Scale(2))-.95f*hover.Amount);
            float stretch=CanSlide ? Scale(3)*Math.Max(response.Travel,Math.Max(0,4*pos*(1-pos))) : 0;
            float start=box.X+inset+pos*(box.Width-diameter-stretch);
            float height=diameter-2*inset;
            using(var track=new GraphicsPath())
            using(var paint=new SolidBrush(Glass.Mix(Paper.Shade(53),Paper.Shade(228),blend)))
            {
                track.AddArc(box.Left,box.Top,diameter,diameter,90,180);
                track.AddArc(box.Right-diameter,box.Top,diameter,diameter,-90,180);
                track.CloseFigure();
                g.FillPath(paint,track);
                if(over && Enabled)
                    using(var edge=new Pen(Color.FromArgb(165,Paper.Ink),Math.Max(1,DeviceDpi/96f))) g.DrawPath(edge,track);
                paint.Color=Glass.Mix(Paper.Note,Paper.Ground,blend);
                using(var thumb=new GraphicsPath())
                {
                    thumb.AddArc(start,box.Y+inset,height,height,90,180);
                    thumb.AddArc(start+stretch,box.Y+inset,height,height,-90,180);
                    thumb.CloseFigure();
                    g.FillPath(paint,thumb);
                }
            }
            g.Restore(state);
        }
    }

    internal sealed partial class DesktopButton
    {
        internal static bool MotionAllowed {get{return HoverMotionEnabled;}}
        private readonly ButtonResponse response;
        private Timer feedbackPulse;
        private long clickTime;
        private Point clickPoint;
        private bool clickRipple;
        private float PressDepth
        {
            get {return response.Travel;}
        }
        private float Lift
        {
            get
            {
                if(!HoverEffectVisible)return 0;
                return runningHover==ButtonHoverEffect.ImpactRipple ?
                    (float)Math.Sin(hoverProgress*Math.PI) : hoverProgress;
            }
        }
        private void Depress(ref Rectangle box)
        {
            float depth=PressDepth;
            if(depth==0)return;
            int dx=(int)Math.Round(Math.Min(DeviceDpi/32f,Math.Max(1f,box.Width*.018f))*depth),
                dy=(int)Math.Round(Math.Max(1f,Math.Min(2,box.Height*.028f))*depth);
            box.Inflate(-dx,-dy);
        }
        // Redraws also happen outside timer ticks (notably while local models
        // are loading). Calculate the light from elapsed time on every paint.
        internal float ClickGlow
        {
            get
            {
                if (feedbackPulse==null || !MotionAllowed || !Visible || !Enabled) return 0;
                float t=SurfaceMotion.Progress(clickTime,clickRipple ? 340 : SurfaceMotion.Release);
                return clickRipple ? 1-t : 1-SurfaceMotion.Ease(t);
            }
        }
        protected override void OnClick(EventArgs e)
        {
            if(MotionAllowed && IsHandleCreated && Visible && Enabled)
            {
                var mouse = e as MouseEventArgs;
                clickPoint = mouse == null || !ClientRectangle.Contains(mouse.Location)
                    ? new Point(Width / 2, Height / 2) : mouse.Location;
                clickRipple = hoverEffect == ButtonHoverEffect.ImpactRipple;
                if (clickRipple) ResetHover();
                clickTime=Stopwatch.GetTimestamp();
                if(feedbackPulse==null)
                {
                    feedbackPulse=new Timer{Interval=15};
                    feedbackPulse.Tick+=delegate {
                        if(ClickGlow<=0) StopFeedback();
                        Invalidate();
                    };
                }
                feedbackPulse.Start();
                Invalidate();
            }
            base.OnClick(e);
        }
        private void StopFeedback()
        {
            if(feedbackPulse!=null){feedbackPulse.Dispose();feedbackPulse=null;}
        }
        private void DrawClick(Graphics g, GraphicsPath shape, HermesTheme.Palette palette, bool bright, float scale)
        {
            if(ClickGlow<=0 || !Enabled || !MotionAllowed) return;
            if (clickRipple)
            {
                var state = g.Save();
                g.SetClip(shape,CombineMode.Intersect);
                var point = MediaTransport ?
                    new PointF((clickPoint.X - Width/2f)*scale,(clickPoint.Y - Height/2f)*scale) : (PointF)clickPoint;
                PaintRipple(g,shape.GetBounds(),point,palette,bright,1f-ClickGlow);
                g.Restore(state);
            }
            var accent = bright ? Color.White : palette.Accent;
            using(var fill=new SolidBrush(Color.FromArgb((int)(ClickGlow*55),accent)))
            using(var edge=new Pen(Color.FromArgb((int)(ClickGlow*205),accent),Math.Max(1,DeviceDpi/62f)))
            {
                g.FillPath(fill,shape);
                g.DrawPath(edge,shape);
            }
        }
    }
}
