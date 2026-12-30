using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed class OrbVolumeSlider : Control
    {
        private int value;
        private bool dragging,hover;
        private long transition,levelChanged;
        private float amount,origin,display,previous;
        private readonly Timer settle=new Timer{Interval=15};
        internal event Action<int> Adjusted;
        internal event Action Committed;
        internal bool IsDragging { get { return dragging; } }

        internal int Level
        {
            get { return value; }
            set
            {
                int next = Math.Max(0, Math.Min(100, value));
                if (this.value == next) return;
                // Only ease the presentation. Commit and accessible values
                // must change exactly once and immediately, even on repeated keys.
                bool animate=!dragging && Enabled && Visible && IsHandleCreated &&
                    Math.Abs(next-display)>=2 && DesktopButton.SurfaceMotionEnabled;
                previous=display;
                this.value=next;
                if(animate)
                {
                    levelChanged=System.Diagnostics.Stopwatch.GetTimestamp();
                    settle.Start();
                }
                else {display=next;levelChanged=0;}
                Invalidate();
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            }
        }

        internal OrbVolumeSlider()
        {
            settle.Tick+=AdvanceThumb;
            Name = "OrbVolume";
            AccessibleName = RoninIdentity.Spoken + " volume";
            AccessibleRole = AccessibleRole.Slider;
            Cursor = Cursors.Hand;
            TabStop = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                ControlStyles.OptimizedDoubleBuffer, true);
        }

        private void AdjustThumb()
        {
            origin=amount;
            transition=System.Diagnostics.Stopwatch.GetTimestamp();
            AdvanceThumb(null,EventArgs.Empty);
        }

        private void AdvanceThumb(object sender,EventArgs args)
        {
            if(IsDisposed || Disposing)return;
            bool move=Visible && Enabled && DesktopButton.SurfaceMotionEnabled;
            float t=move && transition!=0 ?
                SurfaceMotion.Progress(transition,dragging ? SurfaceMotion.Press : SurfaceMotion.Control) : 1;
            float desired=move?(dragging?1:hover?.46f:0):0;
            amount=Math.Max(0,origin+(desired-origin)*(dragging?SurfaceMotion.Ease(t):SurfaceMotion.Settle(t)));
            float u=move && !dragging && levelChanged!=0?SurfaceMotion.Progress(levelChanged,130):1;
            display=u>=1 ? value : previous+(value-previous)*SurfaceMotion.Ease(u);
            if(u>=1)levelChanged=0;
            if(t>=1 && u>=1)settle.Stop();else settle.Start();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)settle.Dispose();
            base.Dispose(disposing);
        }

        private bool WithMarks { get { return Name == "OrbVolume" && !(Parent is MainWindow) && Width >= 132 * DeviceDpi / 96 && !SystemInformation.HighContrast; } }
        private int Inset { get { return WithMarks ? 27 * DeviceDpi / 96 : Math.Max(7, Height / 2); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float start = Inset, span = Math.Max(1, Width - 2 * Inset);
            float y = Height / 2f, x = start + span * display / 100;
            float radius = Math.Max(3, Height * (.149f + amount*.072f));
            bool contrast = SystemInformation.HighContrast;
            Color fill = !Enabled ? (contrast ? SystemColors.GrayText : Paper.Note) :
                (contrast ? SystemColors.Highlight : Paper.Shade(209));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var rail = new Pen(contrast ? SystemColors.GrayText : Paper.Shade(62), Math.Max(2,DeviceDpi/61f)))
            using (var active = new Pen(fill, rail.Width))
            using (var knob = new SolidBrush(fill))
            {
                rail.StartCap = rail.EndCap = active.StartCap = active.EndCap = LineCap.Round;
                e.Graphics.DrawLine(rail, start, y, start + span, y);
                if (display > 0) e.Graphics.DrawLine(active, start, y, x, y);
                if(!contrast && Enabled && amount>.01f)
                {
                    float halo=Math.Min(Height*.47f,radius+Height*.16f);
                    knob.Color=Color.FromArgb((int)(65*amount),Paper.Title);
                    e.Graphics.FillEllipse(knob,x-halo,y-halo,halo*2,halo*2);
                    knob.Color=Glass.Mix(fill,Paper.Ink,(int)Math.Min(255,amount*245));
                }
                if (Enabled) e.Graphics.FillEllipse(knob, x - radius, y - radius, radius * 2, radius * 2);
            }
            if (WithMarks)
            {
                var g = e.Graphics;
                float scale = DeviceDpi / 96f;
                using (var mark = new Pen(Enabled ? Paper.Note : Paper.Shade(130),1.35f*scale)
                    { StartCap=LineCap.Round, EndCap=LineCap.Round })
                {
                    float r=3.1f*scale, offset=10*scale;
                    g.DrawLine(mark,offset-r,y,offset+r,y);
                    g.DrawLine(mark,Width-offset-r,y,Width-offset+r,y);
                    g.DrawLine(mark,Width-offset,y-r,Width-offset,y+r);
                }
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;AdjustThumb();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;AdjustThumb();}
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if(!Visible && !IsDisposed && !Disposing)
            {
                hover=false;settle.Stop();transition=levelChanged=0;amount=0;display=value;
            }
        }

        private void Pick(int next)
        {
            int before = Level;
            Level = next;
            if (before != Level && Adjusted != null) Adjusted(Level);
        }

        private void PickPoint(int x) { Pick((int)Math.Round((x - Inset) * 100d / Math.Max(1, Width - 2 * Inset))); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            // The marks are small volume steps, not the track's 0 and 100 endpoints.
            if (WithMarks && (e.X < 18*DeviceDpi/96 || e.X >= Width-18*DeviceDpi/96))
            {
                Pick(Level + (e.X < Width/2 ? -5 : 5));
                if (Committed != null) Committed();
                return;
            }
            dragging = Capture = true;
            AdjustThumb();
            PickPoint(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging && Capture) PickPoint(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging && e.Button == MouseButtons.Left) { PickPoint(e.X); Capture = false; }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture || !dragging) return;
            dragging = false;
            AdjustThumb();
            if (Committed != null) Committed();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left: case Keys.Right: case Keys.Down: case Keys.Up:
                case Keys.Home: case Keys.End: return true;
                default: return base.IsInputKey(keyData);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Down: Pick(Level - 5); break;
                case Keys.Right: case Keys.Up: Pick(Level + 5); break;
                case Keys.Home: Pick(0); break;
                case Keys.End: Pick(100); break;
                default: return;
            }
            e.Handled = true;
            if (Committed != null) Committed();
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new SliderAccess(this); }

        private sealed class SliderAccess : ControlAccessibleObject
        {
            private readonly OrbVolumeSlider slider;
            internal SliderAccess(OrbVolumeSlider slider) : base(slider) { this.slider = slider; }
            public override string Value
            {
                get { return slider.Level + "%"; }
                set
                {
                    int level;
                    if (!int.TryParse(value == null ? null : value.TrimEnd('%'), out level)) return;
                    slider.Pick(level);
                    if (slider.Committed != null) slider.Committed();
                }
            }
        }
    }
}
