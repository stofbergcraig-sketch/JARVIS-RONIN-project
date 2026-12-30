using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class EngineeringViewer
    {
        private EngineeringProject project = new EngineeringProject();
        private EngineeringModel preview, comparison;
        private TabControl tools;
        private Button full, export;
        private Label comparisonInfo, drawingInfo;
        private TextBox amount, measured, newerMass, notes, expression, part, location, search, reference;
        private ListBox labels, inventory;
        private PictureBox drawing, thumbnail;
        private RectangleF registration;
        private Point? registrationStart;
        private ComboBox projection;
        private ComboBox unit, axis;
        private Color panelColour;
        private Rectangle previousBounds;
        private FormWindowState previousState;
        private bool dirty, replacing;
        private const string PictureFilter = "Local drawings and photos|*.png;*.jpg;*.jpeg;*.bmp";
        private const string ProjectFilter = RoninIdentity.Display + " project (*.forge)|*.forge";
        private const string MeshFilter = "Wavefront OBJ (*.obj)|*.obj";

        private Button ActionButton(string name, Action action)
        {
            var control = MakeButton(name, ForeColor, panelColour);
            control.Click += delegate { action(); };
            return control;
        }

        private TextBox Field(string name, int length = 64, int width = 90)
        {
            return new TextBox { AccessibleName = name, BackColor = panelColour, ForeColor = ForeColor,
                BorderStyle = BorderStyle.FixedSingle, Width = width, MaxLength = length, Margin = new Padding(4, 6, 4, 4) };
        }

        private static Label Caption(string text)
        {
            return new Label { AutoSize = true, Text = text, Margin = new Padding(4, 6, 3, 4), UseMnemonic = false };
        }

        private static ComboBox Options(string name, params string[] values)
        {
            var box = new SettingsChoice { AccessibleName = name, DropDownStyle = ComboBoxStyle.DropDownList, Width = 98 };
            HermesTheme.StyleChoice(box);
            box.Items.AddRange(values);
            box.SelectedIndex = 0;
            return box;
        }

        private static FlowLayoutPanel Row(params Control[] items)
        {
            var row = new FlowLayoutPanel { WrapContents = true, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            row.Controls.AddRange(items);
            return row;
        }

        // Keep the unit and caption with their editor when a narrow tab wraps.
        private static FlowLayoutPanel Pair(string label, Control field)
        {
            var pair = Row(Caption(label), field);
            pair.Dock = DockStyle.None;
            pair.WrapContents = false;
            pair.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            return pair;
        }

        private void Tab(string name, params Control[] rows)
        {
            var page = new TabPage(name) { BackColor = BackColor, ForeColor = ForeColor, Padding = new Padding(6), AutoScroll = true };
            Paper.NativeDetail(page);
            // Only the tab scrolls. A second scrolling panel steals focus
            // from nested fields and can strand a whole row below the fold.
            var grid = new TableLayoutPanel { ColumnCount = 1, RowCount = rows.Length,
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty };
            page.ClientSizeChanged += delegate {
                int height = Math.Max(0, page.ClientSize.Height - page.Padding.Vertical);
                if (grid.MinimumSize.Height != height) grid.MinimumSize = new Size(0, height);
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var row in rows)
            {
                grid.RowStyles.Add(row.AutoSize ? new RowStyle(SizeType.AutoSize) : new RowStyle(SizeType.Percent, 100));
                grid.Controls.Add(row, 0, grid.RowStyles.Count - 1);
            }
            page.Controls.Add(grid);
            tools.TabPages.Add(page);
        }

        private ListBox Choices(string name)
        {
            return new ListBox { AccessibleName = name, Dock = DockStyle.Fill, BackColor = panelColour, ForeColor = ForeColor,
                BorderStyle = BorderStyle.None, IntegralHeight = false, HorizontalScrollbar = true, MinimumSize = new Size(90, 62) };
        }

        private static PictureBox Picture(string name)
        {
            return new PictureBox { AccessibleName = name, SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill,
                MinimumSize = new Size(90, 100) };
        }

        private Control BuildForge(FlowLayoutPanel header, Control sidebar, Color surface)
        {
            panelColour = surface;
            full = ActionButton("Forge  F11", () => FullScreen(FormBorderStyle != FormBorderStyle.None));
            header.Controls.AddRange(new Control[] { full, ActionButton("Open project…", LoadProject), ActionButton("Save project…", SaveProject) });
            tools = SystemInformation.HighContrast ? new TabControl() : new AssistantSettingsDialog.SettingsTabs();
            tools.Dock = DockStyle.Fill;
            tools.Multiline = true;
            tools.AccessibleName = "Forge workbench";
            var assemblyBar = Row(ActionButton("Front", () => SetView("front view")), ActionButton("Side", () => SetView("side view")),
                ActionButton("Top", () => SetView("top view")));
            SetupDemo(header);
            sidebar.MinimumSize = new Size(0, 152);
            Tab("Assembly", sidebar, assemblyBar);
            axis = Options("Mesh dimension", "X · Width", "Y · Height", "Z · Depth");
            unit = Options("Unit of each OBJ", "Unset", "mm", "cm", "m", "in");
            amount = Field("Target size in the source unit");
            measured = Field("Measured mass of original in grams", 12, 70);
            newerMass = Field("Measured mass of revision in grams", 12, 70);
            export = ActionButton("Save OBJ copy…", SavePreview);
            export.Enabled = false;
            amount.TextChanged += delegate { if (preview != null) Revert(); };
            axis.SelectedIndexChanged += delegate { if (preview != null) Revert(); };
            comparisonInfo = Caption("Select a source OBJ and its actual unit.");
            Tab("Dimensions",
                Row(Caption("Both meshes use"), unit),
                Row(axis, amount, ActionButton("Preview", () => Preview(axis.SelectedIndex, amount.Text, unit.Text))),
                Row(export, ActionButton("Discard preview", Revert)),
                Caption("Scale one axis about the centre. Whole mesh, geometry only. Each preview starts from the original."),
                Row(ActionButton("Compare OBJ…", () => PickMesh(true))),
                Row(Pair("Measured g", measured), Pair("→", newerMass)),
                comparisonInfo);
            measured.TextChanged += delegate { UpdateComparison(); };
            newerMass.TextChanged += delegate { UpdateComparison(); };
            unit.SelectedIndexChanged += delegate {
                if (replacing) return;
                Revert();
                project.Unit = unit.Text;
                dirty = true;
                UpdateComparison();
            };

            drawing = Picture("Reference drawing");
            labels = Choices("OCR candidates, verify against the highlighted area");
            labels.SelectedIndexChanged += delegate { drawing.Invalidate(); };
            drawing.Paint += DrawRegion;
            drawingInfo = Caption("Check the drawing against the model on the left.");
            projection = Options("Reference projection", "Front", "Side", "Top");
            projection.SelectedIndexChanged += delegate { ClearOverlay(); };
            drawing.MouseDown += delegate(object sender, MouseEventArgs e) {
                ClearOverlay();
                if (e.Button == MouseButtons.Left && drawing.Image != null && model != null)
                    registrationStart = e.Location;
            };
            drawing.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (registrationStart.HasValue && e.Button == MouseButtons.Left)
                    RegisterView(registrationStart.Value,e.Location);
            };
            drawing.MouseUp += delegate(object sender, MouseEventArgs e) {
                if (registrationStart.HasValue && e.Button == MouseButtons.Left)
                {
                    RegisterView(registrationStart.Value,e.Location);
                    registrationStart = null;
                    if (!registration.IsEmpty)
                    {
                        SetView(projection.Text.ToLowerInvariant() + " view");
                        status.Text = projection.Text + " · mesh aligned by width. Inspect the silhouette, not absolute scale. Right-click to clear.";
                    }
                }
            };
            var direction = Options("Overall drawing span", "Width", "Height");
            reference = Field("Verified drawing length with unit", 25, 98);
            Tab("Drawing", Row(ActionButton("Add drawing…", () => PickPicture(true)), ActionButton("Read labels", Recognise)),
                drawing, drawingInfo, labels,
                Row(Pair("View", projection), ActionButton("Align view", () => SetView(projection.Text.ToLowerInvariant() + " view"))),
                Caption("Drag around a view to overlay the mesh by width. Right-click to clear."),
                Caption("Check a verified overall span with units, e.g. 12 mm."),
                Row(direction, reference, ActionButton("Compare span", () => {
                    if (project.Drawing == null) { status.Text = "Add a drawing to compare."; return; }
                    try
                    {
                        string report = EngineeringMeasures.CheckProjection(preview ?? model, unit.Text, projection.Text,
                            direction.SelectedIndex == 1, reference.Text, project.DrawingName + " vs " + project.ModelName +
                            (preview != null ? " (preview)" : ""));
                        SetView(projection.Text.ToLowerInvariant() + " view");
                        status.Text = report;
                    }
                    catch (InvalidDataException error) { status.Text = error.Message; }
                })));

            notes = Field("Project decisions, units, assumptions and calculations", 32000);
            notes.Multiline = true;
            notes.AutoSize = false;
            notes.Dock = DockStyle.Fill;
            notes.ScrollBars = ScrollBars.Vertical;
            Paper.NativeDetail(notes);
            notes.MinimumSize = new Size(100, 96);
            notes.TextChanged += delegate { if (!replacing) dirty = true; };
            expression = Field("Arithmetic expression", 120, 155);
            Tab("Notebook", Caption("Decisions, assumptions and calculations"), notes,
                Row(expression, ActionButton("Calculate", Calculate)),
                Caption("Arithmetic is unitless. Include units and assumptions in your notes."),
                Caption("Save project stores the original mesh, drawing, notes and inventory for this Windows user. Export edits separately."));

            part = Field("Part name", 64, 120);
            location = Field("Drawer or box", 64, 120);
            search = Field("Filter by part or storage location", 64, 145);
            inventory = Choices("Parts in this project");
            thumbnail = Picture("Attached part photo");
            search.TextChanged += delegate { FilterInventory(); };
            inventory.SelectedIndexChanged += delegate { ShowItem(); };
            Tab("Parts", Row(Pair("Part", part), Pair("Box", location)),
                Row(ActionButton("Add photo…", () => PickPicture(false)), ActionButton("Remove entry", RemoveItem)),
                Row(Caption("Find"), search), inventory, thumbnail);
            Disposed += delegate { SetImage(drawing, null); SetImage(thumbnail, null); };
            FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (args.CloseReason == CloseReason.UserClosing && !CanReplace()) args.Cancel = true;
            };
            return tools;
        }

        private bool CanReplace()
        {
            return (!dirty && preview == null) || MessageBox.Show(this,
                "Discard unsaved project changes and any OBJ preview?", "Forge", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        internal void FullScreen(bool enabled)
        {
            if (enabled == (FormBorderStyle == FormBorderStyle.None)) return;
            if (enabled)
            {
                previousState = WindowState;
                previousBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var screen = Screen.FromControl(this);
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = screen.Bounds;
                full.Text = "Exit Forge  Esc";
                Text = RoninIdentity.Display + " · The Forge";
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = previousBounds;
                WindowState = previousState;
                full.Text = "Forge  F11";
                Text = RoninIdentity.Display + " · Engineering viewer";
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.F11 || (key == Keys.Escape && FormBorderStyle == FormBorderStyle.None))
            {
                FullScreen(FormBorderStyle != FormBorderStyle.None);
                return true;
            }
            if (key == Keys.Escape && !(ActiveControl is ComboBox && ((ComboBox)ActiveControl).DroppedDown))
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        private void SetView(string orientation)
        {
            StopAnimation();
            explode.Value = 0;
            viewport.Orthographic(orientation);
            status.Text = orientation + " · compare only corresponding drawing projections.";
        }

        private void SetSource(string name, EngineeringModel loaded)
        {
            EndDemo();
            ClearOverlay();
            project.ModelName = name;
            project.Source = loaded;
            preview = comparison = null;
            export.Enabled = false;
            measured.Clear();
            newerMass.Clear();
            if (!replacing)
            {
                dirty = true;
                unit.SelectedIndex = 0;
                project.Unit = unit.Text;
            }
            UpdateComparison();
        }

        internal void Preview(int dimension, string numeric, string requestedUnit)
        {
            StopAnimation();
            tools.SelectedIndex = 1;
            if (model == null) { status.Text = "Open an OBJ before previewing changes."; return; }
            Revert();
            float value;
            if (!float.TryParse(numeric, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
            {
                status.Text = "Enter a positive length using a decimal point.";
                return;
            }
            try
            {
                float target = EngineeringMeasures.ConvertLength(value, requestedUnit, unit.Text);
                var next = model.Resize(dimension, target);
                axis.SelectedIndex = dimension;
                amount.Text = target.ToString("G7", CultureInfo.InvariantCulture);
                preview = next;
                export.Enabled = true;
                explode.Value = 0;
                viewport.SetModel(preview);
                drawing.Invalidate();
                UpdateComparison();
                status.Text = "Preview only · " + axis.Text + " → " + amount.Text + " " + unit.Text + ". The original is unchanged.";
            }
            catch (InvalidDataException error) { status.Text = error.Message; }
        }

        private void Revert()
        {
            if (preview == null && comparison == null) return;
            preview = comparison = null;
            export.Enabled = false;
            viewport.SetModel(model);
            drawing.Invalidate();
            ResetView();
            parts.SelectedNode = parts.Nodes[0];
            measured.Clear();
            newerMass.Clear();
            UpdateComparison();
            status.Text = "Showing the original mesh.";
        }

        private static decimal? Grams(string value)
        {
            decimal result;
            return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result) &&
                result > 0 ? result : (decimal?)null;
        }

        private void UpdateComparison()
        {
            var other = preview ?? comparison;
            if (project.Source == null) comparisonInfo.Text = "Open an OBJ to measure it.";
            else if (other == null) comparisonInfo.Text = "Original   " + project.Source.Dimensions.ToString("G5") + " mesh units.";
            else comparisonInfo.Text = project.Source.Compare(other, unit.SelectedIndex > 0 ? unit.Text : "mesh units",
                Grams(measured.Text), Grams(newerMass.Text));
        }

        private void Calculate()
        {
            var text = expression.Text.Trim();
            var request = new CommandRequest(Guid.NewGuid(), CommandSource.Desktop, CommandScope.LocalSystem, text,
                CultureInfo.GetCultureInfo("en-GB"));
            var result = Calculator.TryCalculate(request, text, null);
            if (result == null || result.State != TurnState.Complete)
            {
                status.Text = result == null ? "Enter an arithmetic expression such as (25 + 5) / 2." : result.Message;
                return;
            }
            if (notes.TextLength + text.Length + result.Message.Length + 10 > notes.MaxLength)
            {
                status.Text = "The notebook is full. Save this project first.";
                return;
            }
            notes.AppendText((notes.TextLength > 0 ? "\r\n" : "") + text + " = " + result.Message);
            expression.Clear();
            status.Text = "Result added to the notebook. Quantities are unitless.";
        }

        private string Pick(string title, string filter, bool save)
        {
            if (loading) return null;
            using (FileDialog dialog = save ? (FileDialog)new SaveFileDialog { OverwritePrompt = false, AddExtension = true } :
                new OpenFileDialog { CheckFileExists = true, Multiselect = false })
            {
                dialog.Title = title;
                dialog.Filter = filter;
                dialog.RestoreDirectory = true;
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
            }
        }

        private async void Work<T>(string progress, Func<CancellationToken, T> read, Action<T> show)
        {
            if (loading || IsDisposed) return;
            var token = lifetime.Token;
            loading = true;
            tools.Enabled = open.Enabled = false;
            status.Text = progress;
            try
            {
                var result = await Task.Run(() => read(token), token);
                if (!token.IsCancellationRequested) show(result);
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                if (error is InvalidDataException) status.Text = error.Message;
                else if (error is System.Security.Cryptography.CryptographicException)
                    status.Text = "Open a valid project saved under this Windows account.";
                else if (error is System.Runtime.InteropServices.COMException || error is TimeoutException)
                    status.Text = "Windows could not read these labels. Check the image and installed OCR language.";
                else if (error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is System.ComponentModel.Win32Exception || error is System.Security.SecurityException || error is NotSupportedException)
                    status.Text = "The file is unavailable. Choose a local fixed drive and a supported file.";
                else throw;
            }
            finally
            {
                loading = false;
                if (!token.IsCancellationRequested) tools.Enabled = open.Enabled = true;
            }
        }

        private void PickMesh(bool compare)
        {
            if (compare && model == null) { status.Text = "Open the source OBJ first."; return; }
            string path = Pick(compare ? "Select another OBJ with the same units and axes" : "Open a local OBJ", MeshFilter, false);
            if (path == null) return;
            if (preview != null && MessageBox.Show(this, "Discard the current preview?", "Forge", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Work("Reading local geometry…", token => {
                using (var pinned = new LocalPaths(path, false)) return EngineeringModel.ReadObj(pinned.Pathname, token);
            }, loaded => {
                if (compare)
                {
                    Revert();
                    comparison = loaded;
                    UpdateComparison();
                    status.Text = "Original at left · compared with " + Path.GetFileName(path) + ". Assumes the same units and axes.";
                }
                else
                {
                    ShowModel(Path.GetFileName(path), loaded);
                    tools.SelectedIndex = 0;
                }
            });
        }

        private void SavePreview()
        {
            if (preview == null || loading) return;
            var snapshot = preview;
            if (MessageBox.Show(this, "Save this preview as a new triangulated OBJ? Only vertices, faces and object names are exported.\r\n\r\n" +
                model.Compare(snapshot, unit.Text, null, null), "Confirm mesh copy", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            SaveMesh(snapshot);
        }

        private void SaveMesh(EngineeringModel snapshot)
        {
            string path = Pick("Choose an unused OBJ name", MeshFilter, true);
            if (path == null) return;
            Work("Verifying mesh…", token => {
                var obj = snapshot.TriangulatedObj();
                using (var input = new StringReader(obj))
                {
                    var check = EngineeringModel.ReadObj(input, token);
                    if (check.Parts.Length != snapshot.Parts.Length || check.TriangleCount != snapshot.TriangleCount ||
                        check.Dimensions != snapshot.Dimensions) throw new InvalidDataException("The exported geometry failed validation.");
                }
                token.ThrowIfCancellationRequested();
                EngineeringProject.WriteNew(path, ".obj", Encoding.UTF8.GetBytes(obj));
                return Path.GetFileName(path);
            }, name => status.Text = "Saved mesh copy · " + name);
        }

        private void SaveProject()
        {
            string file = Pick("Save a new encrypted project for this Windows user", ProjectFilter, true);
            if (file == null) return;
            project.Notes = notes.Text;
            Work("Saving project…", token => {
                var bytes = project.Pack();
                token.ThrowIfCancellationRequested();
                EngineeringProject.WriteNew(file, ".forge", bytes);
                return Path.GetFileName(file);
            }, name => { dirty = false; status.Text = "Saved " + name + " · OBJ previews and comparison files are separate."; });
        }

        private void LoadProject()
        {
            if (loading || !CanReplace()) return;
            string path = Pick("Open an encrypted project", ProjectFilter, false);
            if (path == null) return;
            Work("Reading project…", token => EngineeringProject.Load(path, token), loaded => {
                replacing = true;
                try
                {
                    project = loaded;
                    unit.SelectedIndex = Math.Max(0, unit.Items.IndexOf(project.Unit));
                    if (project.Source != null) ShowModel(project.ModelName, project.Source);
                    else
                    {
                        model = null;
                        SetSource("", null);
                        parts.Nodes.Clear();
                        size.Text = "";
                        explode.Enabled = reset.Enabled = false;
                        explode.Value = 0;
                        viewport.ClearModel();
                    }
                    notes.Text = project.Notes;
                    ShowDrawing();
                    search.Clear();
                    FilterInventory();
                    dirty = false;
                    status.Text = "Opened " + Path.GetFileName(path) + " · original mesh and project notes.";
                }
                finally { replacing = false; }
            });
        }

        private void PickPicture(bool isDrawing)
        {
            if (!isDrawing && (String.IsNullOrWhiteSpace(part.Text) || String.IsNullOrWhiteSpace(location.Text) ||
                project.Items.Count >= EngineeringProject.MaxItems))
            {
                status.Text = "Provide the part name and location. Each project holds up to 60 parts.";
                return;
            }
            string path = Pick(isDrawing ? "Choose a reference drawing" : "Choose a part photograph", PictureFilter, false);
            if (path == null) return;
            Work("Reading local image…", token => EngineeringProject.Picture(path, isDrawing, token), bytes => {
                if (isDrawing)
                {
                    project.Drawing = bytes;
                    project.DrawingName = Path.GetFileName(path);
                    ShowDrawing();
                }
                else
                {
                    project.Items.Add(new EngineeringProject.Item { Name = part.Text.Trim(), Location = location.Text.Trim(), Photo = bytes });
                    part.Clear();
                    location.Clear();
                    search.Clear();
                    FilterInventory();
                    inventory.SelectedIndex = inventory.Items.Count - 1;
                }
                dirty = true;
                status.Text = "Added to this project. Save project to keep the change.";
            });
        }

        private void ShowDrawing()
        {
            ClearOverlay();
            reference.Clear();
            SetImage(drawing, EngineeringProject.Decode(project.Drawing));
            labels.Items.Clear();
            drawingInfo.Text = project.Drawing == null ? "Choose a drawing to compare." : project.DrawingName + " · Read labels to inspect dimensions.";
        }

        private void Recognise()
        {
            var image = project.Drawing;
            if (image == null) { status.Text = "Add a reference drawing first."; return; }
            Work("Reading drawing labels locally…", token => EngineeringProject.ReadCallouts(image, token).GetAwaiter().GetResult(),
                result => {
                    labels.Items.Clear();
                    foreach (var label in result) labels.Items.Add(label);
                    if (labels.Items.Count > 0) labels.SelectedIndex = 0;
                    drawingInfo.Text = "Windows OCR · " + result.Count + " candidates. Confidence unavailable.";
                    status.Text = "Select a candidate to highlight its line. Verify every digit, unit and tolerance on the drawing.";
                });
        }

        private void ClearOverlay()
        {
            registration = RectangleF.Empty;
            registrationStart = null;
            drawing.Invalidate();
        }

        private RectangleF DrawingBounds()
        {
            var pic = drawing.Image;
            float scale = Math.Min((float)drawing.ClientSize.Width / pic.Width, (float)drawing.ClientSize.Height / pic.Height);
            return new RectangleF((drawing.ClientSize.Width - pic.Width * scale) / 2,
                (drawing.ClientSize.Height - pic.Height * scale) / 2,pic.Width * scale,pic.Height * scale);
        }

        private void RegisterView(Point a, Point b)
        {
            var frame = DrawingBounds();
            var box = RectangleF.Intersect(frame, new RectangleF(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),
                Math.Abs(a.X-b.X),Math.Abs(a.Y-b.Y)));
            registration = box.Width < 10 || box.Height < 10 ? RectangleF.Empty :
                new RectangleF((box.X-frame.X)/frame.Width,(box.Y-frame.Y)/frame.Height,
                    box.Width/frame.Width,box.Height/frame.Height);
            drawing.Invalidate();
        }

        internal static bool PaintReference(Graphics g, RectangleF box, EngineeringModel mesh, string view)
        {
            // The user registers the bounding rectangle, never a physical length.
            // Preserve aspect ratio and top alignment so a height mismatch stays visible.
            float span = Math.Max(mesh.Dimensions.X,Math.Max(mesh.Dimensions.Y,mesh.Dimensions.Z));
            float width = view == "Side" ? mesh.Dimensions.Z : mesh.Dimensions.X;
            float height = view == "Top" ? mesh.Dimensions.Z : mesh.Dimensions.Y;
            if (width <= 0 || height <= 0 || height / width > 1000) return false;
            float scale = box.Width * span / width;
            var points = new PointF[mesh.Positions.Length];
            for (int i=0;i<points.Length;i++)
            {
                var v = mesh.Positions[i];
                points[i] = new PointF(box.X + box.Width/2 + (view == "Side" ? v.Z : v.X) * scale,
                    box.Y + box.Width * height / width / 2 + (view == "Top" ? v.Z : -v.Y) * scale);
            }
            var face = new PointF[3];
            using (var ink = new SolidBrush(Color.FromArgb(75,Color.DeepSkyBlue)))
                foreach (var part in mesh.Parts)
                    foreach (var tri in part.Faces)
                    {
                        face[0] = points[tri.A]; face[1] = points[tri.B]; face[2] = points[tri.C];
                        g.FillPolygon(ink,face);
                    }
            return true;
        }

        private void DrawRegion(object sender, PaintEventArgs e)
        {
            var selected = labels.SelectedItem as EngineeringProject.Callout;
            var pic = drawing.Image;
            if (pic == null) return;
            if (!registration.IsEmpty && model != null)
            {
                var frame = DrawingBounds();
                var box = new RectangleF(frame.X + registration.X * frame.Width,frame.Y + registration.Y * frame.Height,
                    registration.Width * frame.Width, registration.Height * frame.Height);
                if (!registrationStart.HasValue && !PaintReference(e.Graphics, box, preview ?? model, projection.Text))
                    e.Graphics.DrawString("No usable area. Choose another view.",Font,Brushes.OrangeRed,box.Location);
                e.Graphics.DrawRectangle(Pens.OrangeRed, Rectangle.Round(box));
            }
            if (selected == null) return;
            var r = selected.Region;
            float scale = Math.Min((float)drawing.ClientSize.Width / pic.Width, (float)drawing.ClientSize.Height / pic.Height);
            var bounds = new RectangleF((drawing.ClientSize.Width - pic.Width * scale) * .5f + scale * r.X,
                (drawing.ClientSize.Height - pic.Height * scale) * .5f + scale * r.Y, scale * r.Width, scale * r.Height);
            bounds.Inflate(3, 3);
            using (var pen = new Pen(SystemInformation.HighContrast ? SystemColors.Highlight : HermesTheme.Amber, 2))
                e.Graphics.DrawRectangle(pen, Rectangle.Round(bounds));
        }

        private static void SetImage(PictureBox box, Image next)
        {
            var old = box.Image;
            box.Image = next;
            if (old != null) old.Dispose();
        }

        private void ShowItem()
        {
            var item = inventory.SelectedItem as EngineeringProject.Item;
            SetImage(thumbnail, item == null ? null : EngineeringProject.Decode(item.Photo));
        }

        private void FilterInventory()
        {
            inventory.Items.Clear();
            foreach (var item in project.Items)
                if (item.ToString().IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) inventory.Items.Add(item);
            if (inventory.Items.Count > 0) inventory.SelectedIndex = 0;
            else ShowItem();
        }

        private void RemoveItem()
        {
            var item = inventory.SelectedItem as EngineeringProject.Item;
            if (item == null) return;
            project.Items.Remove(item);
            dirty = true;
            FilterInventory();
            status.Text = "Entry removed from this project. The original photo is unchanged.";
        }

        internal bool TryCommand(string phrase)
        {
            int dimension;
            float target;
            string requestedUnit;
            if (EngineeringMeasures.PreviewCommand(phrase, out dimension, out target, out requestedUnit))
            {
                if (!loading) Preview(dimension, target.ToString(CultureInfo.InvariantCulture), requestedUnit);
                return true;
            }
            switch (phrase)
            {
                case "explode assembly": case "explode the assembly": case "explode": case "explode it":
                    if (explode.Enabled) AnimateDemo(100);
                    else status.Text = "Explode requires more than one named part.";
                    break;
                case "reassemble": case "reassemble it": case "reassemble the assembly": case "put it back together":
                    if(!explode.Enabled)return false;
                    AnimateDemo(0);break;
                case "stop animation":case "pause animation":
                    if(!Animating)return false;
                    StopAnimation();break;
                case "reset view": case "reset assembly": ResetView(); break;
                case "front view": case "side view": case "top view": SetView(phrase); break;
                case "exit forge": case "exit the forge": FullScreen(false); break;
                case "discard preview": if (!loading) Revert(); break;
                default: return false;
            }
            return true;
        }
    }
}
