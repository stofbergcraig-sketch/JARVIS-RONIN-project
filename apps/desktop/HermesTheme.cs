using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using Hermes.Storage;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal static class HermesTheme
    {
        internal const string AssistantName = RoninIdentity.Display;
        internal const string Expansion = RoninIdentity.Acronym;
        internal static readonly Color Canvas = Color.Black;
        internal const int CornerDiameter = 44;

        [System.Runtime.InteropServices.DllImport("user32.dll",ExactSpelling=true)]
        private static extern uint GetDpiForSystem();

        // TextRenderer builds an HFONT at system DPI. Giving it a monitor-
        // scaled pixel font applies scaling twice on a mixed-DPI desktop.
        internal static Font ScreenFont(string family, float devicePixels, FontStyle style=FontStyle.Regular)
        {
            return new Font(family,Math.Max(1f,devicePixels*72f/Math.Max(96u,GetDpiForSystem())),style,GraphicsUnit.Point);
        }
        // Retain the original palette as data for actual orb art, the picker,
        // icon, transitions and semantic cues. Shell chrome uses Paper.
        internal sealed class Palette
        {
            internal readonly Color Surface, Line, Muted, Accent, Light, Shadow, Edge, Inner, Press, Hover, Glint;
            internal Palette(int surface, int line, int muted, int accent, int light, int shadow,
                int edge, int inner, int press, int hover, int glint)
            {
                Surface = Rgb(surface); Line = Rgb(line); Muted = Rgb(muted);
                Accent = Rgb(accent); Light = Rgb(light); Shadow = Rgb(shadow);
                Edge = Rgb(edge); Inner = Rgb(inner); Press = Rgb(press); Hover = Rgb(hover); Glint = Rgb(glint);
            }

            private static Color Rgb(int rgb) { return Color.FromArgb(255, rgb >> 16, (rgb >> 8) & 255, rgb & 255); }

            internal Color Translate(Color value, Palette next)
            {
                if (value == Surface) return next.Surface;
                if (value == Line) return next.Line;
                if (value == Muted) return next.Muted;
                if (value == Accent) return next.Accent;
                if (value == Light) return next.Light;
                if (value == Shadow) return next.Shadow;
                return value;
            }
        }

        private static readonly Palette Gold = new Palette(0x0E0C0B,0x4D3C27,0xCDBFAC,0xFDA432,0xFFDA8B,0x26190A,
            0x552508,0x230F03,0xE58B1C,0xFFB848,0xFFE8A8);
        private static readonly Palette Classic = new Palette(0x100E0A,0x524321,0xD1C7AC,0xFFB845,0xFFE6A0,0x251805,
            0x4E3005,0x211502,0xE99521,0xFFCE68,0xFFF0BD);
        private static readonly Palette Galaxy = new Palette(0x100B17,0x493263,0xCFC0E5,0xBE8AFF,0xF2BFFF,0x1B082A,
            0x3B126B,0x19082E,0xAC73F4,0xCFA3FF,0xF9DFFF);
        private static readonly Palette Jarvis = new Palette(0x070F16,0x1E475E,0xAFCFE3,0x44CAFF,0xABF3FF,0x031C2C,
            0x003661,0x001928,0x2BA8F4,0x73E1FF,0xC7FBFF);
        private static readonly Palette Aurora = new Palette(0x061311,0x18514C,0xACD7CE,0x4BF0C9,0x87E7FF,0x021E21,
            0x00483F,0x001824,0x28C3B6,0x79FFCB,0xB0F8FF);

        internal static OrbDesign Design { get; private set; }
        // Keep the selected slot separate from the resolved colour. Classic's
        // matching palette remains amber, while an explicit pin adds Triangle.
        internal static OrbDesign? PinnedColour { get; private set; }
        internal static OrbDesign Colour { get; private set; }
        internal static Palette Current { get; private set; }
        static HermesTheme() { Current = Gold; }
        internal static readonly OrbDesign[] Colours = {
            OrbDesign.Gold, OrbDesign.Classic, OrbDesign.Galaxy, OrbDesign.Jarvis, OrbDesign.Aurora
        };

        internal static OrbDesign DefaultColour(OrbDesign design)
        {
            switch (design)
            {
                case OrbDesign.Eclipse: return OrbDesign.Gold;
                case OrbDesign.Prism: return OrbDesign.Galaxy;
                case OrbDesign.Helix: return OrbDesign.Aurora;
                case OrbDesign.Pulsar: return OrbDesign.Jarvis;
                case OrbDesign.Stardust: return OrbDesign.Galaxy;
                default: return design;
            }
        }

        internal static void Select(OrbDesign design, OrbDesign? colour = null)
        {
            Design = design;
            PinnedColour = colour;
            Colour = colour ?? DefaultColour(design);
            Current = ForColour(Colour);
        }

        internal static Palette ForColour(OrbDesign colour)
        {
            return colour == OrbDesign.Galaxy ? Galaxy : colour == OrbDesign.Jarvis ? Jarvis :
                colour == OrbDesign.Aurora ? Aurora : colour == OrbDesign.Classic ? Classic : Gold;
        }
        internal static readonly Color Ink = Color.FromArgb(249, 243, 240);
        internal static Color Surface { get { return Current.Surface; } }
        internal static Color Line { get { return Current.Line; } }
        internal static Color Muted { get { return Current.Muted; } }
        internal static Color Amber { get { return Current.Accent; } }
        internal static Color Apricot { get { return Current.Light; } }
        internal static Color ActionInk { get { return Current.Shadow; } }

        internal static void StyleChoice(ComboBox box)
        {
            if (SystemInformation.HighContrast) return;
            box.BackColor = Paper.Control;
            box.ForeColor = Paper.Ink;
            box.FlatStyle = FlatStyle.Flat;
            box.DrawMode = DrawMode.OwnerDrawFixed;
            int padding = box is SettingsChoice ? 10 : 8;
            box.ItemHeight = box.Font.Height + padding;
            box.FontChanged += delegate { box.ItemHeight = box.Font.Height + padding; };
            box.DrawItem += delegate(object sender, DrawItemEventArgs args) {
                bool active = (args.State & DrawItemState.Selected) != 0;
                using (var fill = new SolidBrush(active ? Paper.Shade(47) : Paper.Control))
                    args.Graphics.FillRectangle(fill, args.Bounds);
                if (args.Index >= 0 && args.Index < box.Items.Count)
                    TextRenderer.DrawText(args.Graphics, box.GetItemText(box.Items[args.Index]), box.Font,
                        Rectangle.Inflate(args.Bounds, -4, 0), Paper.Ink, TextFormatFlags.SingleLine |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                args.DrawFocusRectangle();
            };
        }

        internal static ContextMenuStrip Menu()
        {
            var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, Padding = new Padding(4,6,4,6) };
            if (!SystemInformation.HighContrast)
            {
                menu.BackColor = Paper.Control;
                menu.ForeColor = Paper.Ink;
                menu.Renderer = new MenuRenderer { RoundedEdges = true };
                menu.Opening += delegate { menu.BackColor = Paper.Control; };
            }
            return menu;
        }

        private sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            internal MenuRenderer() : base(new MenuColours()) { }

            private static float MenuScale(ToolStrip menu, Graphics graphics)
            {
                var popup=menu as ContextMenuStrip;
                return (popup!=null && popup.SourceControl!=null ? popup.SourceControl.DeviceDpi : graphics.DpiX)/96f;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                base.OnRenderToolStripBackground(e);
                if (e.ToolStrip.AccessibleName != RoninIdentity.Spoken + " settings") return;
                e.Graphics.Clear(Paper.Card);
                using (var divider = new Pen(Paper.Edge))
                    foreach (ToolStripItem item in e.ToolStrip.Items)
                    {
                        if (!(item is ToolStripLabel)) continue;
                        int start = (int)(MenuScale(e.ToolStrip,e.Graphics)*34) + TextRenderer.MeasureText(item.Text,item.Font).Width + 12, end = e.ToolStrip.Width - 18;
                        int y = item.Bounds.Top + item.Height / 2 + 1;
                        if (start < end) e.Graphics.DrawLine(divider, start, y, end, y);
                    }
            }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {
                if(e.ToolStrip.AccessibleName!=RoninIdentity.Spoken+" settings") base.OnRenderImageMargin(e);
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if(e.ToolStrip.AccessibleName!=RoninIdentity.Spoken+" settings")
                {
                    base.OnRenderMenuItemBackground(e);
                    return;
                }
                if(!e.Item.Enabled || e.Item.Width<8 || e.Item.Height<6)return;
                bool find=e.Item==e.ToolStrip.Items[0];
                if(!e.Item.Selected && !find)return;
                int margin=Math.Max(4,e.Item.Height/8);
                var bounds=new Rectangle(margin,1,Math.Min(e.Item.Width,e.ToolStrip.ClientSize.Width-e.Item.Bounds.Left)-margin*2,e.Item.Height-3);
                var state=e.Graphics.Save();
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(var shape=Glass.Round(bounds,Math.Max(8,bounds.Height/2)))
                using(var fill=new SolidBrush(e.Item.Selected?Glass.Mix(Paper.Control,Paper.Title,36):Paper.Edge))
                using(var outline=new Pen(e.Item.Selected?Glass.Mix(Paper.Edge,Paper.Title,90):Paper.Shade(50)))
                {
                    e.Graphics.FillPath(fill,shape);
                    e.Graphics.DrawPath(outline,shape);
                }
                e.Graphics.Restore(state);
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = e.Item.Selected ? Paper.Ink : Paper.Note;
                base.OnRenderArrow(e);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (e.Item is ToolStripLabel) e.TextColor = Paper.Title;
                else if (e.Item.Selected && e.Item.Enabled) e.TextColor = Paper.Ink;
                if(e.ToolStrip.AccessibleName==RoninIdentity.Spoken+" settings")
                {
                    var item=e.Item as ToolStripMenuItem;
                    bool shortcut=item!=null && !String.IsNullOrEmpty(item.ShortcutKeyDisplayString) && item.ShortcutKeyDisplayString==e.Text;
                    var area=e.TextRectangle;
                    float scale=MenuScale(e.ToolStrip,e.Graphics);
                    int inset=(int)Math.Round((e.Item is ToolStripLabel?15:34)*scale);
                    area.X=inset;
                    area.Width=Math.Max(1,Math.Min(e.Item.Width,e.ToolStrip.Width)-inset-(int)(20*scale));
                    area.Y=0;
                    area.Height=e.Item.Height;
                    e.TextRectangle=area;
                    e.TextFormat=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|
                        (shortcut ? TextFormatFlags.Right : TextFormatFlags.Left);
                    if(shortcut)
                    {
                        e.TextColor=Paper.Note;
                        base.OnRenderItemText(e);
                        return;
                    }
                }
                if (e.Item.Text == "Dream & startup") e.Text = "Dream and startup";
                var symbol = e.Item.Tag as string;
                if (symbol != null && symbol.Length == 1 && e.ToolStrip.AccessibleName == RoninIdentity.Spoken + " settings")
                {
                    using (var icon = new Font("Segoe MDL2 Assets", e.ToolStrip.Font.Size, e.ToolStrip.Font.Unit))
                        TextRenderer.DrawText(e.Graphics, symbol, icon, new Rectangle(5, 0, e.TextRectangle.Left - 8, e.Item.Height),
                            e.Item.Enabled ? (e.Item.Selected ? Paper.Title : Paper.Note) : SystemColors.GrayText,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                }
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var bounds = e.ImageRectangle;
                if(e.ToolStrip.AccessibleName==RoninIdentity.Spoken+" settings")
                {
                    float scale=MenuScale(e.ToolStrip,e.Graphics);
                    int size=Math.Min(e.Item.Height-4,(int)Math.Round(16*scale));
                    bounds=new Rectangle((int)Math.Round(17*scale)-size/2,(e.Item.Height-size)/2,size,size);
                }
                bounds.Inflate(-1, -1);
                PaintCheck(e.Graphics, bounds, 1f, e.Item.Enabled);
            }
        }

        internal static void PaintCheck(Graphics graphics, Rectangle bounds, float progress, bool enabled, bool hover=false)
        {
            if (bounds.Width < 4 || bounds.Height < 4) return;
            progress=Math.Min(1,Math.Max(0,progress));
            var previous = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int corner = Math.Max(2, bounds.Height / 3);
            using (var shape = new GraphicsPath())
            using (var fill = new SolidBrush(enabled ? Glass.Mix(Paper.Control,Paper.Ink,(int)(255*progress)) : Paper.Control))
            using (var border = new Pen(!enabled ? Paper.Shade(93) : hover ? Paper.Ink : Paper.Note))
            {
                shape.AddArc(bounds.Left, bounds.Top, corner, corner, 180, 90);
                shape.AddArc(bounds.Right - corner, bounds.Top, corner, corner, 270, 90);
                shape.AddArc(bounds.Right - corner, bounds.Bottom - corner, corner, corner, 0, 90);
                shape.AddArc(bounds.Left, bounds.Bottom - corner, corner, corner, 90, 90);
                shape.CloseFigure();
                graphics.FillPath(fill, shape);
                graphics.DrawPath(border, shape);
            }
            if (progress > 0)
            {
                using (var stroke = new Pen(enabled ? Paper.Ground : Paper.Note, Math.Max(1.5f, bounds.Height / 8f)))
                {
                    stroke.StartCap = stroke.EndCap = LineCap.Round;
                    stroke.LineJoin = LineJoin.Round;
                    float first=Math.Min(1,progress*3), last=Math.Max(0,(progress*3-1)/2);
                    var a=new PointF(bounds.Left+bounds.Width*.22f,bounds.Top+bounds.Height*.53f);
                    var b=new PointF(a.X+bounds.Width*.21f*first,a.Y+bounds.Height*.19f*first);
                    if(last==0) graphics.DrawLine(stroke,a,b);
                    else graphics.DrawLines(stroke,new[]{a,b,new PointF(b.X+bounds.Width*.35f*last,b.Y-bounds.Height*.42f*last)});
                }
            }
            graphics.SmoothingMode = previous;
        }

        private sealed class MenuColours : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Paper.Control; } }
            public override Color MenuBorder { get { return Paper.Edge; } }
            public override Color MenuItemBorder { get { return Paper.Edge; } }
            public override Color MenuItemSelected { get { return Paper.Shade(45); } }
            public override Color ImageMarginGradientBegin { get { return Paper.Control; } }
            public override Color ImageMarginGradientMiddle { get { return Paper.Control; } }
            public override Color ImageMarginGradientEnd { get { return Paper.Control; } }
            public override Color SeparatorDark { get { return Paper.Edge; } }
            public override Color SeparatorLight { get { return Paper.Control; } }
        }
    }

    internal sealed partial class HermesCheckBox : CheckBox
    {
        internal bool RightSwitch {get;set;}
        internal bool ReturnFace { get; set; }
        private readonly HoverBlend hover;
        private readonly ButtonResponse response;

        internal HermesCheckBox()
        {
            hover=new HoverBlend(this);
            response=new ButtonResponse(this);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            Size size = base.GetPreferredSize(proposedSize);
            return SystemInformation.HighContrast ? size : new Size(size.Width + Scale(7), Math.Max(size.Height, Scale(19)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            var backdrop = Parent as GradientHeader;
            if (backdrop != null)
                backdrop.PaintBackdrop(e.Graphics, ClientRectangle, Location);
            else
                using (var fill = new SolidBrush(BackColor))
                    e.Graphics.FillRectangle(fill, ClientRectangle);
            if (ReturnFace)
            {
                var g = e.Graphics;
                var state = g.Save();
                var colour = over || down ? Color.White : Paper.Ink;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float travel=response.Travel;
                float scale=DeviceDpi/96f*(1+.13f*hover.Amount-.2f*travel);
                g.TranslateTransform(Scale(11),Height / 2f+travel-hover.Amount);
                g.ScaleTransform(scale,scale);
                using (var pen = new Pen(Paper.Note,1.35f) {LineJoin = LineJoin.Round})
                {
                    g.DrawRectangle(pen,-6,-5,12,10);
                    g.DrawLine(pen,-6,-2,6,-2);
                }
                g.Restore(state);
                int left = Scale(22);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(left,0,Math.Max(0,Width-left),Height),colour,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-1,-1));
                return;
            }
            int marker = Math.Min(Scale(14), Height - 2);
            if(RightSwitch)marker=Math.Min(Height-3,Math.Max(9,Font.Height));
            var check = new Rectangle(Padding.Left + 1, (Height - marker) / 2, marker, marker);
            if ((backdrop == null && !SwitchFace) || marker < 7)
            {
                var face=check;
                int inset=(int)Math.Round(response.Travel-hover.Amount);
                face.Inflate(-inset,-inset);
                HermesTheme.PaintCheck(e.Graphics, face, SwitchPosition, Enabled, over || down);
            }
            else
            {
                // The footer and Controls panel use switches. Keep native CheckBox
                // state, shortcuts, and the compact labels at high display scales.
                check.Width = marker + Scale(10);
                if(RightSwitch)
                {
                    check.Width=marker*18/10;
                    check.X=Width-check.Width-2;
                }
                DrawSwitch(e.Graphics,check,marker);
            }
            int start = RightSwitch ? Padding.Left : check.Right + Scale(6);
            int end=RightSwitch ? check.Left-Scale(6) : Width-Padding.Right;
            var label = new Rectangle(start, 0, Math.Max(0, end-start), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, label, Enabled ? Paper.Ink : Paper.Note,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues && Width > 4 && Height > 4)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1));
        }

        private int Scale(int pixels) { return Math.Max(1, pixels * DeviceDpi / 96); }
    }

    internal sealed class GradientHeader : TableLayoutPanel
    {
        internal bool BottomEdge { get; set; }
        internal GradientHeader()
        {
            Margin = Padding.Empty;
            Dock = DockStyle.Fill;
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var bounds = ClientRectangle;
            if (SystemInformation.HighContrast || bounds.Width < 2 || bounds.Height < 2)
            {
                base.OnPaintBackground(e);
                return;
            }
            PaintBackdrop(e.Graphics, bounds, Point.Empty);
        }

        internal void PaintBackdrop(Graphics graphics, Rectangle area, Point offset)
        {
            using(var shade=new SolidBrush(Paper.Ground))graphics.FillRectangle(shade,area);
        }
    }
}
