using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

using System.Numerics;
using System.Threading;

using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class EngineeringViewer : Form
    {
        private readonly TreeView parts;
        private readonly EngineeringViewport viewport;
        private readonly TrackBar explode;
        private readonly Button open, reset;
        private readonly Label status, size, separation;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private EngineeringModel model;
        private bool loading;

        internal static void Open(Form owner, bool forge = false)
        {
            foreach (Form window in owner.OwnedForms)
            {
                if (!(window is EngineeringViewer)) continue;
                if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
                window.Activate();
                if (forge) ((EngineeringViewer)window).FullScreen(true);
                return;
            }
            var viewer = new EngineeringViewer();
            viewer.Show(owner);
            if (forge) viewer.FullScreen(true);
        }

        // The readout shares a wrapping toolbar with the project actions.
        // Reserve the widest value in the current font, or dragging the slider
        // past a digit boundary can add a row and move the model under it.
        private sealed class ExplodeCaption : Label
        {
            public override Size GetPreferredSize(Size proposedSize)
            {
                return TextRenderer.MeasureText("Explode 100%", Font);
            }
        }

        internal EngineeringViewer()
        {
            WindowEntrance.Prepare(this);
            Text = RoninIdentity.Display + " · Engineering viewer";
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(930, 590);
            MinimumSize = new Size(690, 430);
            ShowInTaskbar = false;
            bool contrast = SystemInformation.HighContrast;
            var canvas = contrast ? SystemColors.Window : PanelStyle.Canvas;
            var surface = contrast ? SystemColors.Window : PanelStyle.Field;
            var ink = Paper.Ink;
            var muted = Paper.Note;
            BackColor = canvas;
            ForeColor = ink;
            Font = new Font("Segoe UI",9.5f);

            var shell = new TableLayoutPanel { ColumnCount = 1, RowCount = 3, Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12) };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var header = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
            open = MakeButton("Open OBJ…", ink, surface);
            open.Click += delegate { PickMesh(false); };
            reset = MakeButton("Reset view", ink, surface);
            reset.Enabled = false;
            reset.Click += delegate { ResetView(); };
            separation = new ExplodeCaption { Text = "Explode", Margin = new Padding(14, 8, 0, 0), AutoSize = true };
            explode = new AssemblyRail { AccessibleName = "Explode assembly", Minimum = 0, Maximum = 100,
                TickStyle = TickStyle.None, AutoSize = false, Width = 144, Height = 30, Enabled = false };
            bool finger=false;
            explode.Scroll+=delegate {finger=true;};
            explode.ValueChanged += delegate {
                viewport.SetTravel(explode.Value / 100f,finger && !updatingSlider && !reduced);
                finger=false;
                separation.Text = explode.Value == 0 ? "Explode" : "Explode " + explode.Value.ToString(CultureInfo.CurrentCulture) + "%";
            };
            header.Controls.AddRange(new Control[] { open, reset, separation, explode });
            shell.Controls.Add(header, 0, 0);

            // A content-sized row lets the assembly tools extend under the status
            // line at minimum height. The tab owns overflow, not the viewport.
            var workspace = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill };
            workspace.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
            viewport = new EngineeringViewport { Dock = DockStyle.Fill, BackColor = surface, ForeColor = ink,
                Margin = new Padding(0, 8, 8, 8) };
            var sidebar = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Margin = new Padding(2, 8, 0, 8) };
            sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var heading = new Label { Text = "Assembly parts", ForeColor = ink, AutoSize = true,
                AccessibleRole = AccessibleRole.StaticText, Margin = new Padding(0, 0, 0, 6) };
            parts = new TreeView { AccessibleName = "Assembly parts", Dock = DockStyle.Fill, BackColor = surface,
                ForeColor = ink, HideSelection = false, FullRowSelect = true, ShowLines = false,
                BorderStyle = BorderStyle.None, Margin = Padding.Empty };
            parts.AfterSelect += (_, e) => viewport.Selection = e.Node.Tag is int ? (int)e.Node.Tag : -1;
            size = new Label { AccessibleName = "Mesh dimensions", Dock = DockStyle.Fill, AutoSize = true,
                ForeColor = muted, MaximumSize = new Size(220, 0), Margin = new Padding(0, 8, 0, 3) };
            Paper.NativeDetail(parts);
            sidebar.Controls.Add(heading, 0, 0);
            sidebar.Controls.Add(parts, 0, 1);
            sidebar.Controls.Add(size, 0, 2);
            workspace.Controls.Add(viewport, 0, 0);
            workspace.Controls.Add(BuildForge(header, sidebar, surface), 1, 0);
            shell.Controls.Add(workspace, 0, 1);
            status = new Label { AccessibleName = "Engineering viewer status", Dock = DockStyle.Fill,
                AutoSize = true, ForeColor = muted, Text = "Drag to orbit. Shift-drag to pan. Scroll to zoom.",
                Margin = new Padding(0, 3, 0, 0) };
            shell.Controls.Add(status, 0, 2);
            Controls.Add(shell);
            ResumeLayout(true);
            shell.SizeChanged += delegate { status.MaximumSize = new Size(Math.Max(240,shell.ClientSize.Width - shell.Padding.Horizontal - 10),0); };
            Disposed += DisposeViewerLifetime;
        }

        private void DisposeViewerLifetime(object sender, EventArgs args)
        {
            Disposed -= DisposeViewerLifetime;
            lifetime.Cancel();
            lifetime.Dispose();
        }

        private static Button MakeButton(string label, Color ink, Color surface)
        {
            var button = new DesktopButton(surface, SystemColors.GrayText, HermesTheme.Line) {
                Text = label, AccessibleName = label, AutoSize = true, BackColor = surface, ForeColor = ink,
                FlatStyle = FlatStyle.Flat, Padding = new Padding(2), MinimumSize = new Size(64,32), UseVisualStyleBackColor = false
            };
            PanelStyle.Action(button);
            AssistantSettingsDialog.FitAction(button);
            return button;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            MainWindow.ApplyDarkFrame(Handle);
        }

        internal void ShowModel(string displayName, EngineeringModel loaded)
        {
            SetSource(displayName, loaded);
            model = loaded;
            viewport.SetModel(loaded);
            parts.BeginUpdate();
            try
            {
                parts.Nodes.Clear();
                var assembly = parts.Nodes.Add(displayName);
                for (int i = 0; i < model.Parts.Length; i++) assembly.Nodes.Add(model.Parts[i].Name).Tag = i;
                assembly.Expand();
                parts.SelectedNode = assembly;
            }
            finally { parts.EndUpdate(); }
            string counts = string.Format(CultureInfo.CurrentCulture, "{0:N0} {1} · {2:N0} triangles",
                loaded.Parts.Length, loaded.Parts.Length == 1 ? "mesh" : "parts", loaded.TriangleCount);
            size.Text = counts + Environment.NewLine + string.Format(CultureInfo.CurrentCulture,
                "{0:G4} × {1:G4} × {2:G4} mesh units. OBJ does not specify a unit.",
                loaded.Dimensions.X, loaded.Dimensions.Y, loaded.Dimensions.Z);
            reset.Enabled = true;
            explode.Enabled = model.Parts.Length > 1;
            ResetView();
            status.Text = explode.Enabled
                ? "Drag to orbit. Shift-drag to pan. Scroll to zoom. Select a part to highlight it."
                : "One mesh. Drag to orbit, Shift-drag to pan, or scroll to zoom.";
        }

        private void ResetView()
        {
            StopAnimation();
            explode.Value = 0;
            viewport.SetTravel(0,false);
            viewport.ResetView();
        }
    }

    internal sealed class EngineeringViewport : Control
    {
        private struct FaceDepth
        {
            internal int Part;
            internal EngineeringModel.Triangle Triangle;
            internal float Depth;
        }

        private sealed class FarToNear : IComparer<FaceDepth>
        {
            public int Compare(FaceDepth left, FaceDepth right) { return left.Depth.CompareTo(right.Depth); }
        }

        private static readonly FarToNear DepthOrder = new FarToNear();
        private readonly PointF[] points = new PointF[3];
        private EngineeringModel model;
        private Vector3[] projected, offsets;
        private FaceDepth[] faces;
        private float yaw = .62f, pitch = -.36f, zoom = 1f, explode;
        private int selection = -1;
        private PointF pan;
        private Point lastPointer;
        private bool dragging;

        internal EngineeringViewport()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleName = "Engineering model preview";
            AccessibleDescription = "Drag or use arrow keys to orbit. Shift-drag or Shift-arrow to pan. Scroll or use plus and minus to zoom.";
        }

        internal bool Showcase;
        internal float OpeningOrbit;
        private bool automaticAngle = true;
        internal string DemoTitle;
        private Bitmap demoSurface;

        private System.Windows.Forms.Timer follow;
        private float lastTravel,targetTravel;
        private long moved;
        internal void SetTravel(float next,bool smooth)
        {
            if(!smooth || !Visible || !IsHandleCreated || !DesktopButton.SurfaceMotionEnabled)
            {
                if(follow!=null)follow.Stop();
                explode=next;
                Invalidate();
                return;
            }
            if(follow==null)
            {
                follow=new System.Windows.Forms.Timer { Interval=15 };
                follow.Tick+=delegate{
                    float f=Visible && DesktopButton.SurfaceMotionEnabled?SurfaceMotion.Progress(moved,85):1;
                    explode=lastTravel+(targetTravel-lastTravel)*SurfaceMotion.Ease(f);
                    if(f>=1){follow.Stop();explode=targetTravel;}
                    Invalidate();
                };
            }
            lastTravel=explode;targetTravel=next;moved=System.Diagnostics.Stopwatch.GetTimestamp();
            follow.Start();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && follow!=null) { follow.Dispose();follow=null; }
            if (disposing && demoSurface!=null) { demoSurface.Dispose(); demoSurface = null; }
            base.Dispose(disposing);
        }
        internal float Explode
        {
            get { return explode; }
            set { SetTravel(value,false); }
        }

        internal int Selection
        {
            get { return selection; }
            set { selection = value; Invalidate(); }
        }

        internal void ClearModel()
        {
            model = null;
            projected = offsets = null;
            faces = null;
            ResetView();
        }

        internal void SetModel(EngineeringModel value)
        {
            Showcase = false;
            DemoTitle = null;
            model = value;
            projected = new Vector3[value.Positions.Length];
            offsets = new Vector3[value.Parts.Length];
            faces = new FaceDepth[value.TriangleCount];
            selection = -1;
            ResetView();
        }

        internal void ResetView()
        {
            automaticAngle = true;
            OpeningOrbit = 0;
            yaw = .62f;
            pitch = -.36f;
            zoom = 1f;
            pan = PointF.Empty;
            Invalidate();
        }

        internal void Orthographic(string view)
        {
            ResetView();
            automaticAngle = false;
            yaw = view == "side view" ? (float)Math.PI / 2 : 0f;
            pitch = view == "top view" ? (float)Math.PI / 2 : 0f;
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            base.OnPaint(args);
            var graphics = args.Graphics;
            if (model == null)
            {
                TextRenderer.DrawText(graphics, "Open a local OBJ to inspect its assembly.",
                    Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            else
            {
                if (Showcase && automaticAngle)
                {
                    yaw = .98f - .48f*explode - OpeningOrbit;
                    pitch = -.39f + .15f*explode;
                }
                // Match the studio's wider disassembly in interactive previews.
                // Film frames keep using the original split and the OBJ is untouched.
                ProjectAssembly(2.15f);
                var anchor = new PointF(Width * .5f + pan.X, Height * .5f + pan.Y);
                float scale=FitAssembly(ref anchor,Math.Max(1,Width*.87f),
                    Math.Max(1,Showcase ? Height-2*(Font.Height+24) : Height*.82f),zoom);
                if (Showcase)
                {
                    PaintDemo(graphics,anchor,scale);
                }
                else PaintFaces(graphics, anchor, scale);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(ClientRectangle, -3, -3));
        }

        private void ProjectAssembly(float spread=1)
        {
            var rotation = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateRotationX(pitch);
            for (int i = 0; i < projected.Length; i++) projected[i] = Vector3.Transform(model.Positions[i], rotation);
            int current = 0;
            for (int i = 0; i < model.Parts.Length; i++)
            {
                // Reveal the axial layers in sequence during demonstrations.
                // Preserve the exact end poses and the linear inspection rail.
                float part=Showcase && DemoTitle!=null ? PartPose(explode,i,model.Parts.Length) : explode;
                var offset = Vector3.Transform(model.Parts[i].Offset * (part*spread), rotation);
                offsets[i] = offset;
                foreach (var triangle in model.Parts[i].Faces)
                    faces[current++] = new FaceDepth { Part = i, Triangle = triangle, Depth = offset.Z +
                        (projected[triangle.A].Z + projected[triangle.B].Z + projected[triangle.C].Z) / 3f };
            }
            Array.Sort(faces, DepthOrder);
        }

        internal static float PartPose(float separation,int index,int count)
        {
            if(count<2 || separation<=0 || separation>=1)return separation;
            float delay=.16f*index/(count-1);
            return SurfaceMotion.Smooth((separation-delay)/.84f);
        }

        private float FitAssembly(ref PointF anchor,float width,float height,float magnification)
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var face in faces)
            {
                var offset = offsets[face.Part];
                var a=projected[face.Triangle.A]+offset;
                var b=projected[face.Triangle.B]+offset;
                var c=projected[face.Triangle.C]+offset;
                min=Vector3.Min(min,Vector3.Min(a,Vector3.Min(b,c)));
                max=Vector3.Max(max,Vector3.Max(a,Vector3.Max(b,c)));
            }
            float scale=magnification*Math.Min(width/Math.Max(.0001f,max.X-min.X),height/Math.Max(.0001f,max.Y-min.Y));
            anchor.X-=(max.X+min.X)*.5f*scale;
            anchor.Y+=(max.Y+min.Y)*.5f*scale;
            return scale;
        }

        // The presentation uses the same triangles, part offsets and lighting as Inspect.
        internal void DrawAssembly(Graphics graphics, float angle, float tilt, float split, float width, float height)
        {
            yaw=angle; pitch=tilt; explode=split; Showcase=true;
            ProjectAssembly();
            var anchor=PointF.Empty;
            float scale=FitAssembly(ref anchor,width,height,1);
            var state=graphics.Save();
            graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.None;
            var axis=Vector3.Transform(Vector3.UnitX,Matrix4x4.CreateRotationY(yaw)*Matrix4x4.CreateRotationX(pitch));
            using(var bronze=TurnedMetal(HermesTheme.Amber,angle))
            using(var steel=TurnedMetal(Color.FromArgb(180,202,226),angle))
                PaintFaces(graphics,anchor,scale,bronze,steel,axis);
            graphics.Restore(state);
        }

        private void PaintDemo(Graphics g, PointF anchor, float scale)
        {
            if (Width<2 || Height<2) return;
            int samples = (long)Width*Height <= 620000 ? 2 : 1;
            if (samples == 2)
            {
                if (demoSurface == null || demoSurface.Width!=Width*2 || demoSurface.Height!=Height*2)
                {
                    if (demoSurface!=null) demoSurface.Dispose();
                    demoSurface = new Bitmap(Width*2,Height*2,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                }
                using (var image=Graphics.FromImage(demoSurface))
                {
                    image.Clear(BackColor);
                    PaintFaces(image,new PointF(anchor.X*2,anchor.Y*2),scale*2);
                }
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                g.DrawImage(demoSurface,ClientRectangle);
            }
            else PaintFaces(g,anchor,scale);

            Color amber = SystemInformation.HighContrast ? ForeColor : HermesTheme.Amber;
            using (var title = new Font(Font.FontFamily,12,FontStyle.Bold))
                TextRenderer.DrawText(g, DemoTitle, title, new Point(14,10),amber);
            string caption = selection>=0 ? model.Parts[selection].Name :
                string.Format("{0} PARTS    /    {1:0}% EXPLODED",model.Parts.Length,explode*100);
            var notes=new Rectangle(14,10,Math.Max(1,Width-28),Math.Max(1,Height-18));
            int captionWidth=TextRenderer.MeasureText(g,caption,Font).Width;
            string dimensions=string.Format("XYZ    {0:G4} × {1:G4} × {2:G4} mm",model.Dimensions.X,model.Dimensions.Y,model.Dimensions.Z);
            int details=TextRenderer.MeasureText(g,dimensions,Font).Width;
            if(details+captionWidth+20<=notes.Width)
            {
                float reveal=DesktopButton.SurfaceMotionEnabled?SurfaceMotion.Settle(SurfaceMotion.Unit((explode-.24)/.53)):1;
                var area=new Rectangle(notes.Left,notes.Top,details+6,notes.Height);
                area.Offset((int)Math.Round((reveal-1)*10*DeviceDpi/96),0);
                TextRenderer.DrawText(g,dimensions,Font,area,Glass.Mix(ForeColor,amber,(int)(SurfaceMotion.Unit(reveal)*255)),
                    TextFormatFlags.SingleLine|TextFormatFlags.Bottom);
            }
            TextRenderer.DrawText(g,caption,Font,notes,ForeColor,
                TextFormatFlags.Right|TextFormatFlags.SingleLine | TextFormatFlags.Bottom);
        }

        // One strip light across the machined end faces. The barrel still uses
        // its own surface normals, so the moving reflection follows the turn.
        private static LinearGradientBrush TurnedMetal(Color metal, float angle)
        {
            var brush=new LinearGradientBrush(new Rectangle(-242,-200,484,400),metal,metal,33+angle*27);
            var white=Color.White;
            var black=Color.Black;
            brush.InterpolationColors=new ColorBlend {
                Positions=new[]{0f,.24f,.39f,.45f,.49f,.59f,.74f,.88f,1f},
                Colors=new[]{Glass.Mix(black,metal,48),metal,Glass.Mix(metal,white,90),Glass.Mix(metal,white,210),
                    Glass.Mix(metal,white,120),metal,Glass.Mix(black,metal,112),metal,Glass.Mix(black,metal,48)}
            };
            return brush;
        }

        private void PaintFaces(Graphics graphics, PointF anchor, float scale, Brush bronze=null, Brush steel=null, Vector3 axis=default(Vector3))
        {
            var brushes = new SolidBrush[Showcase ? 27 : 24];
            try
            {
                bool contrast = SystemInformation.HighContrast;
                Color main = contrast ? SystemColors.WindowText : HermesTheme.Amber;
                Color highlight = contrast ? SystemColors.Highlight : Showcase ? Color.FromArgb(201,215,228) : HermesTheme.Apricot;
                for (int i = 0; i < 8; i++)
                {
                    var shade = Showcase ? .2f+i*.114f : .42f + i * .08f;
                    brushes[i] = new SolidBrush(Tint(main, BackColor, shade));
                    brushes[8 + i] = new SolidBrush(Tint(highlight, BackColor, shade));
                    brushes[16 + i] = new SolidBrush(Tint(main, BackColor, shade * .47f));
                }
                if (Showcase)
                {
                    brushes[24]=new SolidBrush(Tint(Color.White,main,.65f));
                    brushes[25]=new SolidBrush(Color.White);
                    brushes[26]=new SolidBrush(Tint(main,BackColor,.66f));
                }
                var sun = Vector3.Normalize(new Vector3(-.42f, .52f, 1f));
                foreach (var face in faces)
                {
                    var triangle = face.Triangle;
                    var offset = offsets[face.Part];
                    var first = projected[triangle.A];
                    var second = projected[triangle.B];
                    var third = projected[triangle.C];
                    var normal = Vector3.Cross(second - first, third - first);
                    float length = normal.Length();
                    if (length <= 1e-10f) continue;
                    normal /= length;
                    if (Showcase && normal.Z <= 0f) continue;
                    if (normal.Z < 0f) normal = -normal;
                    int shade = (int)(Math.Max(0f, Math.Min(1f, Vector3.Dot(normal, sun))) * 7f);
                    int palette = selection < 0 ? (Showcase && face.Part%2==1 ? 8 : 0) : face.Part == selection ? 8 : 16;
                    int material = palette+shade;
                    if (Showcase && !contrast)
                    {
                        // A narrow strip light reflected in the turned surfaces.
                        float reflection = Vector3.Dot(normal,new Vector3(.39f,.44f,.81f));
                        if (reflection>.991f || normal.Z<.12f) material=24+palette/8;
                        else if (reflection>.96f) material=palette+7;
                    }
                    points[0] = Project(first + offset, anchor, scale);
                    points[1] = Project(second + offset, anchor, scale);
                    points[2] = Project(third + offset, anchor, scale);
                    bool machined=bronze!=null && !contrast && Math.Abs(Vector3.Dot(normal,axis))>.9999f;
                    graphics.FillPolygon(machined ? (palette==8 ? steel : bronze) : brushes[material],points);
                }
            }
            finally
            {
                foreach (var brush in brushes) if (brush != null) brush.Dispose();
            }
        }

        private static Color Tint(Color colour, Color background, float blend)
        {
            return Color.FromArgb((int)(background.R + (colour.R - background.R) * blend),
                (int)(background.G + (colour.G - background.G) * blend),
                (int)(background.B + (colour.B - background.B) * blend));
        }

        private static PointF Project(Vector3 point, PointF origin, float scale)
        {
            return new PointF(origin.X + point.X * scale, origin.Y - point.Y * scale);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (model == null || e.Button != MouseButtons.Left) return;
            Focus();
            lastPointer = e.Location;
            dragging = true;
            Capture = true;
            Cursor = Cursors.SizeAll;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging || !Capture) return;
            MoveView(e.X - lastPointer.X, e.Y - lastPointer.Y, (ModifierKeys & Keys.Shift) != 0);
            lastPointer = e.Location;
        }

        private void MoveView(int x, int y, bool panning)
        {
            automaticAngle = false;
            if (panning)
                pan = new PointF(Clamp(pan.X + x, Width * 1.5f), Clamp(pan.Y + y, Height * 1.5f));
            else
            {
                yaw = (yaw + x * .012f) % ((float)Math.PI * 2f);
                pitch = Clamp(pitch + y * .012f, 1.54f);
            }
            Invalidate();
        }

        private static float Clamp(float value, float limit) { return Math.Max(-limit, Math.Min(limit, value)); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && dragging) Capture = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture)
            {
                dragging = false;
                Cursor = Cursors.Default;
            }
            base.OnMouseCaptureChanged(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (model != null && e.Delta != 0) ChangeZoom(e.Delta > 0);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (model == null) return;
            switch (e.KeyCode)
            {
                case Keys.Left: MoveView(-10, 0, e.Shift); break;
                case Keys.Right: MoveView(10, 0, e.Shift); break;
                case Keys.Up: MoveView(0, -10, e.Shift); break;
                case Keys.Down: MoveView(0, 10, e.Shift); break;
                case Keys.Add: case Keys.Oemplus: ChangeZoom(true); break;
                case Keys.Subtract: case Keys.OemMinus: ChangeZoom(false); break;
                default: return;
            }
            e.Handled = e.SuppressKeyPress = true;
        }

        private void ChangeZoom(bool closer)
        {
            zoom = Math.Max(.2f, Math.Min(7f, closer ? zoom * 1.13f : zoom / 1.13f));
            Invalidate();
        }
    }
}
