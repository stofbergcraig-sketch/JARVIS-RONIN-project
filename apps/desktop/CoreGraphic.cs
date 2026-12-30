using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal enum CoreActivity { Idle, Wake, Acknowledged, Listening, Recording, Thinking, Working, Speaking, Review, Muted }

    internal sealed partial class CoreGraphic : Control
    {
        private readonly Color accent, border;
        private readonly Timer frames;
        private readonly Stopwatch motion = new Stopwatch();
        private static readonly ClassicGeometry CompactClassic = new ClassicGeometry(6, 16, 48);
        private static readonly ClassicGeometry FullClassic = new ClassicGeometry(13, 32, 150);
        private static readonly SphereGeometry CompactGeometry = new SphereGeometry(78);
        private static readonly SphereGeometry FullGeometry = new SphereGeometry(238);
        private readonly PointF[] stars = new PointF[FullGeometry.Nodes.Length];
        private readonly float[] depth = new float[FullGeometry.Nodes.Length];
        private readonly GoldBands goldBands = new GoldBands();
        private Bitmap atmosphere;
        private const double Revolution = Math.PI * 2;
        private const double AttachmentSpeed = .82;
        private CoreActivity activity;
        private bool reduceMotion, freezeOrb;
        private bool stopping;
        private bool held, moving, windowSizing, hovering;
        private bool standalone;
        private PointF pointer;
        private Vector2 pendingSweep;
        private Vector2 tilt, tiltVelocity;
        private PointF glowPoint;
        internal Quaternion Orientation { get; private set; }
        private float hoverLight, press, sizeProgress = 1, entryScale = 1;
        private double angle;
        private long resumeAfter;
        private double speed = .30, spin, lastTick, flash, smoothedStep;
        private float signalStrength, visibleSignal, musicPulse, mediaMotion;
        internal bool MinimalPlayback { get; set; }
        private readonly OrbitAttachment primary = new OrbitAttachment(1, .55);
        private readonly OrbitAttachment comparison = new OrbitAttachment(2, .55 + Math.PI);
        private readonly OrbitAttachment[] satellites;
        private readonly AttachmentFrame[] tileFrames = new AttachmentFrame[4];
        private readonly int[] tileOrder = new int[4];
        internal event Action<int> ExtraRemoveRequested;
        internal int AttachmentCount
        {
            get { int total=0; foreach(var a in satellites) if(a.Thumbnail!=null) total++; return total; }
        }
        internal void SetFileThumbnail(int index,Image image) { SetOrbitThumbnail(satellites[index],image); }
        private OrbitAttachment hoveredAttachment, pressedAttachment, keyboardAttachment;
        private bool acceptingDrop, removePressed, pointerPresent;
        private Point clientPointer;
        internal event Action ActivationRequested;
        internal event Action AttachmentRemoveRequested;
        internal event Action ComparisonRemoveRequested;
        internal bool HasAttachment { get { return AttachmentCount!=0; } }
        internal bool HasPrimaryAttachment { get { return primary.Thumbnail != null; } }
        internal bool HasComparisonAttachment { get { return comparison.Thumbnail != null; } }

        internal CoreGraphic(Color accent, Color border)
        {
            satellites=new[]{primary,comparison,new OrbitAttachment(3,.55+Math.PI*.5),new OrbitAttachment(4,.55+Math.PI*1.5)};
            this.accent = accent;
            Orientation = Quaternion.Identity;
            this.border = border;
            Dock = DockStyle.Fill;
            TabStop = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            frames = new Timer { Interval = 40 };
            frames.Tick += (_, __) => AdvanceMotion();
        }

        internal void SetActivity(CoreActivity next, bool reduce, bool freeze = false)
        {
            if (activity == next && reduceMotion == reduce && freezeOrb == freeze)
                return;
            bool acknowledged = next == CoreActivity.Acknowledged && activity != next;
            activity = next;
            if (next != CoreActivity.Speaking || reduce || freeze) playback = -1;
            reduceMotion = reduce;
            if (reduce) {celebration.Reset(); EndIntro();}
            freezeOrb = freeze;
            if (freezeOrb) { spin = flash = 0; pendingSweep = Vector2.Zero; }
            if (acknowledged && CanRotateOrb()) flash = 1;
            UpdateAnimation();
            Invalidate();
        }

        internal void SetPointerState(bool pressed, bool dragging)
        {
            if (held == pressed && moving == dragging) return;
            held = pressed;
            moving = dragging;
            if (moving) ForgetPointer();
            UpdateAnimation();
            Invalidate();
        }

        internal void SetWindowSizing(bool active)
        {
            if (windowSizing == active) return;
            windowSizing = active;
            UpdateAnimation();
            Invalidate();
        }

        internal void SetAttachmentThumbnail(Image thumbnail)
        {
            SetOrbitThumbnail(primary, thumbnail);
        }

        internal void SetComparisonThumbnail(Image thumbnail)
        {
            SetOrbitThumbnail(comparison, thumbnail);
        }

        private void SetOrbitThumbnail(OrbitAttachment attachment, Image thumbnail)
        {
            if (ReferenceEquals(attachment.Thumbnail, thumbnail)) return;
            bool fresh = attachment.Thumbnail == null;
            if (attachment.Thumbnail != null) attachment.Thumbnail.Dispose();
            attachment.Thumbnail = thumbnail;
            if (fresh && thumbnail != null)
            {
                double origin=.55;
                foreach(var item in satellites)if(item!=attachment && item.Thumbnail!=null){origin=item.Angle;break;}
                int count=AttachmentCount, index=0;
                foreach(var item in satellites)if(item.Thumbnail!=null)
                    item.Angle=(origin+Revolution*index++/count)%Revolution;
                attachment.Speed = AttachmentSpeed;
            }
            if (thumbnail == null)
            {
                if (keyboardAttachment == attachment) keyboardAttachment = null;
                if (pressedAttachment == attachment)
                {
                    pressedAttachment = null;
                    removePressed = false;
                }
            }
            UpdateAttachmentHover();
            UpdateAnimation();
            Invalidate();
        }

        internal void SetDropTarget(bool active)
        {
            if (acceptingDrop == active) return;
            acceptingDrop = active;
            Invalidate();
        }

        internal float Diameter
        {
            get
            {
                float available = Math.Min(ClientSize.Width, ClientSize.Height);
                return standalone ? available * .88f : Math.Min(available * .94f, 432f * DeviceDpi / 96f);
            }
        }

        private void ForgetPointer()
        {
            hovering = pointerPresent = false;
            hoverLight = 0;
            hoveredAttachment = null;
            pendingSweep = Vector2.Zero;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            // Coordinates from the previous layout must not tug on the new one.
            ForgetPointer();
        }

        internal void SetStandalone(bool value)
        {
            if (standalone == value) return;
            standalone = value;
            ForgetPointer();
            Invalidate();
        }

        internal void TransitionFrom(float diameter)
        {
            if (!CanRotateOrb() || diameter < 8 || Diameter < 8) return;
            entryScale = Math.Max(.58f, Math.Min(1.18f, diameter / Diameter));
            sizeProgress = 0;
            UpdateAnimation();
            lastTick = motion.Elapsed.TotalSeconds;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (moving) return;
            if (!pointerPresent || !hovering) glowPoint = e.Location;
            pointerPresent = true;
            clientPointer = e.Location;
            bool attachmentChanged = UpdateAttachmentHover();
            bool rotate = CanRotateOrb();
            float radius = Math.Max(1, Diameter / 2);
            PointF previous = pointer;
            pointer = new PointF((e.X - ClientSize.Width / 2f) / radius, (e.Y - ClientSize.Height / 2f) / radius);
            bool inside = pointer.X * pointer.X + pointer.Y * pointer.Y <= 1;
            if ((inside || GoldenOrbit) && hovering && !held && !moving && !acceptingDrop && hoveredAttachment == null && pressedAttachment == null && rotate)
            {
                var travel = new Vector2(pointer.X - previous.X, pointer.Y - previous.Y);
                if (!inside && travel.LengthSquared() > 0)
                {
                    // A coalesced mouse message can jump from the centre to
                    // outside the orb. Only transfer motion up to the rim.
                    var origin = new Vector2(previous.X, previous.Y);
                    float length = travel.Length();
                    var direction = travel / length;
                    float along = Vector2.Dot(origin, direction);
                    float distance = (float)Math.Sqrt(Math.Max(0, along * along + 1 - origin.LengthSquared())) - along;
                    travel = direction * Math.Min(length, Math.Max(0, distance));
                }
                pendingSweep += travel;
                // A fast pass should ease out without queuing seconds of rotation.
                if (pendingSweep.LengthSquared() > 1) pendingSweep = Vector2.Normalize(pendingSweep);
            }
            if (!inside && hovering) ReleaseSweep();
            hovering = inside;
            if (!rotate) { glowPoint = e.Location; hoverLight = inside ? 1 : 0; Invalidate(); }
            else if (attachmentChanged) Invalidate();
            SetFrameInterval();
        }

        private void ReleaseSweep()
        {
            if (!GoldenOrbit || pendingSweep == Vector2.Zero) return;
            // A flick can cross the orb between paints. Transfer that last
            // unsampled travel once, without a discontinuity in the tilt.
            if (CanRotateOrb() && !held && !moving && !acceptingDrop &&
                hoveredAttachment == null && pressedAttachment == null)
            {
                tiltVelocity += pendingSweep * 10;
                if (tiltVelocity.LengthSquared() > 16) tiltVelocity = Vector2.Normalize(tiltVelocity) * 4;
            }
            pendingSweep = Vector2.Zero;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            ReleaseSweep();
            hovering = false;
            pointerPresent = false;
            bool attachmentChanged = UpdateAttachmentHover();
            if (!CanRotateOrb()) { hoverLight = 0; Invalidate(); }
            else if (attachmentChanged) Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                var attachment = FindAttachment(e.Location, false);
                if (attachment != null)
                {
                    bool remove = IsHighlighted(attachment) && GetOrbitFrame(attachment).RemoveBounds.Contains(e.Location);
                    Focus();
                    pressedAttachment = attachment;
                    removePressed = remove;
                    if (!remove && AttachmentCount>1)
                        keyboardAttachment = attachment;
                    Invalidate();
                    return;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && pressedAttachment != null)
            {
                var attachment = pressedAttachment;
                pressedAttachment = null;
                bool remove = removePressed;
                removePressed = false;
                if (remove && attachment.Thumbnail != null && GetOrbitFrame(attachment).RemoveBounds.Contains(e.Location))
                    RequestRemoval(attachment);
                return;
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) { pressedAttachment = null; removePressed = false; }
            base.OnMouseCaptureChanged(e);
        }

        internal void RemoveAttachment()
        {
            var selected=keyboardAttachment ?? hoveredAttachment;
            if (selected==null) foreach(var item in satellites)if(item.Thumbnail!=null){selected=item;break;}
            if(selected!=null) RequestRemoval(selected);
        }

        internal void RemovePrimaryAttachment() { RequestRemoval(primary); }

        internal void RemoveComparisonAttachment() { RequestRemoval(comparison); }

        private void RequestRemoval(OrbitAttachment attachment)
        {
            if (attachment.Thumbnail == null) return;
            if(attachment.Number>2)
            {
                var extra=ExtraRemoveRequested;
                if(extra!=null)extra(attachment.Number-1);
                return;
            }
            var removed = attachment == primary ? AttachmentRemoveRequested : ComparisonRemoveRequested;
            if (removed != null) removed();
        }

        internal bool SelectAttachment(int number)
        {
            if (number<1 || number>satellites.Length || satellites[number-1].Thumbnail==null) return false;
            keyboardAttachment = satellites[number-1];
            Invalidate();
            return true;
        }

        internal void Spin(int direction)
        {
            if (!CanRotateOrb()) return;
            spin = Math.Max(-4.5, Math.Min(4.5, spin + Math.Sign(direction) * 2.8));
            UpdateAnimation();
            Invalidate();
        }

        internal void ActivateOrb()
        {
            if (ActivationRequested == null || !Enabled || !Visible) return;
            if (CanRotateOrb()) flash = 1;
            UpdateAnimation();
            Invalidate();
            ActivationRequested();
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new OrbAccessibleObject(this);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return (ActivationRequested != null && (key == Keys.Enter || key == Keys.Space)) ||
                (HasAttachment && key == Keys.Delete) ||
                base.IsInputKey(keyData);
        }

        private sealed class OrbAccessibleObject : ControlAccessibleObject
        {
            private readonly CoreGraphic owner;

            internal OrbAccessibleObject(CoreGraphic owner) : base(owner) { this.owner = owner; }

            public override string Description
            {
                get
                {
                    if(!owner.Booting)return base.Description;
                    int step=Math.Min(owner.diagnostics.Length-1,(int)owner.intro.Elapsed.TotalSeconds);
                    return base.Description+"  "+owner.diagnostics[step];
                }
            }

            public override string DefaultAction { get { return owner.ActivationRequested == null ? base.DefaultAction : "Talk"; } }

            public override void DoDefaultAction() { owner.ActivateOrb(); }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            keyboardAttachment = null;
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                ForgetPointer();
                ReleaseAtmosphere();
                ReleaseStage();
                goldBands.Dispose();
            }
            UpdateAnimation();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateAnimation();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (!stopping && frames != null)
                frames.Stop();
            motion.Stop();
            base.OnHandleDestroyed(e);
        }

        private bool CanAnimate()
        {
            return IsHandleCreated && Visible && !windowSizing && !reduceMotion && !SystemInformation.HighContrast &&
                SystemInformation.IsMenuAnimationEnabled;
        }

        private bool CanRotateOrb()
        {
            return !freezeOrb && CanAnimate();
        }

        private void UpdateAnimation()
        {
            if (frames == null || stopping)
                return;
            if (CanAnimate() && (!freezeOrb || Booting || Celebrating || Picking || HasAttachment || musicPulse > .01f))
            {
                SetFrameInterval();
                if (!frames.Enabled)
                {
                    motion.Restart();
                    lastTick = smoothedStep = 0;
                    resumeAfter = 0;
                    frames.Start();
                }
            }
            else
            {
                frames.Stop();
                motion.Reset();
                lastTick = 0;
                spin = flash = 0;
                musicPulse = 0;
                mediaMotion = 0;
                pendingSweep = Vector2.Zero;
                sizeProgress = 1;
                hoverLight = press = 0;
                visibleSignal = signalStrength;
            }
        }

        private void SetFrameInterval()
        {
            bool lively = Booting || Celebrating || Picking || hovering || hoverLight > .02f || pendingSweep.LengthSquared() > .00001f || sizeProgress < 1 ||
                held || moving || press > .001f || flash > .01 || Math.Abs(spin) > .04 || musicPulse > .01f ||
                (activity != CoreActivity.Idle && activity != CoreActivity.Wake && activity != CoreActivity.Muted);
            // Keep a steady cadence through voice and hover transitions. A 16 ms
            // request can miss every other Windows clock tick on this machine.
            // A spring still has momentum after the pointer has left.
            lively |= tiltVelocity.LengthSquared() > .0001f || ripple > .01f;
            int interval = GoldenOrbit
                ? (lively || HasAttachment ? 15 : activity == CoreActivity.Muted ? 40 : 29)
                : lively ? 15 : HasAttachment ? 24 : 40;
            if (frames.Interval == interval) return;
            // A slow idle tick belongs to the previous state. Don't apply it to
            // the first pointer sample or the start of a spoken reply.
            if (interval < frames.Interval && frames.Enabled)
            {
                lastTick = motion.Elapsed.TotalSeconds;
                smoothedStep = Math.Min(smoothedStep, interval * .001);
            }
            frames.Interval = interval;
        }

        private void AdvanceMotion()
        {
            if (Stopwatch.GetTimestamp() < resumeAfter) return;
            double now = motion.Elapsed.TotalSeconds;
            double elapsed = Math.Max(0, now - lastTick);
            lastTick = now;
            AdvanceFrame(elapsed);
        }

        internal void AdvanceFrame(double elapsed)
        {
            // Spread ordinary timer jitter across frames. Drop time lost to a
            // blocked UI thread instead of jumping ahead when painting resumes.
            double delta = Math.Min(.12, elapsed);
            if (GoldenOrbit)
            {
                double step = Math.Min(frames.Interval >= 40 ? .055 : .040, delta);
                // A long block (e.g. cold model start) is not a new frame
                // cadence. Limit its effect while still adapting to real load.
                if (elapsed > .080)
                    step = Math.Min(step, 1.25 * Math.Max(smoothedStep, frames.Interval * .001));
                smoothedStep = smoothedStep == 0 ? step : smoothedStep + (step - smoothedStep) * .4;
                delta = smoothedStep;
            }
            if (pickClock.ElapsedMilliseconds >= 1300) pickClock.Reset();
            if (celebration.Elapsed.TotalSeconds >= CelebrationDuration) celebration.Reset();
            AdvanceLiving(delta);
            double targetSpeed = moving ? .82 : held ? .14 : activity == CoreActivity.Speaking ? 1.06 :
                activity == CoreActivity.Listening || activity == CoreActivity.Recording ? .54 :
                activity == CoreActivity.Working || activity == CoreActivity.Thinking ? .42 :
                activity == CoreActivity.Muted ? .15 : .30;
            double easing = 1 - Math.Exp(-delta * 9);
            // Integrate both velocity curves across the frame, including the
            // portion before easing. Wheel momentum decays independently.
            double spinDecay = Math.Exp(-delta * 4.6);
            double travel = targetSpeed * delta + (speed - targetSpeed) * easing / 9
                + spin * (1 - spinDecay) / 4.6;
            speed += (targetSpeed - speed) * easing;
            visibleSignal += (signalStrength - visibleSignal) * (float)easing;
            if (!freezeOrb) angle = (angle + travel + Revolution) % Revolution;
            spin *= spinDecay;
            if (HasAttachment)
            {
                foreach(var item in satellites) MoveAttachment(item,delta);
                UpdateAttachmentHover();
            }
            flash = Math.Max(0, flash - delta * 2.4);
            musicPulse = Math.Max(0, musicPulse - (float)delta * 2.8f);
            bool quiet = activity == CoreActivity.Idle || activity == CoreActivity.Wake || activity == CoreActivity.Muted;
            float target = MinimalPlayback && quiet && !freezeOrb && !moving && !held ? 1f : 0f;
            mediaMotion += (target-mediaMotion)*(float)(1-Math.Exp(-delta*6));
            float follow = (float)(1 - Math.Exp(-delta * 18));
            if (GoldenOrbit)
            {
                if (!freezeOrb && !reduceMotion) FollowPointer(delta);
            }
            else if (pendingSweep.LengthSquared() > .000001f)
            {
                var step = pendingSweep * follow;
                float distance = step.Length();
                float limit = (float)delta * 3.5f;
                if (distance > limit)
                {
                    step *= limit / distance;
                    distance = limit;
                }
                pendingSweep -= step;
                if (distance > 0)
                {
                    var axis = new Vector3(-step.Y / distance, step.X / distance, 0);
                    var turn = Quaternion.CreateFromAxisAngle(axis, distance * 1.45f);
                    Orientation = Quaternion.Normalize(Quaternion.Concatenate(Orientation, turn));
                }
            }
            if (pointerPresent)
            {
                float blend = (float)(1 - Math.Exp(-delta * 80));
                glowPoint.X += (clientPointer.X - glowPoint.X) * blend;
                glowPoint.Y += (clientPointer.Y - glowPoint.Y) * blend;
            }
            hoverLight += ((hovering && hoveredAttachment == null && !moving ? 1 : 0) - hoverLight) * follow;
            press += ((held && !moving && !freezeOrb && !reduceMotion ? 1 : 0) - press) * (float)(1 - Math.Exp(-delta * 26));
            if (press < .001f) press = 0;
            sizeProgress = Math.Min(1, sizeProgress + (float)delta / .18f);
            if (freezeOrb && !HasAttachment && musicPulse <= .01f) UpdateAnimation();
            else SetFrameInterval();
            Invalidate();
        }

        private void FollowPointer(double delta)
        {
            // Absolute, radius-relative input. A quick pass carries momentum,
            // while a stationary pointer settles to a stable viewing angle.
            var sweep = pendingSweep;
            pendingSweep = Vector2.Zero;
            bool tracking = hovering && !held && !moving && !acceptingDrop &&
                hoveredAttachment == null && pressedAttachment == null;
            var target = tracking ? new Vector2(pointer.X, pointer.Y) * .66f : Vector2.Zero;
            // Let the mouse roll the surface directly, then hand control
            // back to gravity. No residual torque from a drag or file hover.
            if (tracking && sweep != Vector2.Zero)
            {
                tiltVelocity += sweep * 6.1f;
                if (tiltVelocity.LengthSquared() > 6.5f * 6.5f)
                    tiltVelocity = Vector2.Normalize(tiltVelocity) * 6.5f;
            }
            if (tilt == target && tiltVelocity == Vector2.Zero) return;

            // Exact damped spring solution for this frame's target. The same
            // gesture should feel alike on slow and fast display refresh rates.
            float decay = tracking ? 16f : 5f;
            float frequency = tracking ? 14f : 3.2f;
            float envelope = (float)Math.Exp(-decay * delta);
            float c = envelope * (float)Math.Cos(frequency * delta);
            float s = envelope * (float)Math.Sin(frequency * delta) / frequency;
            Vector2 offset = tilt - target;
            tilt = target + offset * (c + decay * s) + tiltVelocity * s;
            tiltVelocity = tiltVelocity * (c - decay * s) -
                offset * ((decay * decay + frequency * frequency) * s);
            if ((tilt - target).LengthSquared() < 1e-8f && tiltVelocity.LengthSquared() < 1e-6f)
            {
                tilt = target;
                tiltVelocity = Vector2.Zero;
            }
            float angleOfTilt = tilt.Length();
            Orientation = angleOfTilt < .00001f ? Quaternion.Identity :
                Quaternion.CreateFromAxisAngle(new Vector3(-tilt.Y, tilt.X, 0) / angleOfTilt, angleOfTilt);
        }

        private void MoveAttachment(OrbitAttachment attachment, double delta)
        {
            if (attachment.Thumbnail == null) return;
            double target = IsHighlighted(attachment) || pressedAttachment == attachment ? .035 : AttachmentSpeed;
            // Integrate the eased speed over the whole frame. A thumbnail
            // should coast the same distance at 30 Hz as at 120 Hz.
            double change = (target - attachment.Speed) * (1 - Math.Exp(-delta * 20));
            attachment.Speed += change;
            if (pressedAttachment != attachment)
                attachment.Angle = (attachment.Angle + target * delta - change / 20) % Revolution;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !stopping)
            {
                stopping = true;
                foreach(var item in satellites) if(item.Thumbnail!=null)item.Thumbnail.Dispose();
                ReleaseAtmosphere();
                ReleaseStage();
                goldBands.Dispose();
                frames.Dispose();
            }
            base.Dispose(disposing);
        }

        internal void SetSignal(float level)
        {
            signalStrength = Math.Max(0, Math.Min(1, level));
            if (frames.Enabled || windowSizing || visibleSignal == signalStrength) return;
            visibleSignal = signalStrength;
            Invalidate();
        }

        internal void SetMusicPulse(float strength)
        {
            if (strength > 0 && (!CanAnimate() || (activity != CoreActivity.Idle && activity != CoreActivity.Wake &&
                activity != CoreActivity.Muted))) return;
            if (strength <= 0 && musicPulse <= 0) return;
            musicPulse = Math.Max(0, Math.Min(1, strength));
            UpdateAnimation();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            long started = Stopwatch.GetTimestamp();
            base.OnPaint(e);
            var bounds = ClientSize;
            float diameter = Diameter;
            if (diameter < 8)
                return;

            bool small = windowSizing || diameter < 72;
            bool highContrast = SystemInformation.HighContrast;
            var projection = new SphereProjection(angle, Orientation);
            var g = e.Graphics;
            int tileCount=OrderAttachments();
            var amber = highContrast ? SystemColors.WindowText : DesignAccent;
            float transition = 1 + (entryScale - 1) * (1-SurfaceMotion.Ease(sizeProgress));
            if (GlassStage && !highContrast && !windowSizing)
                PaintStage(g, diameter, amber, transition);
            DrawDropTarget(g, diameter, amber);
            if (!GoldenOrbit) DrawAttachments(g, tileCount, amber, highContrast, behind: true);
            var graphicsState = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(bounds.Width / 2f, bounds.Height / 2f);
            // Keep geometry and its raster sized for the destination. Only the
            // camera zooms, so a press or mode transition needn't rebuild them.
            float scale = diameter / 212f;
            float zoom = scale * transition * (1 - .03f * press) * AssemblyScale();
            // Adapt the pulse keyframes (Nick Pettit, animate.css) to the current
            // compositor clock. Session state alone never opens an audio stream.
            if (mediaMotion > .001f && !reduceMotion && !freezeOrb && !highContrast)
            {
                double phase = motion.Elapsed.TotalSeconds * Math.PI * 2 / 1.32;
                float sway = (float)(.5 - .5 * Math.Cos(phase));
                zoom *= 1 + mediaMotion * (.021f * sway + .012f * musicPulse);
            }
            g.ScaleTransform(zoom, zoom);

            bool acknowledged = activity == CoreActivity.Acknowledged;
            bool speaking = activity == CoreActivity.Speaking;
            bool listening = activity == CoreActivity.Listening || activity == CoreActivity.Recording;
            bool processing = activity == CoreActivity.Thinking || activity == CoreActivity.Working;
            float beat = activity == CoreActivity.Idle || activity == CoreActivity.Wake ||
                activity == CoreActivity.Muted ? musicPulse : 0;
            float pulse = speaking ? (.12f + .88f * Math.Max(0,playback)) :
                listening ? .23f + .77f * visibleSignal : acknowledged ? .86f : .18f;
            // The camera rotates the stars, while the calibrated rings stay in the viewer's plane.
            float degrees = (float)(angle * 180 / Math.PI);
            if (Triangle)
            {
                var inset = g.Save();
                g.TranslateTransform(0, TriangleFrame.Offset);
                g.ScaleTransform(TriangleFrame.Inset, TriangleFrame.Inset);
                DrawBody(g, projection, amber, small, highContrast, pulse, beat, scale * TriangleFrame.Inset, degrees);
                g.Restore(inset);
                TriangleFrame.Paint(g, angle, Orientation, Math.Min(1,pulse+beat), small, highContrast, amber);
            }
            else DrawBody(g, projection, amber, small, highContrast, pulse, beat, scale, degrees);

            if (!windowSizing)
                DrawVoiceIndicator(g, amber, highContrast, pulse, degrees, acknowledged, listening, processing, speaking);
            DrawJobSteps(g,amber,highContrast);
            if (beat > .01f)
            {
                using (var edge = new Pen(Color.FromArgb((int)(150 * beat), amber), 1.8f))
                    Ring(g, edge, 102 - beat * 7);
            }
            if (flash > 0)
            {
                using (var edge = new Pen(highContrast ? amber : Color.FromArgb((int)(180 * flash), amber), 1.6f))
                    Ring(g, edge, 100f + 8f * (1f - (float)flash));
            }
            if (!highContrast) DrawTemper(g);
            if (Picking && CanAnimate()) DrawPick(g, amber);
            g.Restore(graphicsState);
            if (Booting) DrawBoot(g);
            if (!highContrast && hoverLight > .02f && !windowSizing && !moving && hoveredAttachment == null)
                DrawPointerGlow(g);
            if (Celebrating && CanAnimate()) DrawCelebration(g, diameter, amber);
            // The opaque marble and bands must never obscure an interactive
            // thumbnail. Keep depth through perspective, shading and card order.
            if (GoldenOrbit) DrawAttachments(g, tileCount, amber, highContrast, behind: true);
            DrawAttachments(g, tileCount, amber, highContrast, behind: false);
            if (Focused && ShowFocusCues && !pointerPresent && ActivationRequested != null)
                using (var marker = new Pen(amber, 2))
                {
                    int y = Math.Min(bounds.Height - 3, (int)((bounds.Height + diameter) / 2) - 2);
                    g.DrawLine(marker, bounds.Width / 2 - 10, y, bounds.Width / 2 + 10, y);
                }

            // Yield only after a serious overrun. A paint just inside the
            // refresh budget must not suppress the next timer message.
            long finished = Stopwatch.GetTimestamp();
            if (frames.Enabled && (finished - started) * 2000 >= Stopwatch.Frequency * 3 * frames.Interval)
                resumeAfter = finished + Stopwatch.Frequency / 500;
        }

        internal bool Triangle { get; private set; }
        internal OrbDesign Design { get; private set; }
        internal OrbDesign Colour { get; private set; }
        internal bool GoldenOrbit { get { return Design != OrbDesign.Classic; } }

        internal void SetGoldenOrbit(bool enabled)
        {
            SetDesign(enabled ? OrbDesign.Gold : OrbDesign.Classic);
        }

        internal void SetDesign(OrbDesign design, OrbDesign? colour = null)
        {
            var selected = colour ?? HermesTheme.DefaultColour(design);
            bool triangle = colour == OrbDesign.Classic;
            if (Design == design && Colour == selected && Triangle == triangle) return;
            Triangle = triangle;
            if (Colour != selected || design == OrbDesign.Classic) ReleaseAtmosphere();
            bool shapeChanged = Design != design;
            Design = design;
            Colour = selected;
            goldBands.SetMaterial(design, quiet, playful, angry, curious, excited, Colour);
            if (!shapeChanged) { Invalidate(); return; }
            tilt = tiltVelocity = pendingSweep = Vector2.Zero;
            Orientation = Quaternion.Identity;
            if (!GoldenOrbit) goldBands.Dispose();
            smoothedStep = 0;
            SetFrameInterval();
            Invalidate();
        }

        private void DrawBody(Graphics g, SphereProjection projection, Color amber, bool small,
            bool highContrast, float pulse, float beat, float scale, float degrees)
        {
            if (GoldenOrbit)
                DrawGoldenOrbit(g, projection, amber, small, highContrast, pulse, beat, scale, degrees);
            else
                DrawClassic(g, projection, amber, small, highContrast, pulse, beat, degrees);
        }

        private void DrawClassic(Graphics g, SphereProjection projection, Color amber, bool small,
            bool highContrast, float pulse, float beat, float degrees)
        {
            var geometry = small ? CompactClassic : FullClassic;
            using (var glowShape = new GraphicsPath())
            using (var dim = new Pen(highContrast ? border : Color.FromArgb(82, amber), 1f))
            using (var gold = new Pen(amber, small ? 1.8f : 1.15f))
            using (var orbit = new Pen(highContrast ? amber : Color.FromArgb(156, amber), 1.35f))
            using (var hot = new Pen(highContrast ? amber : HermesTheme.ForColour(Colour).Light, 1.7f))
            using (var spark = new SolidBrush(hot.Color))
            {
                glowShape.AddEllipse(-91,-91,182,182);
                if (!highContrast)
                    using (var glow = new PathGradientBrush(glowShape)) {
                        glow.CenterColor = Color.FromArgb(83 + (int)(36 * pulse + 45 * flash + 48 * beat), HermesTheme.ForColour(Colour).Press);
                        glow.SurroundColors = new[] { Color.FromArgb(0, amber) };
                        g.FillPath(glow,glowShape);
                    }

                // Project linked latitude rings onto a tilted sphere. Rear filaments have less light.
                for (int band = 0; band < geometry.Rings; band++) {
                    PointF last = PointF.Empty;
                    for (int i = 0; i <= geometry.Steps; i++) {
                        double depth;
                        var point = projection.Project(geometry.RingPoints[band, i], out depth);
                        var pen = depth < 0 ? dim : gold;
                        if (i > 0) g.DrawLine(pen,last,point);
                        if (i < geometry.Steps && (i + band + 1) % 3 == 0 && band < geometry.Rings - 1) {
                            var next = projection.Project(geometry.RingLinks[band, i]);
                            g.DrawLine(dim,point,next);
                        }
                        if (depth > .1 && (i + band + 1) % 3 == 0)
                            g.FillEllipse(spark,point.X-1.3f,point.Y-1.3f,2.6f,2.6f);
                        last = point;
                    }
                }
                if (!highContrast) {
                    // Short drifting filaments and emissive nodes follow the same spherical coordinates.
                    using (var ember = new Pen(Color.FromArgb(93,amber),1.2f))
                    using (var haze = new SolidBrush(Color.FromArgb(24,amber))) {
                        for (int i = 0; i < geometry.Filaments.Length; i++) {
                            double depth;
                            var point = projection.Project(geometry.Filaments[i], out depth);
                            if (depth < -.3) continue;
                            var end = projection.Project(geometry.FilamentEnds[i]);
                            g.DrawLine(ember,point,end);
                            if (i%6 == 0) {
                                g.FillEllipse(haze,point.X-4,point.Y-4,8,8);
                                g.FillEllipse(spark,point.X-.9f,point.Y-.9f,1.8f,1.8f);
                            }
                        }
                    }
                }
                g.RotateTransform(-17);
                g.DrawEllipse(dim, -105, -59, 210, 118);
                for (int i=0; i<4; i++) {
                    g.DrawArc(orbit,-105,-59,210,118,degrees+i*90,48);
                    g.DrawArc(gold,-99,-34,198,68,-degrees+i*90,47);
                }
                if (!highContrast && MoodStrength > .01f)
                {
                    var tint = goldBands.InnerLight;
                    using (var glow = new SolidBrush(Color.FromArgb((int)(110 * MoodStrength), tint)))
                        Circle(g, glow, 21);
                    hot.Color = spark.Color = tint;
                }
                var radius = 12f + pulse * 3 + visibleSignal * 5;
                g.DrawArc(hot,-radius,-radius,2*radius,2*radius,degrees*2,286);
                g.DrawArc(gold,-23,-17,46,34,90-degrees,247);
                Circle(g,spark,3.5f + pulse);
            }
        }

        private void DrawGoldenOrbit(Graphics g, SphereProjection projection, Color amber, bool small,
            bool highContrast, float pulse, float beat, float scale, float degrees)
        {
            if (highContrast)
            {
                DrawClassic(g,projection,amber,small,true,pulse,beat,degrees);
                return;
            }
            DrawAtmosphere(g);
            var geometry = small || scale < .75f ? CompactGeometry : FullGeometry;
            float energy = Math.Min(1,pulse+(float)flash+beat*.7f);
            if (Design >= OrbDesign.Eclipse)
            {
                goldBands.Paint(g,scale,angle,Orientation,energy);
                return;
            }
            if (Design == OrbDesign.Aurora)
            {
                DrawAurora(g, small, scale, energy);
                return;
            }
            bool original = Colour == OrbDesign.Gold;
            using (var faint = new Pen(Color.FromArgb(64,amber),.62f))
            using (var dim = new Pen(Color.FromArgb(135,amber),.68f))
            using (var gold = new Pen(original ? Color.FromArgb(252,174,58) : amber, .96f))
            using (var hot = new Pen(original ? Color.FromArgb(255,238,182) : HermesTheme.ForColour(Colour).Glint,1.05f))
            using (var spark = new SolidBrush(hot.Color))
            using (var halo = new SolidBrush(original ? Color.FromArgb(47,255,132,17) : Color.FromArgb(47,amber)))
            {
                var state=g.Save();
                g.ScaleTransform(.79f,.79f);
                DrawShell(g,geometry,projection,faint,dim,spark,halo,false);
                g.Restore(state);
                // Diffraction along the edge of the globe. The pinpoints follow the
                // rotating shell instead of blinking at random on every frame.
                if (!small)
                {
                    for(int i=0;i<geometry.Nodes.Length;i++)
                    {
                        var p=stars[i];
                        float spread = .76f + .11f * (float)Math.Sin(i*1.4 + angle*2);
                        float r = i%13==0 ? .83f : .47f;
                        g.FillEllipse(depth[i]>0 ? spark : halo,p.X*spread-r,p.Y*spread-r,2*r,2*r);
                    }
                }
                Ring(g,dim,59);
                Ring(g,faint,60.4f);
                for(int i=0;i<3;i++)
                {
                    float start = degrees*2+i*120;
                    g.DrawArc(gold,-60,-60,120,120,start,27);
                    g.DrawArc(dim,-63,-63,126,126,start+10,53);
                }
                if (Design == OrbDesign.Jarvis) DrawIris(g, small, degrees, energy);
                if (MoodStrength > .01f) halo.Color = Color.FromArgb(54, goldBands.InnerLight);
                for(int i=4;i>0;i--) Circle(g,halo,34+energy*2+i*1.4f);
                goldBands.Paint(g,scale,angle,Orientation,energy);
            }
        }

        private void DrawPointerGlow(Graphics graphics)
        {
            float radius = 15f * DeviceDpi / 96f;
            using (var halo = new GraphicsPath())
            {
                halo.AddEllipse(glowPoint.X - radius, glowPoint.Y - radius, 2 * radius, 2 * radius);
                using (var glow = new PathGradientBrush(halo))
                {
                    glow.CenterColor = Color.FromArgb((int)(122 * hoverLight), DesignAccent);
                    glow.SurroundColors = new[] { Color.FromArgb(0, DesignAccent) };
                    graphics.FillPath(glow, halo);
                }
            }
        }

        private void DrawDropTarget(Graphics g, float diameter, Color tint)
        {
            if (!acceptingDrop) return;
            float cx = ClientSize.Width / 2f, cy = ClientSize.Height / 2f;
            float radius = diameter * .42f;
            using (var outline = new Pen(tint, 2f) { DashStyle = DashStyle.Dash })
                g.DrawEllipse(outline, cx - radius, cy - radius, radius * 2, radius * 2);
        }

        private bool UpdateAttachmentHover()
        {
            var next = pointerPresent && !held ? FindAttachment(clientPointer, true) : null;
            if (next == hoveredAttachment) return false;
            hoveredAttachment = next;
            return true;
        }

        private AttachmentFrame GetAttachmentFrame()
        {
            return GetOrbitFrame(primary);
        }

        private AttachmentFrame GetComparisonFrame()
        {
            return GetOrbitFrame(comparison);
        }

        private bool IsHighlighted(OrbitAttachment attachment)
        {
            return attachment == hoveredAttachment || (hoveredAttachment == null && attachment == keyboardAttachment);
        }

        private OrbitAttachment FindAttachment(Point point, bool includeHoverMargin)
        {
            if (!HasAttachment) return null;
            int count=OrderAttachments();
            for(int n=count-1;n>=0;n--)
            {
                int i=tileOrder[n];
                if(IsAttachmentHit(satellites[i],tileFrames[i],point,includeHoverMargin))return satellites[i];
            }
            return null;
        }

        private bool IsAttachmentHit(OrbitAttachment attachment, AttachmentFrame frame, Point point, bool includeHoverMargin)
        {
            if (includeHoverMargin) return frame.HoverBounds.Contains(point);
            return frame.Tile.Contains(point) || (IsHighlighted(attachment) && frame.RemoveBounds.Contains(point));
        }

        // Paint and hit-test the same back-to-front order. Four slots need
        // no per-frame collections. Bring the focused close target forward.
        private int OrderAttachments()
        {
            int count=0;
            for(int i=0;i<satellites.Length;i++)
            {
                var slot=satellites[i];
                if(slot.Thumbnail==null)continue;
                tileFrames[i]=GetOrbitFrame(slot);
                int n=count++;
                while(n>0)
                {
                    int before=tileOrder[n-1];
                    if(IsHighlighted(slot) || (!IsHighlighted(satellites[before]) && tileFrames[before].Depth<=tileFrames[i].Depth))break;
                    tileOrder[n]=before;
                    --n;
                }
                tileOrder[n]=i;
            }
            return count;
        }

        private AttachmentFrame GetOrbitFrame(OrbitAttachment attachment)
        {
            float diameter = Diameter;
            float depth = (float)Math.Sin(attachment.Angle);
            float perspective = 1 + depth * .24f;
            float horizontal = (float)Math.Cos(attachment.Angle) * diameter * .35f;
            float vertical = depth * diameter * .22f;
            // Tilt the orbit and bring its nearest point forward.
            var shift = perspective * new Vector2(horizontal * .94f + vertical * .34f, vertical * .94f - horizontal * .34f);
            float width = Math.Max(20, Math.Min(66, diameter * .24f)) * perspective;
            float button = Math.Max(15, Math.Min(22, width * .42f));
            // Keep the raised close button inside the clipped circular window at its smallest size.
            float maxShift = Math.Max(0, diameter * .52f - (width / 2 + button * .20f) * 1.42f);
            float distance = shift.Length();
            if (distance > maxShift) shift *= maxShift / distance;
            var tile = new RectangleF(ClientSize.Width / 2f + shift.X - width / 2,
                ClientSize.Height / 2f + shift.Y - width / 2, width, width);
            var remove = new RectangleF(tile.Right - button * .80f, tile.Top - button * .20f, button, button);
            var hover = RectangleF.Union(tile, remove);
            float hoverMargin = attachment == hoveredAttachment ? 9 : 2;
            hover.Inflate(hoverMargin, hoverMargin);
            return new AttachmentFrame(tile, remove, hover, depth);
        }

        private void DrawAttachments(Graphics g, int count,
            Color tint, bool highContrast, bool behind)
        {
            for(int n=0;n<count;n++)
            {
                int i=tileOrder[n];
                DrawAttachmentLayer(g,satellites[i],tileFrames[i],tint,highContrast,behind);
            }
        }

        private void DrawAttachmentLayer(Graphics g, OrbitAttachment slot, AttachmentFrame attachment,
            Color tint, bool highContrast, bool behind)
        {
            if (slot.Thumbnail == null) return;
            bool highlighted = IsHighlighted(slot);
            if (behind != (attachment.Depth < 0 && !highlighted)) return;
            RectangleF tile = attachment.Tile;
            var state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var outline = new Pen(highContrast || highlighted ? tint :
                    Color.FromArgb((int)(180 + 70 * attachment.Depth), tint), highlighted ? 1.5f : 1f))
                using (var shape = RoundedTile(tile))
                using (var background = new SolidBrush(highContrast ? SystemColors.Window : Color.FromArgb(247, HermesTheme.Surface)))
                {
                    g.FillPath(background, shape);
                    var image = slot.Thumbnail;
                    float ratio = (tile.Width - 6) / Math.Max(image.Width, image.Height);
                    float w = ratio * image.Width, h = ratio * image.Height;
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.DrawImage(image, tile.X + (tile.Width - w) / 2, tile.Y + (tile.Height - h) / 2, w, h);
                    if (behind && !highContrast)
                        using (var shade = new SolidBrush(Color.FromArgb((int)(-72 * attachment.Depth), HermesTheme.Canvas)))
                            g.FillPath(shade, shape);
                    g.DrawPath(outline, shape);
                    if (AttachmentCount>1)
                        DrawAttachmentNumber(g, tile, slot.Number, background, tint);
                    if (highlighted)
                        DrawAttachmentRemove(g, attachment.RemoveBounds, background, outline);
                }
            }
            finally { g.Restore(state); }
        }

        private void DrawAttachmentNumber(Graphics g, RectangleF tile, int slot, Brush background, Color tint)
        {
            const int size = 14;
            var badge = new Rectangle((int)tile.Left + 2, (int)tile.Bottom - size - 2, size, size);
            g.FillEllipse(background, badge);
            TextRenderer.DrawText(g, slot == 1 ? "1" : "2", Font, badge, tint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private static GraphicsPath RoundedTile(RectangleF tile)
        {
            float corner = tile.Width * .28f;
            var path = new GraphicsPath();
            path.AddArc(tile.Left, tile.Top, corner, corner, 180, 90);
            path.AddArc(tile.Right - corner, tile.Top, corner, corner, 270, 90);
            path.AddArc(tile.Right - corner, tile.Bottom - corner, corner, corner, 0, 90);
            path.AddArc(tile.Left, tile.Bottom - corner, corner, corner, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void DrawAttachmentRemove(Graphics g, RectangleF button, Brush background, Pen outline)
        {
            g.FillEllipse(background, button);
            g.DrawEllipse(outline, button);
            float offset = button.Width * .29f;
            g.DrawLine(outline, button.Left + offset, button.Top + offset, button.Right - offset, button.Bottom - offset);
            g.DrawLine(outline, button.Right - offset, button.Top + offset, button.Left + offset, button.Bottom - offset);
        }

        private struct AttachmentFrame
        {
            internal readonly RectangleF Tile, RemoveBounds, HoverBounds;
            internal readonly float Depth;

            internal AttachmentFrame(RectangleF tile, RectangleF removeBounds, RectangleF hoverBounds, float depth)
            {
                Tile = tile;
                RemoveBounds = removeBounds;
                HoverBounds = hoverBounds;
                Depth = depth;
            }
        }

        private sealed class OrbitAttachment
        {
            internal readonly int Number;
            internal Image Thumbnail;
            internal double Angle, Speed = AttachmentSpeed;

            internal OrbitAttachment(int number, double angle)
            {
                Number = number;
                Angle = angle;
            }
        }

        private void DrawVoiceIndicator(Graphics g, Color tint, bool highContrast, float pulse, float degrees,
            bool acknowledged, bool listening, bool processing, bool speaking)
        {
            if (!acknowledged && !listening && !processing && !speaking) return;
            int opacity = acknowledged ? 175 : listening ? 145 + (int)(70 * visibleSignal) : 165;
            using (var marker = new Pen(highContrast ? tint : Color.FromArgb(opacity, tint),
                listening ? 1.3f + visibleSignal * 1.4f : 1.8f))
            {
                if (acknowledged)
                    Ring(g, marker, 101);
                else if (listening)
                {
                    // Two fixed input brackets. Only the microphone level opens their wings.
                    marker.StartCap = marker.EndCap = LineCap.Round;
                    float wing = (activity == CoreActivity.Recording ? 19 : 9) + visibleSignal * 22;
                    for (int axis = 90; axis < 360; axis += 180)
                    {
                        g.DrawArc(marker, -95, -95, 190, 190, axis - 7, 14);
                        g.DrawArc(marker, -95, -95, 190, 190, axis - 11 - wing, wing);
                        g.DrawArc(marker, -95, -95, 190, 190, axis + 11, wing);
                    }
                }
                else if (processing)
                {
                    g.DrawArc(marker, -97, -97, 194, 194, 2 * degrees, 45);
                    g.DrawArc(marker, -97, -97, 194, 194, 180 + 2 * degrees, 45);
                }
                else
                {
                    float radius = 92 + pulse * 8;
                    g.DrawEllipse(marker, -radius, -radius * .59f, radius * 2, radius * 1.18f);
                    // Four fine corner marks distinguish playback from input even with motion off.
                    marker.Width = 1.5f;
                    marker.StartCap = marker.EndCap = LineCap.Round;
                    for (int axis = 45; axis < 360; axis += 90)
                        g.DrawArc(marker, -97, -97, 194, 194, axis - 10, 20);
                }
            }
        }

        private void ReleaseAtmosphere()
        {
            if (atmosphere != null) atmosphere.Dispose();
            atmosphere = null;
        }

        // Only this soft glow is stationary. Cache one small tile per visible orb,
        // independent of window size. The marble and moving rings stay filtered.
        private void DrawAtmosphere(Graphics g)
        {
            if (atmosphere == null)
            {
                const int side = 256;
                atmosphere = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var tile = Graphics.FromImage(atmosphere))
                using (var glow = CreateAtmosphere(Colour))
                {
                    tile.TranslateTransform(side / 2f, side / 2f);
                    tile.ScaleTransform(side / 192f, side / 192f);
                    tile.SmoothingMode = SmoothingMode.AntiAlias;
                    Circle(tile, glow, 95);
                }
            }
            var previous = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(atmosphere, -96f, -96f, 192f, 192f);
            g.InterpolationMode = previous;
        }

        private static PathGradientBrush CreateAtmosphere(OrbDesign design)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(-95,-95,190,190);
                return new PathGradientBrush(path) {
                    CenterPoint = PointF.Empty,
                    InterpolationColors = new ColorBlend {
                        Positions = new[] { 0f, .20f, .37f, .41f, .52f, .66f, .82f, .96f, 1f },
                        Colors = design == OrbDesign.Gold || design == OrbDesign.Classic ? new[] {
                            Color.FromArgb(0,245,109,6), Color.FromArgb(17,245,96,4),
                            Color.FromArgb(155,232,107,5), Color.FromArgb(119,95,41,4),
                            Color.FromArgb(190,46,19,1), Color.FromArgb(174,104,40,0),
                            Color.FromArgb(190,177,63,0), Color.FromArgb(240,255,166,63),
                            Color.FromArgb(255,255,245,207)
                        } : AtmosphereColours(design)
                    }
                };
            }
        }

        private void DrawShell(Graphics g, SphereGeometry mesh, SphereProjection camera,
            Pen faint, Pen dim, Brush spark, Brush halo, bool highContrast)
        {
            for (int i=0; i<mesh.Nodes.Length; i++)
            {
                Vector3 p = camera.Project(mesh.Nodes[i]);
                stars[i] = new PointF(p.X,p.Y);
                depth[i] = p.Z;
            }
            // Fade links as they cross the limb or pass under the iris. Hard
            // depth thresholds made whole segments blink on a slow rotation.
            using (var blend = new Pen(faint.Color, .65f))
            foreach (var edge in mesh.Links)
            {
                float z = (depth[edge.A] + depth[edge.B]) * .5f;
                float visibility = Math.Min(1, Math.Min((z + 14) / 8, (70 - z) / 6));
                if (visibility <= 0) continue;
                float front = Math.Max(0, Math.Min(1, Math.Min((z - 8) / 8, (53 - z) / 8)));
                var line = front == 1 ? dim : faint;
                if (visibility < 1 || (front > 0 && front < 1))
                {
                    blend.Color = Color.FromArgb((int)(visibility * (64 + 71 * front)), faint.Color);
                    line = blend;
                }
                g.DrawLine(line, stars[edge.A], stars[edge.B]);
            }
            for (int i=0; i<mesh.Nodes.Length; i++)
            {
                // Taper points at the limb and near the iris rather than popping in and out.
                float weight = Math.Min(1, Math.Min((depth[i] + 16) / 18, (68 - depth[i]) / 7));
                if (weight <= 0) continue;
                var p = stars[i];
                bool bright = i % 9 == 0;
                float r = (bright ? 1.32f : .7f) * weight;
                if (bright && !highContrast)
                {
                    float glow = 3.6f * weight;
                    g.FillEllipse(halo, p.X - glow, p.Y - glow, 2 * glow, 2 * glow);
                }
                g.FillEllipse(spark, p.X - r, p.Y - r, 2 * r, 2 * r);
            }
        }

        private struct SphereProjection
        {
            private readonly Matrix4x4 camera;
            private static readonly Matrix4x4 Tilt = new Matrix4x4(
                .95f, .31f, 0, 0,
                -.31f * .925f, .95f * .925f, .38f, 0,
                .31f * .38f, -.95f * .38f, .925f, 0,
                0, 0, 0, 1);

            internal SphereProjection(double angle, Quaternion orientation)
            {
                camera = Matrix4x4.CreateRotationY(-(float)angle) * Tilt * Matrix4x4.CreateFromQuaternion(orientation);
            }

            internal Vector3 Project(Vector3 point) { return Vector3.TransformNormal(point, camera); }
            internal PointF Project(SpherePoint point, out double depth)
            {
                var view = Vector3.TransformNormal(point.Position, camera);
                depth = view.Z;
                return new PointF((float)(point.Radius * view.X), (float)(point.Radius * view.Y));
            }

            internal PointF Project(SpherePoint point)
            {
                double depth;
                return Project(point, out depth);
            }
        }

        private struct SpherePoint
        {
            internal readonly Vector3 Position;
            internal readonly double Radius;

            internal SpherePoint(double latitude, double longitude, int band, int node)
            {
                double latitudeRadius = Math.Cos(latitude);
                Position = new Vector3((float)(latitudeRadius * Math.Cos(longitude)), (float)Math.Sin(latitude),
                    (float)(latitudeRadius * Math.Sin(longitude)));
                Radius = 78 + 3.4 * Math.Sin(node * 2.41 + band * 1.72);
            }
        }

        private sealed class ClassicGeometry
        {
            internal readonly int Rings, Steps;
            internal readonly SpherePoint[,] RingPoints, RingLinks;
            internal readonly SpherePoint[] Filaments, FilamentEnds;

            internal ClassicGeometry(int rings, int steps, int filamentCount)
            {
                Rings = rings;
                Steps = steps;
                RingPoints = new SpherePoint[rings, steps + 1];
                RingLinks = new SpherePoint[rings - 1, steps];
                double ringGap = Math.PI / (rings + 1);
                for (int band = 0; band < rings; band++)
                {
                    double latitude = -Math.PI / 2 + ringGap * (band + 1);
                    for (int step = 0; step <= steps; step++)
                    {
                        int node = step % steps;
                        double longitude = node * Revolution / steps + ((band + 1) % 2) * .12;
                        RingPoints[band, step] = new SpherePoint(latitude, longitude, band + 1, node);
                        if (step < steps && band < rings - 1 && (step + band + 1) % 3 == 0)
                            RingLinks[band, step] = new SpherePoint(latitude + ringGap, longitude + .12, band + 2, step);
                    }
                }
                Filaments = new SpherePoint[filamentCount];
                FilamentEnds = new SpherePoint[filamentCount];
                for (int i = 0; i < filamentCount; i++)
                {
                    double latitude = Math.Asin(2 * (i + .5) / filamentCount - 1);
                    double longitude = i * 2.399963;
                    Filaments[i] = new SpherePoint(latitude, longitude, i, i);
                    FilamentEnds[i] = new SpherePoint(latitude + .032, longitude + .10, i, i);
                }
            }
        }

        private struct Edge
        {
            internal readonly int A, B;
            internal Edge(int a, int b) { A=a; B=b; }
        }

        private sealed class SphereGeometry
        {
            internal readonly Vector3[] Nodes;
            internal readonly Edge[] Links;

            internal SphereGeometry(int count)
            {
                // Fibonacci distribution removes pole crowding. Derive the short
                // neighbouring edges once and rotate the fixed constellation as a unit.
                Nodes = new Vector3[count];
                var links = new System.Collections.Generic.List<Edge>();
                float cutoff = 19f * 74f * 74f / count;
                for (int i=0; i<count; i++)
                {
                    double y = 2 * (i+.5) / count - 1;
                    double radial = Math.Sqrt(1-y*y);
                    double longitude = i * 2.399963 + .032 * Math.Sin(i * 12.04);
                    Nodes[i] = new Vector3((float)(radial * Math.Cos(longitude)), (float)y,
                        (float)(radial * Math.Sin(longitude))) * (float)(73 + 2*Math.Sin(i*1.91));
                    for (int j=0; j<i; j++)
                        if (Vector3.DistanceSquared(Nodes[i],Nodes[j]) < cutoff)
                            links.Add(new Edge(i,j));
                }
                Links = links.ToArray();
            }
        }

        private static void Circle(Graphics g, Brush brush, float radius)
        {
            g.FillEllipse(brush, -radius, -radius, radius * 2, radius * 2);
        }

        private static void Ring(Graphics g, Pen pen, float radius)
        {
            g.DrawEllipse(pen, -radius, -radius, radius * 2, radius * 2);
        }

        internal static Icon CreateIcon()
        {
            return HermesTheme.Colour == Hermes.Storage.OrbDesign.Gold ? CreateLauncherIcon() :
                RoninEmblem.Create(HermesTheme.Amber);
        }

        internal static Icon CreateLauncherIcon()
        {
            using(var source=typeof(CoreGraphic).Assembly.GetManifestResourceStream("Ronin.Launcher.ico"))
                return new Icon(source,32,32);
        }
    }
}
