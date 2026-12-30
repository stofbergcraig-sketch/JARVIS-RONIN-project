using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    // Normalised curves shared by controls, the orb and CAD. Audio, input
    // and model clocks remain independent. Scene equivalents live in view.js.
    internal static class SurfaceMotion
    {
        internal const int Press = 82, Release = 175, Hover = 160, Control = 210, Panel = 265, Message = 245;
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint flags);

        internal static bool Allowed
        {
            get
            {
                int enabled;
                return !SystemInformation.HighContrast && SystemInformation.IsMenuAnimationEnabled &&
                    SystemParametersInfoW(0x1042, 0, out enabled, 0) && enabled != 0;
            }
        }

        internal static float Progress(long start, int ms)
        {
            return Unit((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency/ms);
        }

        internal static float Unit(double t) { return (float)Math.Max(0,Math.Min(1,t)); }
        internal static float Smooth(double value)
        {
            float t=Unit(value);
            return t*t*(3-2*t);
        }

        // Zero velocity and acceleration at both endpoints for heavy parts.
        internal static float Pace(double value)
        {
            double t=Math.Max(0,Math.Min(1,value));
            return (float)(t*t*t*(10+t*(6*t-15)));
        }

        internal static float Ease(float value)
        {
            float u=1f-Unit(value);
            return 1f-u*u*u;
        }

        internal static float Settle(float value)
        {
            if(value<=0)return 0;
            float u=1f-Unit(value);
            return 1f-u*u*(1.8f*u-.8f);
        }
    }

    internal static class Paper
    {
        internal static Color Shade(int v) { return Color.FromArgb(v,v,v); }
        internal static Color Ground { get { return SystemInformation.HighContrast ? SystemColors.Window : Color.Black; } }
        internal static Color Card { get { return SystemInformation.HighContrast ? SystemColors.Window : Shade(13); } }
        internal static Color Control { get { return SystemInformation.HighContrast ? SystemColors.Window : Shade(18); } }
        internal static Color Ink { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Shade(240); } }
        internal static Color Note { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Shade(169); } }
        internal static Color Edge { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Shade(37); } }
        internal static Color Title { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Glass.Mix(HermesTheme.Current.Accent,HermesTheme.Current.Light,105); } }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int SetWindowTheme(IntPtr handle, string theme, string classes);

        // Apply the same optional dark scroll treatment to existing HWNDs,
        // including replacement handles after a monitor change.
        internal static void NativeDetail(Control control)
        {
            control.HandleCreated += delegate { ApplyNativeDetail(control.Handle); };
        }

        internal static void ApplyNativeDetail(IntPtr handle)
        {
            if (!SystemInformation.HighContrast) SetWindowTheme(handle, "DarkMode_Explorer", null);
        }

        // Explicit child fonts do not follow the Form's automatic DPI scaling
        // on Framework. Keep the original heading ratio on either display.
        internal static Label SettingsHeading(Form owner, Label label)
        {
            return DialogLabel(owner,label,SystemInformation.HighContrast ? 1.3f : 1.14f,FontStyle.Bold);
        }

        internal static Label DialogLabel(Form owner, Label label, float ratio, FontStyle style)
        {
            Font heading=null;
            EventHandler update=delegate {
                var prior=heading;
                heading=new Font(owner.Font.FontFamily,owner.Font.Size*ratio,style,owner.Font.Unit);
                label.Font=heading;
                if(prior!=null)prior.Dispose();
            };
            owner.FontChanged+=update;
            label.Disposed+=delegate {
                owner.FontChanged-=update;
                if(heading!=null)heading.Dispose();
                heading=null;
            };
            update(null,EventArgs.Empty);
            return label;
        }

        // Measured advances, never insert whitespace into copyable or accessible names.
        internal static void Heading(Graphics g, string text, Font font, Rectangle box, Color colour, float tracking, bool centred)
        {
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            var letters = new int[text.Length];
            int total=0;
            for(int i=0;i<text.Length;i++)
            {
                int w=TextRenderer.MeasureText(g,text[i].ToString(),font,Size.Empty,flags).Width;
                letters[i]=w;
                total+=w;
            }
            if(total>box.Width || text.Length<2)
            {
                TextRenderer.DrawText(g,text,font,box,colour,flags|TextFormatFlags.EndEllipsis|
                    (centred ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
                return;
            }
            float space=Math.Min(tracking,(box.Width-total)/(float)(text.Length-1));
            float x=box.X+(centred ? (box.Width-total-space*(text.Length-1))*.5f : 0);
            for(int i=0;i<letters.Length;i++)
            {
                var pos=new Rectangle((int)Math.Round(x),box.Y,letters[i]+2,box.Height);
                TextRenderer.DrawText(g,text[i].ToString(),font,pos,colour,flags);
                x+=letters[i]+space;
            }
        }
    }

    // A single keyboard-focusable button across the header. The hit target
    // includes the label as well as the plus/minus. Expose expansion to MSAA.
    internal class SectionButton : Button
    {
        private bool over;
        private readonly ButtonResponse response;
        private readonly HoverBlend lift;
        internal float Reveal;
        internal string KeyHint;
        internal bool Expanded { get; private set; }

        internal SectionButton()
        {
            response=new ButtonResponse(this);
            lift=new HoverBlend(this);
            FlatStyle=FlatStyle.Flat;
            FlatAppearance.BorderSize=0;
            ForeColor=Paper.Note;
            BackColor=Paper.Card;
            UseVisualStyleBackColor=false;
            UseMnemonic=false;
            Cursor=Cursors.Hand;
            TabStop=true;
            Margin=Padding.Empty;
            DoubleBuffered=true;
            ResizeRedraw=true;
        }

        internal void ShowState(bool expanded)
        {
            Expanded=expanded;
            AccessibleDescription=expanded ? "Expanded. Press to collapse." : "Collapsed. Press to expand.";
            if(IsHandleCreated)AccessibilityNotifyClients(AccessibleEvents.StateChange,-1);
            Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Expansion(this); }
        private sealed class Expansion : ControlAccessibleObject
        {
            private readonly SectionButton header;
            internal Expansion(SectionButton owner) : base(owner) { header=owner; }
            public override AccessibleStates State
            {
                get { return base.State | (header.Expanded ? AccessibleStates.Expanded : AccessibleStates.Collapsed); }
            }
            public override void DoDefaultAction() { header.PerformClick(); }
            public override AccessibleRole Role {get {return AccessibleRole.PushButton;}}
            public override string DefaultAction { get { return header.Expanded ? "Collapse" : "Expand"; } }
        }

        protected override void OnMouseEnter(EventArgs e) { over=true;Invalidate();base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over=false;Invalidate();base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Width<4||Height<4)return;
            var g=e.Graphics;
            g.Clear(Paper.Card);
            float depth=response.Travel;
            float side=Math.Min(Height*.62f,Width*.16f);
            float x=Width-side*.5f-2,y=Height*.5f;
            Color ink=over||Focused ? Paper.Ink : Paper.Note;
            if(!SystemInformation.HighContrast && (over||Focused))ink=Paper.Title;
            var label=new Rectangle(2,0,Math.Max(1,(int)(x-side*.7f-4)),Height);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            string title=Text;
            // The shortcut is part of this same focus and click target. On a
            // tight rail leave it inline so the heading can reduce tracking.
            if(!SystemInformation.HighContrast && !String.IsNullOrEmpty(KeyHint) &&
                title.EndsWith(" · "+KeyHint,StringComparison.Ordinal))
            {
                string name=title.Substring(0,title.Length-KeyHint.Length-3);
                const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
                int h=Font.Height, pad=Math.Max(3,h/3);
                int keyWidth=TextRenderer.MeasureText(g,KeyHint,Font,Size.Empty,flags).Width+2*pad;
                int nameWidth=TextRenderer.MeasureText(g,name.ToUpperInvariant(),Font,Size.Empty,flags).Width;
                if(label.Width>=nameWidth+name.Length*h*.105f+keyWidth+pad*3 && Height>=h+pad)
                {
                    var key=new Rectangle(label.Right-keyWidth-pad,(Height-h-pad)/2,keyWidth,h+pad);
                    using(var outline=Glass.Round(key,Math.Max(6,h/2)))
                    using(var fill=new SolidBrush(Paper.Shade(over?30:21)))
                    using(var stroke=new Pen(Paper.Shade(over?87:54),Math.Max(1f,h*.048f)))
                    {
                        g.FillPath(fill,outline);
                        g.DrawPath(stroke,outline);
                    }
                    TextRenderer.DrawText(g,KeyHint,Font,key,ink,flags|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
                    label.Width=key.Left-pad-label.X;
                    title=name;
                }
            }
            Paper.Heading(g,title.ToUpperInvariant(),Font,label,ink,Font.Height*.105f,false);
            side*=1f+.065f*lift.Amount-.14f*depth;
            y+=side*(.042f*depth-.046f*lift.Amount);
            if(depth>.02f)
                using(var flash=new SolidBrush(Color.FromArgb((int)(depth*53),Paper.Title)))
                    g.FillEllipse(flash,x-side/2,y-side/2,side,side);
            using(var pen=new Pen(SystemInformation.HighContrast ? ink : Paper.Shade(over?98:54),Math.Max(1f,side*.033f)))
            {
                g.DrawEllipse(pen,x-side/2,y-side/2,side,side);
                float radius=side*.185f;
                pen.Color=ink;
                pen.Width=Math.Max(1.5f,side*.045f);
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLine(pen,x-radius,y,x+radius,y);
                if(Reveal<.97f)g.DrawLine(pen,x,y-radius*(1-Reveal),x,y+radius*(1-Reveal));
            }
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-1,-1),Paper.Ink,Paper.Card);
        }
    }

    internal sealed class SectionCaption : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            Paper.Heading(e.Graphics, Text.ToUpperInvariant(), Font, ClientRectangle, Paper.Note, Font.Height*.105f,false);
        }
    }

    internal sealed class RailCard : Panel
    {
        internal readonly SectionButton Header;
        internal readonly Panel Content;
        internal int ContentHeight;
        private int HeadHeight, Inset, collapsedWidth, collapsedHeight, fullWidth;
        internal int CaptionWidth { get { return collapsedWidth; } }
        internal int CollapsedWidth { get; set; }

        // The rail aligns the buttons to the widest caption, including the
        // shortcut badge. Only measure the text on a type or DPI change.
        internal void Metrics(Font title,int height,int padding)
        {
            if(Header.Font==title && HeadHeight==height && Inset==padding)return;
            Header.Font=title;
            HeadHeight=height;
            Inset=padding;
            int h=title.Height;
            collapsedHeight=Math.Min(height,Math.Max(h+14,(int)Math.Round(height*.78f)));
            string text=Header.Text.ToUpperInvariant();
            string hint=Header.KeyHint;
            if(!String.IsNullOrEmpty(hint) && text.EndsWith(" · "+hint.ToUpperInvariant(),StringComparison.Ordinal))
                text=text.Substring(0,text.Length-hint.Length-3);
            const TextFormatFlags flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding;
            int label=0;
            // Measure against a device context, as in Heading. On Framework
            // the context-free overload still pads every single character.
            using(var graphics=Header.CreateGraphics())
            {
                foreach(char ch in text)label+=TextRenderer.MeasureText(graphics,ch.ToString(),title,Size.Empty,flags).Width;
                label+=(int)Math.Ceiling((text.Length-1)*h*.105f);
                if(!String.IsNullOrEmpty(hint))
                    label+=TextRenderer.MeasureText(graphics,hint,title,Size.Empty,flags).Width+5*Math.Max(3,h/3);
            }
            collapsedWidth=2*padding+label+collapsedHeight+4;
            PerformLayout();
        }

        private int CurrentHead {get{return collapsedHeight+(int)Math.Round(Header.Reveal*(HeadHeight-collapsedHeight));}}
        internal void Place(int y,int width,bool alignRight)
        {
            float t=SurfaceMotion.Smooth(Header.Reveal*2.6);
            int startWidth=Math.Min(width,CollapsedWidth);
            int w=startWidth+(int)Math.Round((width-startWidth)*t);
            // Never reflow child controls while the card's mask is opening.
            // A collapsed card must still track the actual rail width on resize.
            bool reflow=fullWidth!=width && w==Width;
            fullWidth=width;
            SetBounds(alignRight?width-w:0,y,w,CurrentHeight);
            if(reflow)PerformLayout();
        }
        private bool available=true;
        internal bool ContentAvailable
        {
            set {available=value;Content.Enabled=Expanded && value;}
        }
        private long start;
        private float from;
        internal bool Moving {get {return start!=0;}}
        internal bool Expanded {get {return Header.Expanded;}}
        internal int CurrentHeight {get{return CurrentHead+(int)Math.Round(Header.Reveal*ContentHeight);}}

        internal RailCard(string id,string caption,bool open,SectionButton button=null)
        {
            Name=id+"Card";
            AccessibleName=caption;
            AccessibleRole=AccessibleRole.Grouping;
            DoubleBuffered=true;
            ResizeRedraw=true;
            Margin=Padding.Empty;
            BackColor=Paper.Card;
            Header=button??new SectionButton{Name=id+"Toggle",AccessibleName=caption,Text=caption};
            Header.TabIndex=0;
            Content=new Panel {Name=id+"Contents",TabIndex=1,BackColor=Paper.Card,Margin=Padding.Empty};
            Controls.Add(Header);
            Controls.Add(Content);
            if(button==null)Header.Click+=delegate {SetOpen(!Expanded,DesktopButton.SurfaceMotionEnabled);};
            SetOpen(open,false);
        }

        internal void SetOpen(bool open,bool animate)
        {
            if(!open && Content.ContainsFocus)Header.Focus();
            Header.ShowState(open);
            // No child can retain focus or fire through a shrinking section.
            Content.Enabled=open && available;
            from=Header.Reveal;
            start=animate && Visible && IsHandleCreated ? Stopwatch.GetTimestamp() : 0;
            if(start==0)Finish();
            else
            {
                Content.Visible=true;
                ((DashboardRail)Parent).Start();
            }
        }

        internal void Finish()
        {
            start=0;
            Header.Reveal=Expanded?1:0;
            Content.Visible=Expanded;
            Header.Invalidate();
            if(Parent!=null)Parent.PerformLayout();
        }

        internal void Step(bool motion)
        {
            if(start==0)return;
            float t=motion ? SurfaceMotion.Progress(start,SurfaceMotion.Panel) : 1;
            if(t>=1)Finish();
            else
            {
                Header.Reveal=from+((Expanded?1:0)-from)*SurfaceMotion.Ease(t);
                Header.Invalidate();
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if(Header==null||Content==null||HeadHeight<1)return;
            int dx=Math.Max(2,Inset-2);
            Header.SetBounds(dx,3,Math.Max(1,Width-dx*2),Math.Max(1,CurrentHead-6));
            Content.SetBounds(Inset,HeadHeight,Math.Max(1,fullWidth-Inset*2),Math.Max(1,ContentHeight-Inset));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(Paper.Ground);
            if(Width<6||Height<6)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int d=Math.Min(CurrentHead*2/3,Inset*2+6);
            using(var path=Glass.Round(new Rectangle(1,1,Width-3,Height-3),Math.Max(2,d)))
            using(var body=new SolidBrush(Paper.Card))
            using(var edge=new Pen(Paper.Edge,Math.Max(1f,DeviceDpi/117f)))
            {
                g.FillPath(body,path);
                g.DrawPath(edge,path);
            }
        }
    }

    internal sealed class DashboardRail : Panel
    {
        private readonly List<RailCard> cards=new List<RailCard>();
        private readonly Timer clock=new Timer { Interval=15 };
        private bool layingOut;
        private readonly bool alignRight;
        internal int Gap;
        internal DashboardRail(string name)
        {
            Name=name;
            alignRight=name=="PlannerRail";
            DoubleBuffered=true;
            BackColor=Paper.Ground;
            AutoScroll=true;
            Paper.NativeDetail(this);
            clock.Tick+=Tick;
        }
        internal void Add(RailCard card)
        {
            card.TabIndex=cards.Count;
            cards.Add(card);
            Controls.Add(card);
        }
        internal void Start() { clock.Start(); }
        private void Tick(object sender,EventArgs args)
        {
            bool moving=false,changed=false;
            SuspendLayout();
            try
            {
                bool motion=DesktopButton.SurfaceMotionEnabled && Visible;
                foreach(var c in cards)
                {
                    if(!c.Moving)continue;
                    int before=c.CurrentHeight;
                    c.Step(motion);
                    changed|=before!=c.CurrentHeight || !c.Moving;
                    moving|=c.Moving;
                }
            }
            finally {ResumeLayout(false);}
            if(changed)PerformLayout();
            if(!moving)clock.Stop();
        }
        internal void Finish()
        {
            clock.Stop();
            foreach(var c in cards)if(c.Moving)c.Finish();
        }
        internal void Metrics(Font title,int height,int space,int padding)
        {
            Gap=space;
            int widest=0;
            foreach(var c in cards)
            {
                c.Metrics(title,height,padding);
                widest=Math.Max(widest,c.CaptionWidth);
            }
            foreach(var c in cards)c.CollapsedWidth=widest;
            PerformLayout();
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            if(cards==null){base.OnLayout(e);return;}
            if(layingOut)return;
            layingOut=true;
            try
            {
                int h=0;
                foreach(var c in cards)h+=c.CurrentHeight+Gap;
                h=Math.Max(0,h-Gap);
                if(AutoScrollMinSize.Height!=h)AutoScrollMinSize=new Size(0,h);
                // Reserve scroll width before the native scrollbar appears. Never
                // grow the horizontal scroll range when the rail becomes shorter.
                int width=Math.Max(1,ClientSize.Width+(VerticalScroll.Visible?SystemInformation.VerticalScrollBarWidth:0)
                    -(h>ClientSize.Height ? SystemInformation.VerticalScrollBarWidth : 0));
                int y=AutoScrollPosition.Y;
                foreach(var c in cards)
                {
                    c.Place(y,width,alignRight);
                    y+=c.CurrentHeight+Gap;
                }
                base.OnLayout(e);
                y=AutoScrollPosition.Y;
                foreach(var c in cards)
                {
                    c.Place(y,ClientSize.Width,alignRight);
                    y+=c.CurrentHeight+Gap;
                }
            }
            finally {layingOut=false;}
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)clock.Dispose();
            base.Dispose(disposing);
        }
    }
}
