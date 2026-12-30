using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private static readonly string[] OrbCaptions = {
            "Polished rings orbit liquid glass.", "A fine mesh of moving filaments.",
            "A violet marble in a field of stars.", "An iris of counter-rotating dials.",
            "Two curtains of light rise and fall.", "A disc of light bends around the core.",
            "Sixty facets catch the light.", "Twin strands spiral around the marble.",
            "Magnetic loops meet at two bright poles.", "Five spirals of drifting stars."
        };

        // Let the originating menu finish its click (including an accessibility
        // Invoke) before the owned preview starts a modal message loop.
        private bool galleryOpen;
        private void OpenOrbGallery()
        {
            if (galleryOpen || closing || !IsHandleCreated) return;
            galleryOpen = true;
            BeginInvoke(new Action(delegate {
                try { if (!closing && !IsDisposed && Visible) ShowOrbGallery(); }
                finally { galleryOpen = false; }
            }));
        }

        private void ShowOrbGallery()
        {
            core.EndIntro();
            using (var form = UtilityWindow("Orb gallery", new Size(888, 458)))
            {
                form.Name = "OrbGallery";
                var design = core.Design;
                var colour = colourOverride;
                var page = Grid(2, 4);
                page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
                page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
                page.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
                page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                page.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
                page.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
                var hero = new CoreGraphic(HermesTheme.ForColour(OrbDesign.Gold).Accent, border)
                    { Name = "LivePreview", BackColor = BackColor, AccessibleName = "Orb preview" };
                hero.SetActivity(CoreActivity.Idle, assistant != null && assistant.Preferences.ReduceMotion);
                page.Controls.Add(hero,0,0);
                page.SetRowSpan(hero,2);
                var name = MakeLabel(form,"", 17, FontStyle.Bold, ink, ContentAlignment.MiddleCenter);
                var caption = MakeLabel(form,"", 9.5f, FontStyle.Regular, subdued, ContentAlignment.TopCenter);
                var description = Grid(1,2);
                description.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
                description.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
                description.Controls.Add(name,0,0);
                description.Controls.Add(caption,0,1);
                page.Controls.Add(description,0,2);
                page.Controls.Add(MakeLabel(form,"Orb design",12,FontStyle.Bold,ink,ContentAlignment.MiddleLeft),1,0);
                var designs = Grid(5,2);
                for (int i=0; i<5; i++) designs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
                for (int i=0; i<2; i++) designs.RowStyles.Add(new RowStyle(SizeType.Percent,50));
                page.Controls.Add(designs,1,1);
                var palette = Grid(1,2);
                palette.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
                palette.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                palette.Controls.Add(MakeLabel(form,"Interface colour",10,FontStyle.Bold,ink,ContentAlignment.MiddleLeft),0,0);
                var swatches = Grid(6,1);
                palette.Controls.Add(swatches,0,1);
                page.Controls.Add(palette,1,2);
                var actions = Grid(3,1);
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,106));
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,118));
                var apply = MakeButton("Apply",true);
                var cancel = MakeButton("Cancel",false);
                apply.Margin = cancel.Margin = new Padding(4,13,3,3);
                apply.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                actions.Controls.Add(cancel,1,0);
                actions.Controls.Add(apply,2,0);
                var hint = MakeLabel(form,"",9.5f,FontStyle.Regular,subdued,ContentAlignment.MiddleLeft);
                hint.Margin = new Padding(4,10,0,0);
                actions.Controls.Add(hint,0,0);
                page.Controls.Add(actions,1,3);
                form.AcceptButton = apply;
                form.CancelButton = cancel;
                form.Controls.Add(page);

                // One detached renderer supplies all static thumbnails. It never
                // joins the visible control tree or starts a second animation.
                var sample = new CoreGraphic(HermesTheme.ForColour(OrbDesign.Gold).Accent,border) {
                    BackColor = Color.Black, Size = new Size(160,160)
                };
                sample.SetActivity(CoreActivity.Idle,true);
                // Changing colour used to draw all ten designs inside a single
                // click. Prioritise the live hero and selected tile. Each tick
                // refreshes a waiting thumbnail with the latest choice only.
                var previews=new Timer { Interval=15 };
                previews.Tick += delegate {
                    foreach (OrbChoice option in designs.Controls)
                        if (option.RenderPreview()) { option.Invalidate(); return; }
                    previews.Stop();
                };
                form.Disposed += delegate { previews.Dispose(); sample.Dispose(); };
                Action update = delegate {
                    hero.SetDesign(design,colour);
                    name.Text = hero.Triangle ? "Triangle" : StyleNames[(int)design];
                    caption.Text = hero.Triangle ? "Three light rails frame " + StyleNames[(int)design] + "." : OrbCaptions[(int)design];
                    hint.Text = "Try saying \u201cSwitch to " + name.Text + "\u201d";
                    var accentColour = HermesTheme.ForColour(hero.Colour).Accent;
                    if (!SystemInformation.HighContrast)
                    {
                        name.ForeColor = accentColour;
                        ((DesktopButton)apply).PreviewPalette = HermesTheme.ForColour(hero.Colour);
                        apply.Invalidate();
                    }
                    foreach (OrbChoice option in designs.Controls) option.UpdatePreview(sample, colour, accentColour);
                    foreach (OrbChoice option in swatches.Controls) option.UpdatePreview(sample, colour, accentColour);
                    if (!SystemInformation.HighContrast) previews.Start();
                };
                for (int i=0; i<StyleNames.Length; i++)
                {
                    var shape = (OrbDesign)i;
                    var tile = new OrbChoice(StyleNames[i], shape, true) { Checked = design == shape, TabIndex = i };
                    tile.CheckedChanged += delegate { if (tile.Checked) { design = shape; update(); } };
                    designs.Controls.Add(tile,i%5,i/5);
                }
                for (int i=0; i<ColourNames.Length; i++)
                {
                    OrbDesign? choice = i==0 ? null : (OrbDesign?)(i-1);
                    swatches.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/6));
                    var tile = new OrbChoice(i==0 ? "Match" : ColourNames[i],choice,false) {
                        Checked = choice==colour, TabIndex=i, AccessibleName = ColourNames[i] };
                    tile.CheckedChanged += delegate { if (tile.Checked) { colour=choice; update(); } };
                    swatches.Controls.Add(tile,i,0);
                }
                update();
                form.ResumeLayout(true);
                form.Shown += delegate {
                    // Keep the gallery accessible from a tiny floating player near
                    // an edge, including monitors with negative screen coordinates.
                    var area = Screen.FromControl(this).WorkingArea;
                    if (form.Width <= area.Width && form.Height <= area.Height)
                    {
                        form.Bounds = FitWindow(form.Bounds,area);
                        return;
                    }
                    page.Dock = DockStyle.None;
                    form.AutoScroll = true;
                    form.Size = new Size(Math.Min(form.Width,area.Width), Math.Min(form.Height,area.Height));
                    form.Location = new Point(area.X+(area.Width-form.Width)/2,area.Y+(area.Height-form.Height)/2);
                    form.ScrollControlIntoView(designs);
                };
                if (form.ShowDialog(this) == DialogResult.OK) ChooseAppearance(design,colour);
            }
        }
    }

    // Only the large preview animates. Tiles own one static frame and replace
    // it only on a palette change. RadioButton retains native keyboard and UIA.
    internal sealed class OrbChoice : RadioButton
    {
        private readonly OrbDesign? option;
        private readonly bool shape;
        private OrbDesign? rendered;
        private OrbDesign? requested;
        private CoreGraphic renderer;
        private Bitmap picture;
        private Color tint;
        private readonly HoverBlend glow;
        private readonly ButtonResponse press;
        private bool hover;
        private Point pointer;

        internal OrbChoice(string label, OrbDesign? choice, bool isShape)
        {
            Text = AccessibleName = label;
            UseVisualStyleBackColor = false;
            BackColor = SystemInformation.HighContrast ? SystemColors.Window : Color.Black;
            option = choice;
            shape = isShape;
            glow = new HoverBlend(this);
            press = new ButtonResponse(this);
            Dock = DockStyle.Fill;
            Margin = new Padding(3);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }

        internal void UpdatePreview(CoreGraphic sample, OrbDesign? colour, Color accent)
        {
            tint = accent;
            requested = colour;
            renderer = sample;
            if (!shape || Checked || hover || picture==null || rendered==colour)
                Invalidate();
        }

        internal bool RenderPreview()
        {
            if (!shape || IsDisposed || renderer==null || renderer.IsDisposed || SystemInformation.HighContrast ||
                (picture!=null && rendered==requested)) return false;
            renderer.SetDesign(option.Value,requested);
            if (picture==null) picture=new Bitmap(renderer.Width,renderer.Height);
            renderer.DrawToBitmap(picture,renderer.ClientRectangle);
            rendered=requested;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && picture!=null) { picture.Dispose(); picture=null; }
            base.Dispose(disposing);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover=true; Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (pointer == e.Location) return;
            pointer = e.Location;
            if (hover && !SystemInformation.HighContrast) Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast || Width<20 || Height<20) { base.OnPaint(e); return; }
            // Repaints, accessibility captures and immediate rapid switches
            // always see the current tint even before the next scheduled tick.
            RenderPreview();
            var g=e.Graphics;
            // PrintWindow can supply an already populated backing surface.
            // Clear the tile, never the shared parent device context.
            using (var background = new SolidBrush(BackColor)) g.FillRectangle(background,ClientRectangle);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float warmth = DesktopButton.MotionAllowed ? glow.Amount : 0;
            float depth = press.Travel;
            int d=Math.Min(Math.Min(Width,Height)-4,16*DeviceDpi/96);
            var bounds=Rectangle.Inflate(ClientRectangle,-2,-2);
            using(var path=new GraphicsPath())
            using(var outline=new Pen(Checked?tint:hover?HermesTheme.Muted:HermesTheme.Line,Checked?1.7f:1))
            {
                path.AddArc(2,2,d,d,180,90);
                path.AddArc(bounds.Right-d,2,d,d,270,90);
                path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
                path.AddArc(2,bounds.Bottom-d,d,d,90,90);
                path.CloseFigure();
                if (warmth>0)
                {
                    // The highlight eases in and out. Hovering keeps the current
                    // design and the hero is still the only moving preview.
                    using (var light = new PathGradientBrush(path))
                    {
                        light.CenterPoint = new PointF(Math.Max(4, Math.Min(Width-4,pointer.X)),Math.Max(4,Math.Min(Height-4,pointer.Y)));
                        light.CenterColor = Color.FromArgb((int)(96*warmth),tint);
                        light.SurroundColors = new[] { Color.FromArgb((int)(10*warmth),tint) };
                        g.FillPath(light,path);
                    }
                    outline.Color = Checked ? tint : Color.FromArgb((int)(70+175*warmth),tint);
                }
                g.DrawPath(outline,path);
            }
            var label=ClientRectangle;
            if (shape && picture!=null)
            {
                label.Height=Font.Height+10*DeviceDpi/96;
                label.Y=Height-label.Height-2;
                int side=Math.Min(Width-12,label.Top-4);
                if(side>0)
                {
                    int pressed = (int)Math.Round(side*(.028*depth-.022*warmth));
                    side = Math.Max(1,side-2*pressed);
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(picture,(Width-side)/2,4+pressed,side,side);
                }
            }
            else if(option.HasValue)
            {
                int dot=(int)Math.Round((11+warmth*2-depth)*DeviceDpi/96f);
                using(var swatch=new SolidBrush(HermesTheme.ForColour(option.Value).Accent))
                {
                    if (option == OrbDesign.Classic)
                    {
                        TriangleFrame.PaintSwatch(g, swatch, dot, Height / 2f);
                    }
                    else g.FillEllipse(swatch,dot,(Height-dot)/2,dot,dot);
                }
                int inset=22*DeviceDpi/96;
                label.X+=inset; label.Width-=inset;
            }
            TextRenderer.DrawText(g,Text,Font,label,Checked?tint:HermesTheme.Ink,
                TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(bounds,-3,-3),ForeColor,BackColor);
        }
    }
}
