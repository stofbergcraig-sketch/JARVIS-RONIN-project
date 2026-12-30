using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed class CommandField : Panel
    {
        private readonly ThinkingComposer editor;
        private readonly Button shortcut;
        private readonly ComposerButton action;

        internal CommandField(ThinkingComposer editor, Button shortcut, ComposerButton action)
        {
            this.editor=editor;
            this.shortcut=shortcut;
            this.action=action;
            SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;
            editor.BackColor=Paper.Control;
            editor.ForeColor=Paper.Ink;
            editor.Prompt="Message "+RoninIdentity.Display;
            Controls.Add(editor);
            Controls.Add(action);
            Controls.Add(shortcut);
            Click+=delegate {editor.Focus();};
            bool empty=editor.TextLength==0;
            editor.TextChanged+=delegate {
                if(empty==(editor.TextLength==0))return;
                empty=!empty;
                PerformLayout();
            };
            editor.GotFocus+=delegate {Invalidate();};
            editor.LostFocus+=delegate {Invalidate();};
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if(editor==null || Height<6 || Width<6)return;
            // The parent draws the capsule. Keep each HWND inside its straight
            // interior with a real non-interactive gutter between hit areas.
            int h=Height, inset=Math.Max(3,h/8), gap=Math.Max(3,h/9);
            int hit=SystemInformation.HighContrast ? Math.Min(Width/2,Math.Max(h,action.Font.Height*4)) : h-2*inset;
            // The action paints an opaque square. Keep both far corners
            // inside the end cap, including the focused outline at 175% DPI.
            int right=Width-Math.Max(inset,(h+3)/4)-hit;
            action.SetBounds(right,inset,hit,h-2*inset);
            int left=Math.Max(5,h*2/5);
            int keyWidth=TextRenderer.MeasureText(shortcut.Text,shortcut.Font).Width+inset*2;
            bool showKey=editor.TextLength==0 && right-2*gap-keyWidth-left>editor.Font.Height*9 &&
                h-2*inset>=shortcut.Font.Height+2;
            if(showKey)
            {
                right-=gap+keyWidth;
                shortcut.SetBounds(right,inset,keyWidth,h-2*inset);
            }
            shortcut.Visible=showKey;
            var edit=new Rectangle(left,Math.Max(0,(h-editor.PreferredHeight)/2),
                Math.Max(2,right-gap-left),editor.PreferredHeight);
            editor.Bounds=edit;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if(Width<4 || Height<4)return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var box=new Rectangle(1,1,Width-3,Height-3);
            Color border=SystemInformation.HighContrast ? SystemColors.WindowText : Paper.Shade(editor.Focused?77:39);
            using(var shape=Glass.Round(box,box.Height))
            using(var fill=new SolidBrush(Paper.Control))
            using(var edge=new Pen(border,Math.Max(1,DeviceDpi/112f)))
            {
                g.FillPath(fill,shape);
                g.DrawPath(edge,shape);
            }
        }
    }

    internal sealed partial class DesktopButton : Button
    {
        private Color disabledBackground, disabledText, disabledBorder;

        internal void Recolour(HermesTheme.Palette previous)
        {
            var next = HermesTheme.Current;
            disabledBackground = previous.Translate(disabledBackground, next);
            disabledText = previous.Translate(disabledText, next);
            disabledBorder = previous.Translate(disabledBorder, next);
            FlatAppearance.BorderColor = previous.Translate(FlatAppearance.BorderColor, next);
            FlatAppearance.MouseDownBackColor = previous.Translate(FlatAppearance.MouseDownBackColor, next);
            FlatAppearance.MouseOverBackColor = previous.Translate(FlatAppearance.MouseOverBackColor, next);
        }

        internal DesktopButton() : this(Paper.Control,Paper.Note,Paper.Edge)
        {
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            ForeColor = SystemInformation.HighContrast ? SystemColors.ControlText : HermesTheme.Ink;
            BackColor = SystemInformation.HighContrast ? SystemColors.Control : Paper.Control;
            FlatAppearance.BorderColor = SystemInformation.HighContrast ? SystemColors.WindowText : Paper.Edge;
        }

        internal DesktopButton(Color disabledBackground, Color disabledText, Color disabledBorder)
        {
            response = new ButtonResponse(this);
            this.disabledBackground = disabledBackground;
            this.disabledText = disabledText;
            this.disabledBorder = disabledBorder;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        private bool highlighted, pressed;
        internal bool GradientFill { get; set; }
        internal HermesTheme.Palette PreviewPalette { get; set; }
        internal bool Quiet { get; set; }
        internal bool ToolFace { get; set; }
        internal bool MicOff { get; set; }
        internal bool DockShortcut { get; set; }
        internal bool MediaTransport { get; set; }
        internal bool WrapLabel { get; set; }
        internal string CompactLabel { get; set; }

        protected override void OnMouseEnter(EventArgs args)
        {
            base.OnMouseEnter(args);
            highlighted = true;
            StartHover();
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs args)
        {
            base.OnMouseLeave(args);
            highlighted = false;
            LeaveHover();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs args)
        {
            base.OnMouseDown(args);
            if (args.Button == MouseButtons.Left) SetPressed(true);
        }

        protected override void OnMouseUp(MouseEventArgs args)
        {
            SetPressed(false);
            base.OnMouseUp(args);
        }

        protected override void OnMouseCaptureChanged(EventArgs args)
        {
            if (!Capture) SetPressed(false);
            base.OnMouseCaptureChanged(args);
        }

        private void PaintTransport(Graphics g)
        {
            // A transparent parent has no usable flat background colour. Paint
            // the solid interior of the media pill right out to the corners.
            g.Clear(Paper.Control);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            float size = Math.Min(ClientSize.Width, ClientSize.Height);
            g.TranslateTransform(ClientSize.Width / 2f, ClientSize.Height / 2f);
            float keySize=size/28f*(1f+Lift*.04f-PressDepth*.085f);
            g.ScaleTransform(keySize,keySize);
            bool main = Text == "▶" || Text == "Ⅱ";
            bool hover = highlighted && Enabled;
            if (main || hover)
            {
                Color fill = main && Enabled ? Paper.Shade(pressed ? 201 : hover ? 255 : 235)
                    : hover ? Paper.Shade(46) : Paper.Edge;
                using (var circle = new SolidBrush(fill)) g.FillEllipse(circle, -13,-13,26,26);
            }
            if (hover && size > 0 && HoverEffectVisible)
            {
                var bounds = new RectangleF(-13, -13, 26, 26);
                using (var face = new GraphicsPath())
                {
                    face.AddEllipse(bounds);
                    var origin = new PointF((hoverOrigin.X - ClientSize.Width / 2f) * 28f / size,
                        (hoverOrigin.Y - ClientSize.Height / 2f) * 28f / size);
                    PaintHover(g, face, bounds, origin, Neutral, main);
                }
            }
            if (ClickGlow > 0 && size > 0)
            {
                using (var face = new GraphicsPath())
                {
                    face.AddEllipse(-13,-13,26,26);
                    DrawClick(g,face,Neutral,main,28f/size);
                }
            }
            using (var glyph = new SolidBrush(!Enabled ? disabledText : main ? Paper.Ground : Paper.Ink))
            {
                if (Text == "Ⅱ")
                {
                    g.FillRectangle(glyph,-4,-5,3,10);
                    g.FillRectangle(glyph,1,-5,3,10);
                }
                else if (Text == "♪")
                {
                    g.FillEllipse(glyph,-5,1,6,5);
                    g.FillRectangle(glyph,-1,-6,2,10);
                    g.FillPolygon(glyph,new[]{new Point(0,-6),new Point(5,-4),new Point(5,-1),new Point(0,-3)});
                }
                else
                {
                    if (Text == "◂") g.ScaleTransform(-1,1);
                    if (!main) g.FillRectangle(glyph,4,-5,2,10);
                    int left = main ? -3 : -5;
                    g.FillPolygon(glyph,new[]{new Point(left,-5),new Point(left,5),new Point(main ? 6 : 3,0)});
                }
            }
            g.Restore(state);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-1,-1),ForeColor,HermesTheme.Surface);
        }

        private void SetPressed(bool value)
        {
            if (pressed == value) return;
            pressed = value;
            Invalidate();
            if (value) Update();
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            if ((SystemInformation.HighContrast && Face==ButtonFace.Normal) || ClientSize.Width < 12 || ClientSize.Height < 12)
            {
                base.OnPaint(args);
                return;
            }

            var g = args.Graphics;
            if (MediaTransport)
            {
                PaintTransport(g);
                return;
            }
            if (Face!=ButtonFace.Normal) { PaintFace(g); return; }
            var backdrop = Parent as GradientHeader;
            if (backdrop != null)
                backdrop.PaintBackdrop(g, ClientRectangle, Location);
            else
                using (var background = new SolidBrush(Parent == null ? SystemColors.Window : Parent.BackColor))
                    g.FillRectangle(background, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool active = Enabled && pressed && highlighted;
            var fill = !Enabled ? disabledBackground : active && !FlatAppearance.MouseDownBackColor.IsEmpty ?
                FlatAppearance.MouseDownBackColor : highlighted && !FlatAppearance.MouseOverBackColor.IsEmpty ? FlatAppearance.MouseOverBackColor : BackColor;
            var palette = PreviewPalette ?? Neutral;
            var text = Enabled ? ForeColor : Paper.Shade(146);
            bool preview=PreviewPalette!=null;
            bool focus=Enabled && Focused && ShowFocusCues;
            if(!preview)
            {
                if(GradientFill && Enabled)text=Paper.Ground;
                else if(text==HermesTheme.Ink || text==HermesTheme.Apricot || text==HermesTheme.Amber)text=Paper.Ink;
                fill=GradientFill && Enabled ? Paper.Shade(active?195:highlighted?255:234) :
                    Paper.Shade(!Enabled ? 15 : active ? 47 : highlighted ? 33 : 19);
            }
            var bounds = new Rectangle(1,1, ClientSize.Width - 3, ClientSize.Height - 3);
            int offset=0;
            if(MotionAllowed)
            {
                Depress(ref bounds);
                offset=(int)Math.Round(PressDepth-Lift);
                bounds.Offset(0,offset);
            }
            int diameter = Math.Min(Math.Min(bounds.Width, bounds.Height), Math.Max(8, DeviceDpi * (DockShortcut ? 18 : 24) / 96));
            using (var shape = new GraphicsPath())
            {
                shape.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
                shape.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
                shape.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
                shape.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
                shape.CloseFigure();
                if (!Quiet || highlighted || pressed || focus)
                {
                    if(preview)
                        Glass.Lens(g,shape,bounds,GradientFill && Enabled ? (active ? palette.Press : highlighted ? palette.Hover : palette.Light) : fill,
                            palette.Accent, GradientFill && Enabled, Enabled && (highlighted || pressed || focus),Enabled,DeviceDpi);
                    else
                    {
                        using(var brush=new SolidBrush(fill))g.FillPath(brush,shape);
                        using(var outline=new Pen(focus ? Paper.Ink : Paper.Shade(highlighted?76:43),
                            Math.Max(1,(focus?1.8f:.9f)*DeviceDpi/96f)))g.DrawPath(outline,shape);
                    }
                }
                if (HoverEffectVisible)
                    PaintHover(g, shape, bounds, hoverOrigin, palette, GradientFill);
                DrawClick(g,shape,palette,GradientFill,1f);
                if (PreviewPalette != null)
                    using (var pen = new Pen(palette.Accent)) g.DrawPath(pen, shape);
            }
            if (Focused && ShowFocusCues)
            {
                bounds.Inflate(-3, -3);
                ControlPaint.DrawFocusRectangle(g, bounds, text, fill);
            }
            if (Name == "OrbMicrophone" || Name == "LargerOrb" || Name == "SmallerOrb")
            {
                var state = g.Save();
                float scale = DeviceDpi / 96f;
                g.TranslateTransform(Width/2f,Height/2f+offset);
                scale*=1f-.09f*PressDepth;
                g.ScaleTransform(scale,scale);
                using (var pen = new Pen(text,1.4f) {StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round})
                {
                    if (Name == "OrbMicrophone")
                    {
                        if (!MicOff) g.DrawLine(pen,0,-5,0,-1);
                        else g.DrawLine(pen,-6,-6,6,6);
                        g.DrawArc(pen,-2.5f,-7,5,5,180,180);
                        g.DrawLine(pen,-2.5f,-4.5f,-2.5f,-.5f);
                        g.DrawLine(pen,2.5f,-4.5f,2.5f,-.5f);
                        g.DrawArc(pen,-2.5f,-3,5,5,0,180);
                        g.DrawArc(pen,-5,-5,10,10,0,180);
                        g.DrawLine(pen,0,5,0,7);
                    }
                    else
                    {
                        // A size symbol keeps this separate from volume on the rail.
                        g.DrawEllipse(pen,-5.5f,-5.5f,11,11);
                        g.DrawLine(pen,-2.5f,0,2.5f,0);
                        if (Name == "LargerOrb") g.DrawLine(pen,0,-2.5f,0,2.5f);
                    }
                }
                g.Restore(state);
                return;
            }
            if (Image != null)
            {
                int size = Math.Min((ToolFace ? 28 : 19) * DeviceDpi / 96, Math.Min(ClientSize.Width, ClientSize.Height) - 6);
                if (size > 0)
                {
                    var saved = g.Save();
                    if (ToolFace && MotionAllowed)
                    {
                        float lift = HoverEffectVisible ? (float)Math.Sin(Math.PI * hoverProgress) : 0f;
                        float factor = 1f + .07f * lift - .11f * ClickGlow;
                        g.TranslateTransform(ClientSize.Width / 2f, ClientSize.Height / 2f);
                        g.RotateTransform((Name == "Timers" ? -1f : 1f) * (10f * lift + 16f * ClickGlow));
                        g.ScaleTransform(factor,factor);
                        g.TranslateTransform(-ClientSize.Width / 2f, -ClientSize.Height / 2f);
                    }
                    g.DrawImage(Image, (ClientSize.Width - size) / 2, (ClientSize.Height - size) / 2+offset, size, size);
                    g.Restore(saved);
                }
                return;
            }
            var textBounds = ClientRectangle;
            if (WrapLabel) textBounds.Inflate(-3, 0);
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            string label = Text;
            if (CompactLabel != null && TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width > textBounds.Width)
                label = CompactLabel;
            if (GlassIcon && !WrapLabel) textBounds = DrawActionMark(g,label,text,false,offset);
            textBounds.Offset(0,offset);
            if (WrapLabel) flags |= TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            TextRenderer.DrawText(g, label, Font, textBounds, text, flags);
        }

        internal bool GlassIcon { get; set; }

        private Rectangle DrawActionMark(Graphics g, string label, Color text,bool alignEnd=false,int offset=0)
        {
            float scale = DeviceDpi/96f;
            if(alignEnd)scale=Math.Min(scale,Font.Height/18f);
            int available = Width-TextRenderer.MeasureText(g,label,Font,Size.Empty,TextFormatFlags.NoPadding).Width;
            int lead = (int)Math.Ceiling(21*scale);
            if (available < lead+10*scale || Height < 21*scale) return ClientRectangle;
            var state = g.Save();
            g.TranslateTransform((alignEnd ? available-lead : (available-lead)*.5f)+7*scale,Height/2f+offset);
            g.ScaleTransform(scale,scale);
            Color glyphColour = Enabled && (DockShortcut || Quiet || label == "Systems" || label == "Protocols" ||
                label == "Briefing" || label == "Calendar" || label == "Work panel") ? Paper.Note : text;
            using (var pen = new Pen(glyphColour,1.35f) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            {
                switch (label)
                {
                    case "Find":
                        g.DrawEllipse(pen,-6,-6,9,9);
                        g.DrawLine(pen,2,2,6,6);
                        break;
                    case "Copy reply":
                        g.DrawRectangle(pen,-2,-2,8,9);
                        g.DrawLines(pen,new[]{new Point(-5,3),new Point(-6,3),new Point(-6,-6),new Point(2,-6),new Point(2,-5)});
                        break;
                    case "Brave":
                        g.DrawPolygon(pen,new[]{ new Point(0,-7),new Point(6,-5),new Point(5,2),
                            new Point(0,7),new Point(-5,2),new Point(-6,-5) });
                        g.DrawLine(pen,0,-3,0,3);
                        break;
                    case "Teams":
                        g.DrawEllipse(pen,-5,-6,5,5);
                        g.DrawArc(pen,-7,1,9,9,180,180);
                        g.DrawArc(pen,1,-5,4,4,-110,225);
                        g.DrawArc(pen,0,1,7,8,-79,75);
                        break;
                    case "Steam":
                        g.DrawEllipse(pen,0,-6,6,6);
                        g.DrawEllipse(pen,-5,2,4,4);
                        g.DrawLine(pen,-5,3,-8,1);
                        g.DrawLine(pen,-4,2,0,-4);
                        g.DrawLine(pen,-1,4,5,-1);
                        break;
                    case "Audio":
                        for (int i=-2;i<=2;i++) {
                            int h = i==0 ? 7 : Math.Abs(i)==1 ? 4 : 2;
                            g.DrawLine(pen,i*3,-h,i*3,h);
                        }
                        break;
                    case "RAM usage":
                    case "Systems":
                        g.DrawRectangle(pen,-5,-5,10,10);
                        g.DrawRectangle(pen,-2,-2,4,4);
                        for (int i=0;i<4;i++) {
                            g.DrawLine(pen,-2,-7,-2,-5); g.DrawLine(pen,2,-7,2,-5); g.RotateTransform(90);
                        }
                        break;
                    case "Monitor RAM":
                        g.DrawLines(pen,new[]{new Point(-7,0),new Point(-4,0),new Point(-2,-6),
                            new Point(1,6),new Point(3,0),new Point(7,0)});
                        break;
                    case "Open Work":
                        g.DrawLines(pen,new[]{new Point(-1,-5),new Point(-6,-5),new Point(-6,6),
                            new Point(5,6),new Point(5,1)});
                        g.DrawLines(pen,new[]{new Point(1,-6),new Point(6,-6),new Point(6,-1)});
                        g.DrawLine(pen,6,-6,-1,1);
                        break;
                    case "Work panel":
                    case "Protocols":
                        g.DrawRectangle(pen,-6,-5,12,10);
                        if (label=="Work panel") g.DrawLine(pen,-2,-5,-2,5);
                        else {
                            g.DrawLines(pen,new[]{new Point(-4,-2),new Point(-2,0),new Point(-4,2)});
                            g.DrawLine(pen,0,2,3,2);
                        }
                        break;
                    case "Briefing":
                    case "Calendar":
                        g.DrawRectangle(pen,-6,-5,12,11);
                        g.DrawLine(pen,-6,-1,6,-1);
                        g.DrawLine(pen,-3,-7,-3,-3); g.DrawLine(pen,3,-7,3,-3);
                        g.DrawLine(pen,-3,2,-1,2);
                        break;
                    case "Disney+":
                    case "Prime":
                    case "Netflix":
                        g.DrawPolygon(pen,new[]{new Point(-4,-5),new Point(5,0),new Point(-4,5)});
                        break;
                    case "Stop":
                        using (var square = new SolidBrush(text)) g.FillRectangle(square,-4,-4,8,8);
                        break;
                    case "Undo":
                        g.DrawArc(pen,-5,-4,10,9,-100,220);
                        g.DrawLines(pen,new[]{new Point(-1,-7),new Point(-5,-4),new Point(-1,-1)});
                        break;
                    case "Send":
                        g.DrawPolygon(pen,new[]{new Point(-6,-5),new Point(7,0),new Point(-6,5),new Point(-4,0)});
                        g.DrawLine(pen,-4,0,1,0);
                        break;
                    case "Talk":
                        using (var capsule=Glass.Round(new Rectangle(-2,-7,4,9),4)) g.DrawPath(pen,capsule);
                        g.DrawArc(pen,-5,-5,10,10,0,180);
                        g.DrawLine(pen,0,5,0,7);
                        break;
                    case "Tasks":
                        for (int y=-4;y<=4;y+=4) { g.DrawLine(pen,-6,y,-5,y); g.DrawLine(pen,-2,y,6,y); }
                        break;
                    case "Mini-player":
                        g.DrawRectangle(pen,-7,-5,14,10);
                        using (var block = new SolidBrush(text)) g.FillRectangle(block,0,0,5,3);
                        break;
                    case "Read aloud":
                        g.DrawPolygon(pen,new[]{new Point(-6,-2),new Point(-4,-2),new Point(0,-6),new Point(0,6),new Point(-4,2),new Point(-6,2)});
                        g.DrawArc(pen,-4,-4,8,8,-48,96);
                        g.DrawArc(pen,-7,-7,14,14,-45,90);
                        break;
                    default:
                        if (DockShortcut) {
                            for (int i=-5;i<=1;i+=6)
                                for (int j=-5;j<=1;j+=6) g.DrawRectangle(pen,i,j,4,4);
                            break;
                        }
                        g.Restore(state);
                        return ClientRectangle;
                }
            }
            g.Restore(state);
            return new Rectangle(lead,0,Width-lead,Height);
        }
    }
}
