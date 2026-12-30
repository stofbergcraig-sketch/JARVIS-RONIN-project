using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal enum DraftAction { Dictate, Stop, Cancel, Send, Releasing }

    // Keep one accessible status, including when space or motion preferences
    // rule out the meter. Only the level indicator repaints while recording.
    internal sealed class DraftFeedback : Label
    {
        private readonly byte[] levels=new byte[16];
        private long lastSample;
        internal bool Recording {get;set;}
        internal DraftFeedback()
        {
            DoubleBuffered=true;
            AccessibleDescription="Dictation stays on this PC. Review the draft before sending.";
        }
        internal void ReserveMeter(int width)
        {
            if(lastSample!=0 && (!Recording || width==0))
            {
                Array.Clear(levels,0,levels.Length);
                lastSample=0;
            }
            if(Padding.Left!=width)Padding=new Padding(width,0,0,0);
        }
        internal void AddLevel(int level)
        {
            if(!Recording || Padding.Left<=0 || !Visible || !IsHandleCreated ||
                (lastSample!=0 && SurfaceMotion.Progress(lastSample,40)<1))return;
            lastSample=Stopwatch.GetTimestamp();
            Array.Copy(levels,1,levels,0,levels.Length-1);
            levels[levels.Length-1]=(byte)Math.Min(100,Math.Max(0,level));
            Invalidate(new Rectangle(0,0,Padding.Left,Height));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(!Recording || Padding.Left<12 || SystemInformation.HighContrast ||
                !DesktopButton.SurfaceMotionEnabled)return;
            var g=e.Graphics;
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float pitch=Padding.Left/(levels.Length+3f);
            using(var pen=new Pen(Paper.Note,Math.Max(1,pitch*.52f)){StartCap=LineCap.Round,EndCap=LineCap.Round})
            for(int i=0;i<levels.Length;i++)
            {
                float x=(i+1)*pitch;
                float half=.35f+Math.Min(Height*.37f,Font.Height*.53f)*(float)Math.Sqrt(levels[i]/100f);
                pen.Color=Paper.Shade(94+i*9);
                g.DrawLine(pen,x,Height*.5f-half,x,Height*.5f+half);
            }
            g.Restore(state);
        }
    }

    // The object stays in the tab order throughout. Its action, help text and
    // accessibility name change synchronously. Only the illustration eases.
    internal sealed class ComposerButton : Button
    {
        private readonly Timer tick=new Timer{Interval=16};
        private readonly ButtonResponse response;
        private readonly HoverBlend lift;
        private float fraction,from,to;
        private long changed;
        private bool pressed,hot,initial=true,ignoreClick,spaceHeld,staleSpace;
        private DraftAction buttonAction;
        internal DraftAction Action {get {return buttonAction;}}
        internal Func<int> Level;
        internal Action<int> Meter;

        internal ComposerButton()
        {
            Name="Send";
            response=new ButtonResponse(this);
            lift=new HoverBlend(this);
            // The host already paints the field. A transparent ButtonBase can
            // paint its native caption beneath the microphone after a DPI move.
            SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer,true);
            BackColor=SystemInformation.HighContrast?SystemColors.Control:Paper.Control;
            ForeColor=SystemInformation.HighContrast?SystemColors.ControlText:Paper.Ink;
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            TabIndex=1;
            Cursor=Cursors.Hand;
            SetAction(DraftAction.Dictate);
            tick.Tick+=delegate {
                float t=SurfaceMotion.Progress(changed,SurfaceMotion.Control);
                if(!DesktopButton.SurfaceMotionEnabled)t=1;
                fraction=from+(to-from)*SurfaceMotion.Ease(t);
                if(Action==DraftAction.Stop && Meter!=null && Level!=null && DesktopButton.SurfaceMotionEnabled)
                    Meter(Level());
                if(t>=1 && (!Taking || !DesktopButton.SurfaceMotionEnabled || !Visible))tick.Stop();
                Invalidate();
            };
        }
        private bool Taking {get{return Action==DraftAction.Stop || Action==DraftAction.Cancel;}}

        internal void SetAction(DraftAction next)
        {
            if(!initial && next==Action)return;
            // A key or pointer can stay down while IME, dictation or a
            // draft edit changes this same button to a different action.
            if(spaceHeld)staleSpace=true;
            if(pressed)ignoreClick=true;
            buttonAction=next;
            string label=next==DraftAction.Send?"Send":next==DraftAction.Stop?"Stop recording":
                next==DraftAction.Cancel?"Cancel transcription":next==DraftAction.Releasing?"Finishing dictation":"Dictate message";
            AccessibleName=label;
            AccessibleDescription=next==DraftAction.Send?"Send your edited message. Enter.":
                next==DraftAction.Stop?"Stop and transcribe into your draft. Escape discards the recording.":
                next==DraftAction.Cancel?"Discard this take. Your typed draft is safe.":
                next==DraftAction.Releasing?"Waiting for the previous take to close. You can still type.":
                "Record a draft with local Whisper. Review it before sending. F8 starts a live conversation.";
            Text=next==DraftAction.Send?"Send":next==DraftAction.Stop?"Stop":next==DraftAction.Cancel?"Cancel":next==DraftAction.Releasing?"Wait":"Dictate";
            from=fraction;
            to=next==DraftAction.Send?1:0;
            changed=Stopwatch.GetTimestamp();
            if(!initial && Visible && IsHandleCreated && DesktopButton.SurfaceMotionEnabled)tick.Start();
            else {fraction=to;tick.Stop();}
            initial=false;
            if(IsHandleCreated)AccessibilityNotifyClients(AccessibleEvents.NameChange,-1);
            Invalidate();
        }

        // A second press in a double click mustn't send the transcript that
        // just arrived, or open a microphone where Send used to be.
        private long clicked;
        private DraftAction downAction;
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Left)
            {
                pressed=true;
                downAction=Action;
                ignoreClick=clicked!=0 && SurfaceMotion.Progress(clicked,SystemInformation.DoubleClickTime)<1;
                Invalidate();
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            pressed=ignoreClick=false;Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if(!Capture && pressed){pressed=false;Invalidate();}
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(e.KeyData==Keys.Space && !spaceHeld)
            {
                spaceHeld=true;
                staleSpace=false;
                Invalidate();
            }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if(e.KeyCode!=Keys.Space){base.OnKeyUp(e);return;}
            // Let ButtonBase release its native pressed state. Filter the
            // resulting click if the meaning changed after key-down.
            try{base.OnKeyUp(e);}
            finally{spaceHeld=staleSpace=false;Invalidate();}
        }
        protected override void OnLostFocus(EventArgs e)
        {
            spaceHeld=staleSpace=false;
            base.OnLostFocus(e);
            Invalidate();
        }
        protected override void OnClick(EventArgs e)
        {
            if(staleSpace)return;
            if(e is MouseEventArgs)
            {
                if(ignoreClick || downAction!=Action)return;
                clicked=Stopwatch.GetTimestamp();
            }
            base.OnClick(e);
        }
        protected override void OnMouseEnter(EventArgs e){hot=true; Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hot=false; Invalidate();base.OnMouseLeave(e);}
        protected override void OnVisibleChanged(EventArgs e)
        {
            if(!Visible){tick.Stop();fraction=to;pressed=hot=ignoreClick=spaceHeld=staleSpace=false;}
            base.OnVisibleChanged(e);
        }
        protected override void Dispose(bool disposing){if(disposing)tick.Dispose();base.Dispose(disposing);}

        protected override void OnPaint(PaintEventArgs e)
        {
            if(SystemInformation.HighContrast || Width<16 || Height<16){base.OnPaint(e);return;}
            var g=e.Graphics;
            var saved=g.Save();
            try
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.Clear(Paper.Control);
                float r=Math.Min(Width,Height)*.445f;
                float k=r/17f;
                g.TranslateTransform(Width*.5f,Height*.5f);
                g.ScaleTransform(k,k);
                bool motion=DesktopButton.SurfaceMotionEnabled;
                float size=1+.06f*lift.Amount-.14f*response.Travel;
                g.ScaleTransform(size,size);
                using(var fill=new SolidBrush(Paper.Shade(!Enabled?91:hot?255:234)))
                    g.FillEllipse(fill,-17,-17,34,34);
                using(var pen=new Pen(Paper.Shade(21),1.55f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
                {
                    if(Action==DraftAction.Releasing)
                    {
                        using(var ink=new SolidBrush(pen.Color))
                            for(int x=-5;x<=5;x+=5)g.FillEllipse(ink,x-1.5f,-1.5f,3,3);
                    }
                    else if(Taking)
                    {
                        if(Action==DraftAction.Stop)
                        {
                            int level=Level==null?0:Level();
                            using(var ink=new SolidBrush(pen.Color))g.FillRectangle(ink,-4,-4,8,8);
                            float radius=motion?10f+Math.Min(4,level*.04f):10f;
                            g.DrawEllipse(pen,-radius,-radius,radius*2,radius*2);
                        }
                        else
                        {
                            float angle=motion?SurfaceMotion.Progress(changed,45000)*18000:0;
                            g.DrawArc(pen,-11,-11,22,22,angle,238);
                            g.DrawLine(pen,-3,-3,3,3);
                            g.DrawLine(pen,-3,3,3,-3);
                        }
                    }
                    else
                    {
                        float t=fraction;
                        // The shared stalk rises while the capsule opens into a chevron.
                        g.DrawLine(pen,0,7-2*t,0,4-10*t);
                        if(t<1)
                        {
                            pen.Color=Color.FromArgb((int)(255*(1-t)),Paper.Shade(21));
                            using(var mic=Glass.Round(new Rectangle(-3,-8,6,10),6))g.DrawPath(pen,mic);
                            g.DrawArc(pen,-6,-7,12,12,0,180);
                            g.DrawLine(pen,-2,8,2,8);
                        }
                        if(t>0)
                        {
                            pen.Color=Color.FromArgb((int)(255*t),Paper.Shade(21));
                            float x=3+2*t;
                            g.DrawLines(pen,new[]{new PointF(-x,-1),new PointF(0,-6),new PointF(x,-1)});
                        }
                    }
                }
                if(Focused && ShowFocusCues)
                    using(var edge=new Pen(Color.White,1.5f))g.DrawEllipse(edge,-17.5f,-17.5f,35,35);
            }
            finally{g.Restore(saved);}
        }
    }
}
