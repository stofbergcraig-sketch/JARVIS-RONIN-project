using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Hermes.Desktop
{

    // Paint only the closed field. Windows owns the drop-down list, focus,
    // type-ahead, shortcuts, current selection and automation provider.
    internal sealed class SettingsChoice : ComboBox
    {
        private bool over;

        // Windows can shorten a native combo when a scaled font is applied.
        // WinForms may keep the requested height until the next resize. Paint
        // inside the live client, including during that first layout.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct NativeBox { internal int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out NativeBox bounds);
        internal Size FieldSize
        {
            get
            {
                NativeBox bounds;
                if (IsHandleCreated && GetClientRect(Handle, out bounds))
                    return new Size(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
                return ClientSize;
            }
        }

        internal SettingsChoice()
        {
            if (SystemInformation.HighContrast) return;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
        protected override void OnDropDown(EventArgs e) { base.OnDropDown(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var contrast = SystemInformation.HighContrast;
            g.Clear(Parent is SettingsSheet ? Paper.Card : Parent == null ? Paper.Ground : Parent.BackColor);
            Size size = FieldSize;
            if (size.Width < 15 || size.Height < 6) return;
            float u = DeviceDpi / 96f;
            bool active = Focused || DroppedDown;
            var outline = contrast ? SystemColors.WindowText : Paper.Shade(active ? 214 : over && Enabled ? 102 : 57);
            var ink = Enabled ? Paper.Ink : contrast ? SystemColors.GrayText : Paper.Note;
            var bounds = new Rectangle(1, 1, size.Width-3, size.Height-3);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = Glass.Round(bounds, contrast ? 2 : Math.Max(5, (int)(12*u))))
            using (var field = new SolidBrush(contrast ? SystemColors.Window : Paper.Shade(over && Enabled ? 31 : 22)))
            using (var edge = new Pen(outline, Math.Max(1f, (active ? 1.2f : .78f)*u)))
            {
                g.FillPath(field,shape);
                g.DrawPath(edge,shape);
            }
            int padding = Math.Max(4,(int)(10*u));
            var area = new Rectangle(padding, 0, Math.Max(1, size.Width-4*padding), size.Height);
            TextRenderer.DrawText(g,Text,Font,area,ink,TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            using (var pen = new Pen(contrast || active || over ? ink : Paper.Note, Math.Max(1.15f,1.35f*u)) {
                StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round })
            {
                float x=size.Width-15*u, y=size.Height*.5f, a=DroppedDown ? -1.8f*u : 1.8f*u;
                g.DrawLines(pen, new[] { new PointF(x-3.6f*u,y-a),new PointF(x,y+a),new PointF(x+3.6f*u,y-a) });
            }
            if (contrast && Focused) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-3,-3),ink,Paper.Ground);
        }
    }

    // The native edit retains its name, selection, IME and context menu.
    // Only the inset and the focus stroke belong to this non-tab-stop host.
    internal sealed class SettingsField : Panel
    {
        private readonly TextBox edit;
        private readonly bool search;
        internal SettingsField(TextBox field,bool search=false)
        {
            edit=field;
            this.search=search;
            TabStop=false;
            DoubleBuffered=ResizeRedraw=true;
            Dock=DockStyle.Top;
            AutoSize=!edit.Multiline;
            if(edit.Multiline)Height=edit.Height;
            AutoSizeMode=AutoSizeMode.GrowAndShrink;
            if(!SystemInformation.HighContrast)
            {
                edit.BorderStyle=BorderStyle.None;
                edit.BackColor=Paper.Control;
                edit.GotFocus+=FocusChanged;
                edit.LostFocus+=FocusChanged;
                Cursor=Cursors.IBeam;
                Click+=delegate { edit.Focus(); };
            }
            edit.Margin=Padding.Empty;
            edit.Dock=DockStyle.None;
            Controls.Add(edit);
        }

        private void FocusChanged(object sender,EventArgs e){Invalidate();}
        private bool ShowLens {get{return search && !SystemInformation.HighContrast && Width>=edit.Font.Height*5;}}
        public override Size GetPreferredSize(Size size)
        {
            if(edit==null)return base.GetPreferredSize(size);
            if(edit.Multiline)return new Size(1,Height);
            return new Size(1,edit.PreferredHeight+(SystemInformation.HighContrast?0:Math.Max(8,DeviceDpi/8)));
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if(edit==null || edit.Parent!=this || Width<4)return;
            int side=SystemInformation.HighContrast?0:Math.Max(5,DeviceDpi/10);
            int left=side+(ShowLens?edit.Font.Height:0);
            // Keep a native scroll track clear of the rounded edge. Themed
            // edits can draw a second track width during Windows print/preview.
            int right=side;
            if(side>0 && edit.Multiline && Width>=edit.Font.Height*8 &&
                (edit.ScrollBars==ScrollBars.Vertical || edit.ScrollBars==ScrollBars.Both))
                right=Math.Max(side,SystemInformation.VerticalScrollBarWidth+side/3);
            int height=edit.Multiline?Math.Max(1,Height-side*2):edit.PreferredHeight;
            edit.SetBounds(left,Math.Max(0,(Height-height)/2),Math.Max(1,Width-right-left),height);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(SystemInformation.HighContrast || Width<6 || Height<6)return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            float u=DeviceDpi/96f;
            using(var outline=Glass.Round(new Rectangle(1,1,Width-3,Height-3),Math.Max(5,(int)(12*u))))
            using(var field=new SolidBrush(Paper.Control))
            using(var stroke=new Pen(Paper.Shade(edit.Focused?214:57),Math.Max(1f,(edit.Focused?1.2f:.78f)*u)))
            {
                g.FillPath(field,outline);
                g.DrawPath(stroke,outline);
            }
            if(ShowLens)
            {
                float r=Math.Min(Height-5,edit.Font.Height)*.20f;
                float x=DeviceDpi/10f+r, y=Height*.5f-r*.25f;
                using(var pen=new Pen(edit.Focused?Paper.Ink:Paper.Note,Math.Max(1.2f,1.3f*u)){EndCap=LineCap.Round})
                {
                    g.DrawEllipse(pen,x-r,y-r,r*2,r*2);
                    g.DrawLine(pen,x+r*.70f,y+r*.70f,x+r*1.65f,y+r*1.65f);
                }
            }
        }
    }

    // The native tab pages, scrolling, input controls and tab order stay intact.
    // Group the existing rows visually without adding focus stops.
    internal sealed class SettingsSheet : TableLayoutPanel
    {
        private readonly List<Label> headings = new List<Label>();

        internal SettingsSheet()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.AllPaintingInWmPaint, true);
        }

        internal void PrepareRow(Control row)
        {
            var label = row as Label;
            if (label != null && label.Font.Bold)
            {
                label.Margin = new Padding(3, headings.Count == 0 ? 13 : 37, 3, 5);
                headings.Add(label);
            }
            else if (label != null)
            {
                label.ForeColor = Paper.Shade(190);
                if (label.MaximumSize.Width > 0) label.MaximumSize = new Size(590,0);
                label.Margin = new Padding(3, 3, 3, 5);
            }

            var toggle = row as HermesCheckBox;
            if (toggle != null)
            {
                toggle.SwitchFace = toggle.RightSwitch = true;
                toggle.Dock = DockStyle.Top;
                toggle.Margin = new Padding(5, 4, 5, 4);
            }

            if (row is ComboBox) row.Margin = new Padding(5, 4, 5, 5);
            if (row is ListBox || row is TextBoxBase || row is NumericUpDown)
            {
                row.Margin = new Padding(5, 4, 5, 5);
                Paper.NativeDetail(row);
            }
            if (row is ListBox) ((ListBox)row).BorderStyle = BorderStyle.FixedSingle;
            if (row is NumericUpDown) Detail((NumericUpDown)row);
            if (row is Label || row is Panel || row is HermesCheckBox) row.BackColor = Paper.Card;
        }

        // Same selected row in the two keyboard palettes. Leave the listbox
        // in charge of selection, scrolling, type-ahead and focus.
        internal static void SearchRow(DrawItemEventArgs e,bool selected,Color background)
        {
            var g=e.Graphics;
            bool contrast=SystemInformation.HighContrast;
            if(contrast)background=selected?SystemColors.Highlight:SystemColors.Window;
            using(var fill=new SolidBrush(background))g.FillRectangle(fill,e.Bounds);
            if(!selected || contrast || e.Bounds.Height<8 || e.Bounds.Width<12)return;
            var box=Rectangle.Inflate(e.Bounds,-1,-1);
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int unit=Math.Max(1,e.Font.Height/13);
            using(var shape=Glass.Round(box,Math.Min(box.Height/2,12*unit)))
            using(var fill=new SolidBrush(Paper.Shade(39)))
            using(var line=new Pen(Paper.Shade(57),1))
            using(var mark=new Pen(Paper.Ink,Math.Max(2,unit*1.5f)){StartCap=LineCap.Round,EndCap=LineCap.Round})
            {
                g.FillPath(fill,shape);
                g.DrawPath(line,shape);
                g.DrawLine(mark,box.Left+3*unit,box.Top+box.Height*.28f,box.Left+3*unit,box.Bottom-box.Height*.28f);
            }
            g.Restore(state);
        }

        // Keep the existing up-down buttons and keyboard behaviour. Change
        // their face only where the framework exposes a paint event.
        internal static void Detail(NumericUpDown number)
        {
            if (SystemInformation.HighContrast) return;
            number.BorderStyle = BorderStyle.FixedSingle;
            number.TextAlign = HorizontalAlignment.Center;
            foreach (Control part in number.Controls)
            {
                if (part is TextBoxBase) continue;
                part.Paint += delegate(object sender, PaintEventArgs e) {
                    var owner = (Control)sender;
                    if (SystemInformation.HighContrast || owner.Width<6 || owner.Height<8) return;
                    var g = e.Graphics;
                    g.Clear(Paper.Control);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float x = owner.Width*.5f;
                    float d = Math.Min(owner.Height*.115f, owner.Width*.22f);
                    using(var p = new Pen(number.Enabled ? Paper.Ink : Paper.Note, Math.Max(1, d*.45f)){
                        StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round})
                    for (int n=0; n<2; n++)
                    {
                        float y = owner.Height*(n==0 ? .25f : .75f);
                        float offset = n==0 ? d*.5f : -d*.5f;
                        g.DrawLines(p,new[]{new PointF(x-d,y+offset),new PointF(x,y-offset),new PointF(x+d,y+offset)});
                    }
                };
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if (SystemInformation.HighContrast || Width < 8 || headings.Count == 0) return;
            var g = e.Graphics;
            int inset = Math.Max(2, 12 * DeviceDpi / 96);
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var face = new SolidBrush(Paper.Card))
            using (var edge = new Pen(Paper.Edge, Math.Max(1f, DeviceDpi / 125f)))
            for (int i=0; i<headings.Count; ++i)
            {
                int top = Math.Max(1, headings[i].Top - inset);
                int end = i + 1 < headings.Count ? headings[i+1].Top - inset*2 : Height - 2;
                if (end - top < 4 || top > e.ClipRectangle.Bottom || end < e.ClipRectangle.Top) continue;
                var rect = new Rectangle(1, top, Width - 3, end - top);
                using (var outline = Glass.Round(rect, 2 * inset))
                {
                    g.FillPath(face, outline);
                    g.DrawPath(edge, outline);
                }
            }
            g.Restore(state);
        }

        // A stable footer for help and feedback. Keep the original label so a
        // screen reader and keyboard navigation encounter exactly one message.
        internal static void FitStatus(Label status)
        {
            if (SystemInformation.HighContrast) return;
            status.BackColor = Paper.Ground;
            status.ForeColor = Paper.Shade(193);
            status.Padding = new Padding(29, 0, 6, 0);
            status.Paint += delegate(object sender, PaintEventArgs e) {
                if (status.Height < 10 || status.Width < 24) return;
                var g=e.Graphics;
                var state=g.Save();
                g.SmoothingMode=SmoothingMode.AntiAlias;
                float u=status.DeviceDpi/96f;
                using(var line = new Pen(Paper.Edge,Math.Max(1,u*.8f)))
                    g.DrawLine(line,0,1,status.Width,1);
                if (status.Text.Length>0)
                {
                    g.TranslateTransform(13*u,status.Height*.5f);
                    g.ScaleTransform(u,u);
                    using(var pen = new Pen(Paper.Note,1.1f){StartCap=LineCap.Round,EndCap=LineCap.Round})
                    {
                        g.DrawEllipse(pen,-6,-6,12,12);
                        pen.Width=1.45f;
                        g.DrawLine(pen,0,-.5f,0,2.7f);
                        g.DrawLine(pen,0,-2.8f,0,-2.6f);
                    }
                }
                g.Restore(state);
            };
        }
    }
}
