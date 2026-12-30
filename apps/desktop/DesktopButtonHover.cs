using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal enum ButtonHoverEffect
    {
        LiquidFill,
        ImpactRipple,
        Off,
        Sweep,
        Shutter,
        Underline
    }

    internal sealed partial class DesktopButton
    {
        internal static readonly string[] HoverNames={"Liquid Fill","Impact Ripple","Off","Light Sweep","Iris","Underline"};
        private static ButtonHoverEffect hoverEffect;
        private static bool reducedHoverMotion;
        [ThreadStatic] private static Timer hoverClock;
        [ThreadStatic] private static List<DesktopButton> activeHover;

        private ButtonHoverEffect runningHover = ButtonHoverEffect.Off;
        private Point hoverOrigin;
        private long hoverStarted;
        private int hoverDuration;
        private float hoverProgress, hoverStart, hoverEnd;

        internal static void SetHoverAppearance(ButtonHoverEffect effect, bool reduceMotion)
        {
            if (effect == hoverEffect && reduceMotion == reducedHoverMotion) return;
            hoverEffect = effect;
            reducedHoverMotion = reduceMotion;
            if (activeHover == null) return;
            hoverClock.Stop();
            foreach (var button in activeHover)
            {
                button.runningHover = ButtonHoverEffect.Off;
                button.hoverProgress = 0f;
                button.Invalidate();
            }
            activeHover.Clear();
        }

        // Off controls the button effect. The application-wide motion preference
        // also governs sheets, the composer and sliders when hover is disabled.
        internal static bool SurfaceMotionEnabled
        {
            get { return !reducedHoverMotion && SurfaceMotion.Allowed; }
        }

        private static bool HoverMotionEnabled
        {
            get
            {
                return hoverEffect != ButtonHoverEffect.Off && SurfaceMotionEnabled;
            }
        }

        private bool HoverEffectVisible
        {
            get
            {
                return Enabled && !pressed && runningHover == hoverEffect &&
                    hoverProgress > 0f && HoverMotionEnabled;
            }
        }

        private void StartHover()
        {
            if (!Enabled || !HoverMotionEnabled) return;
            hoverOrigin = PointToClient(Cursor.Position);
            if (hoverEffect != runningHover || hoverEffect == ButtonHoverEffect.ImpactRipple)
                hoverProgress = 0f;
            runningHover = hoverEffect;
            AnimateHover(1f, hoverEffect == ButtonHoverEffect.LiquidFill ? 310 : 240);
        }

        private void LeaveHover()
        {
            if (runningHover != ButtonHoverEffect.Off && runningHover != ButtonHoverEffect.ImpactRipple && hoverProgress > 0f && HoverMotionEnabled)
                AnimateHover(0f, 125);
            else
                ResetHover();
        }

        private void AnimateHover(float target, int duration)
        {
            hoverStart = hoverProgress;
            hoverEnd = target;
            hoverDuration = duration;
            hoverStarted = Stopwatch.GetTimestamp();
            if (activeHover == null)
            {
                activeHover = new List<DesktopButton>();
                hoverClock = new Timer { Interval = 16 };
                hoverClock.Tick += AdvanceHovers;
            }
            if (!activeHover.Contains(this)) activeHover.Add(this);
            hoverClock.Start();
        }

        private static void AdvanceHovers(object sender, EventArgs args)
        {
            long now = Stopwatch.GetTimestamp();
            bool motion = HoverMotionEnabled;
            for (int i = activeHover.Count - 1; i >= 0; i--)
            {
                var button = activeHover[i];
                if (!button.AdvanceHover(now, motion)) activeHover.RemoveAt(i);
            }
            if (activeHover.Count == 0) hoverClock.Stop();
        }

        private bool AdvanceHover(long now, bool motion)
        {
            var window = FindForm();
            if (!motion || !Visible || !Enabled || Disposing ||
                (window != null && window.WindowState == FormWindowState.Minimized))
            {
                runningHover = ButtonHoverEffect.Off;
                hoverProgress = 0f;
                if (Visible) Invalidate();
                return false;
            }
            float elapsed = (now - hoverStarted) * 1000f / Stopwatch.Frequency;
            float fraction = Math.Min(1f, elapsed / hoverDuration);
            // Keep the wave in view for the full gesture. Cubic ease-out
            // pushed it beyond the label in the first handful of frames.
            float eased = runningHover == ButtonHoverEffect.ImpactRipple ? fraction :
                SurfaceMotion.Ease(fraction);
            hoverProgress = hoverStart + (hoverEnd - hoverStart) * eased;
            if (fraction >= 1f && (runningHover == ButtonHoverEffect.ImpactRipple || hoverEnd == 0f))
            {
                runningHover = ButtonHoverEffect.Off;
                hoverProgress = 0f;
            }
            Invalidate();
            return fraction < 1f;
        }

        private void ResetHover()
        {
            runningHover = ButtonHoverEffect.Off;
            hoverProgress = 0f;
            if (activeHover != null && activeHover.Remove(this) && activeHover.Count == 0)
                hoverClock.Stop();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible)
            {
                highlighted = false;
                pressed = false;
                StopFeedback();
                ResetHover();
            }
            base.OnVisibleChanged(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled) { highlighted=pressed=false; ResetHover(); StopFeedback(); }
            base.OnEnabledChanged(e);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            highlighted=pressed=false;
            ResetHover();
            StopFeedback();
            base.OnHandleDestroyed(e);
        }

        private void PaintHover(Graphics graphics, GraphicsPath face, RectangleF bounds, PointF origin,
            HermesTheme.Palette palette, bool brightButton)
        {
            var clip = graphics.Save();
            graphics.SetClip(face, CombineMode.Intersect);
            if (runningHover == ButtonHoverEffect.LiquidFill)
            {
                PaintLiquid(graphics, bounds, palette, brightButton);
                PaintLift(graphics, face, bounds, palette, brightButton);
            }
            else if (runningHover == ButtonHoverEffect.ImpactRipple)
                PaintRipple(graphics, bounds, origin, palette, brightButton, hoverProgress);
            else
            {
                // Native, interruptible variations on the sweep, shutter and
                // centre underline interactions in Ian Lunn's Hover gallery.
                float t=Math.Max(0,Math.Min(1,hoverProgress));
                Color light=brightButton ? Color.White : palette.Light;
                float thickness=Math.Max(1,DeviceDpi/72f);
                if(runningHover==ButtonHoverEffect.Sweep)
                {
                    float w=Math.Max(1,bounds.Width*.56f);
                    var band=new RectangleF(bounds.Left-w+(bounds.Width+w)*t,bounds.Top,w,bounds.Height);
                    using(var glow=new LinearGradientBrush(band,light,light,22f))
                    {
                        glow.InterpolationColors=new ColorBlend{
                            Colors=new[]{Color.FromArgb(0,light),Color.FromArgb(78,light),Color.FromArgb(0,light)},
                            Positions=new[]{0f,.5f,1f}};
                        graphics.FillRectangle(glow,band);
                    }
                    using(var line=new Pen(Color.FromArgb((int)(105*t),light),thickness)) graphics.DrawPath(line,face);
                }
                else if(runningHover==ButtonHoverEffect.Shutter)
                {
                    float radius=t*(float)Math.Sqrt(bounds.Width*bounds.Width+bounds.Height*bounds.Height)*.52f;
                    float x=bounds.Left+bounds.Width*.5f,y=bounds.Top+bounds.Height*.5f;
                    using(var fill=new SolidBrush(Color.FromArgb(47,light)))
                    using(var border=new Pen(Color.FromArgb(102,light),thickness))
                    {
                        graphics.FillEllipse(fill,x-radius,y-radius,2*radius,2*radius);
                        graphics.DrawEllipse(border,x-radius,y-radius,2*radius,2*radius);
                    }
                }
                else if(runningHover==ButtonHoverEffect.Underline)
                {
                    float x=bounds.Left+bounds.Width*.5f, y=bounds.Bottom-thickness*1.85f;
                    float dx=bounds.Width*.32f*t;
                    using(var line=new Pen(Color.FromArgb((int)(234*t),light),thickness*1.45f))
                    {
                        line.StartCap=line.EndCap=LineCap.Round;
                        graphics.DrawLine(line,x-dx,y,x+dx,y);
                    }
                }
            }
            graphics.Restore(clip);
        }

        // Native interpretation of chase2k25's isometric sign-up button on
        // FreeFrontend. Keep the hit target fixed and light the raised edge.
        private void PaintLift(Graphics graphics, GraphicsPath face, RectangleF bounds, HermesTheme.Palette palette, bool bright)
        {
            float height = Math.Min(4f * DeviceDpi / 96f, bounds.Height*.14f);
            Color hot = bright ? Color.White : palette.Glint;
            using (var lighting = new LinearGradientBrush(bounds, Color.FromArgb((int)(96*hoverProgress), hot),
                Color.FromArgb((int)(104*hoverProgress), Color.Black),90f))
            using (var bevel = new Pen(lighting, height*1.8f))
                graphics.DrawPath(bevel,face);

            float span = Math.Min(bounds.Width*.7f, bounds.Height*1.9f);
            float x = bounds.Left - span + (bounds.Width+2*span)*(1f-(float)Math.Sqrt(1-hoverProgress));
            var streak = new RectangleF(x-span*.5f, bounds.Top-1, span, bounds.Height+2);
            using (var beam = new LinearGradientBrush(streak, Color.Transparent, Color.Transparent, 18f))
            {
                beam.InterpolationColors = new ColorBlend {
                    Colors = new[] { Color.FromArgb(0,hot), Color.FromArgb(120,hot), Color.FromArgb(0,hot) },
                    Positions = new[] { 0f,.5f,1f }
                };
                graphics.SetClip(streak,CombineMode.Intersect);
                using(var rim=new Pen(beam,height*1.4f)) graphics.DrawPath(rim,face);
            }
        }

        private void PaintLiquid(Graphics graphics, RectangleF bounds, HermesTheme.Palette palette, bool brightButton)
        {
            float amplitude = Math.Min(bounds.Height * .13f, DeviceDpi * 4f / 96f);
            float top = bounds.Bottom + amplitude - hoverProgress * (bounds.Height + 2f * amplitude);
            float left = bounds.Left - 1f, right = bounds.Right + 1f;
            Color colour = brightButton ? palette.Glint : palette.Accent;
            using (var liquid = new GraphicsPath())
            using (var body = new LinearGradientBrush(bounds, Color.FromArgb(42, colour), Color.FromArgb(17, colour), 90f))
            using (var crest = new Pen(Color.FromArgb(75, colour), 1f))
            {
                var start = new PointF(left, top);
                var bend1 = new PointF(left + bounds.Width * .29f, top - amplitude);
                var bend2 = new PointF(left + bounds.Width * .73f, top + amplitude);
                var end = new PointF(right, top);
                liquid.AddBezier(start, bend1, bend2, end);
                liquid.AddLine(end, new PointF(right, bounds.Bottom + 3f));
                liquid.AddLine(right, bounds.Bottom + 3f, left, bounds.Bottom + 3f);
                liquid.CloseFigure();
                graphics.FillPath(body, liquid);
                graphics.DrawBezier(crest, start, bend1, bend2, end);
            }
        }

        private void PaintRipple(Graphics graphics, RectangleF bounds, PointF origin,
            HermesTheme.Palette palette, bool brightButton, float progress)
        {
            float x = Math.Max(bounds.Left, Math.Min(bounds.Right, origin.X));
            float y = Math.Max(bounds.Top, Math.Min(bounds.Bottom, origin.Y));
            float farX = Math.Max(x - bounds.Left, bounds.Right - x);
            float farY = Math.Max(y - bounds.Top, bounds.Bottom - y);
            float reach = (float)Math.Sqrt(farX * farX + farY * farY);
            float radius = 2f + reach * progress;
            float scale = Math.Max(1f, Math.Min(2.5f, bounds.Height / 32f));
            int alpha = (int)(185f * (1f - progress * progress));
            Color colour = brightButton ? Color.White : palette.Light;
            using (var veil = new SolidBrush(Color.FromArgb(alpha / 4, colour)))
            using (var glow = new Pen(Color.FromArgb(alpha / 3, colour), 5f * scale))
            using (var ring = new Pen(Color.FromArgb(alpha, colour), 1.4f * scale))
            {
                graphics.FillEllipse(veil, x - radius, y - radius, 2f * radius, 2f * radius);
                graphics.DrawEllipse(glow, x - radius, y - radius, 2f * radius, 2f * radius);
                graphics.DrawEllipse(ring, x - radius, y - radius, 2f * radius, 2f * radius);
            }
        }
    }
}
