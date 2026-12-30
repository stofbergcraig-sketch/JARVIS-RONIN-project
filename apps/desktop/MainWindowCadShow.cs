using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private EngineeringViewer cadShow;
        private DateTime cadChoiceUntil;

        private bool CadShowAnimating { get { return cadShow != null && !cadShow.IsDisposed && cadShow.Animating; } }

        private void StopCadShow()
        {
            if (cadShow != null && !cadShow.IsDisposed) cadShow.StopAnimation();
        }

        private TopicSearch DemoResearch(string text)
        {
            var subject=ShowingStudio && !ResearchInFront ? studioProduct : reelSubject ?? (cadShow!=null && !cadShow.IsDisposed && cadShow.IsDemo ? cadShow.DemoSubject : studioProduct);
            if(string.IsNullOrEmpty(subject))return null;
            switch (IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd(' ','.','!','?').ToLowerInvariant()))
            {
                case "find a real one": case "find a real example online": case "look for one online":
                case "show me a real one online":case "find me a real one online": case "find a real one online": case "find me one online":
                case "show me a real one": case "find me a real one": case "find one online":
                case "look for a real one": case "can you find me a real one online":
                    return TopicSearch.ForDemo(subject);
                case "research this design": case "research this assembly": case "look up this design":
                case "research the cad demo": case "research this product":
                    // Only a fixed catalogue title is eligible. Never use an open model's file name or annotations.
                    return new TopicSearch { Topic=subject, Present=true };
                default: return null;
            }
        }

        private void OfferCatalogue(CommandSource source)
        {
            cadChoiceUntil = DateTime.UtcNow.AddSeconds(60);
            ReportLocalReply("Try a mechanical pen, a jet engine or a drinks can. Say “Show the model catalogue” for more.",source);
        }

        private void ChooseCatalogueModel(CommandSource source)
        {
            string chosen=null;
            var names=new[]{"Mechanical pen","Aeroplane engine","Drinks can","Camera lens","Ball bearing",
                "Spur gear","Belt pulley","Skate wheel","Cable reel","Yo-yo","LED torch","Electric motor","Speaker driver"}
                .Concat(EngineeringModel.Demo.CatalogueNames).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            using(var form=UtilityWindow("Model catalogue",new Size(480,470)))
            {
                var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=4};
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,126));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
                var title=MakeLabel(form,"Exploded assemblies",15,FontStyle.Bold,Paper.Ink,ContentAlignment.MiddleLeft);
                var filter=new TextBox{AccessibleName="Filter model names or sizes",Dock=DockStyle.Top,
                    BorderStyle=BorderStyle.FixedSingle,MaxLength=64,TabIndex=0,BackColor=surface,ForeColor=ink};
                var list=new ListBox{AccessibleName="Workshop models",IntegralHeight=false,Dock=DockStyle.Fill,TabIndex=1,
                    BackColor=surface,ForeColor=ink,BorderStyle=BorderStyle.None};
                Paper.NativeDetail(list);
                var note=new Label{TextAlign=ContentAlignment.MiddleLeft,ForeColor=subdued,Dock=DockStyle.Fill};
                var open=MakeButton("Show model",true);
                open.TabIndex=2;
                foreach(Control row in new Control[]{title,new SettingsField(filter,true),list})
                {
                    grid.Controls.Add(row,0,grid.Controls.Count);grid.SetColumnSpan(row,2);
                }
                grid.Controls.Add(note,0,3);grid.Controls.Add(open,1,3);
                form.Controls.Add(grid);
                Action update=()=>{
                    string term=filter.Text.Trim();
                    if(term.Equals("jet engine",StringComparison.OrdinalIgnoreCase) || term.Equals("turbofan",StringComparison.OrdinalIgnoreCase))term="aeroplane engine";
                    string[] words=term.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                    list.BeginUpdate();
                    try
                    {
                        list.Items.Clear();
                        foreach(var name in names)
                            if(words.All(s=>name.IndexOf(s,StringComparison.OrdinalIgnoreCase)>=0))list.Items.Add(name);
                        if(list.Items.Count>0)list.SelectedIndex=0;
                    }
                    finally{list.EndUpdate();}
                    open.Enabled=list.Items.Count>0;
                    note.Text=open.Enabled?list.Items.Count+(list.Items.Count==1?" match":" matches")+"  ·  Illustrative sizes in mm":"Try “pen”, “engine” or “M6”.";
                };
                filter.TextChanged+=delegate{update();};
                open.Click+=delegate{chosen=list.SelectedItem as string;if(chosen!=null)form.Close();};
                list.DoubleClick+=delegate{open.PerformClick();};
                form.AcceptButton=open;
                filter.KeyDown+=delegate(object sender,KeyEventArgs args){
                    if(args.KeyCode==Keys.Down && open.Enabled){list.Focus();args.SuppressKeyPress=true;}
                };
                form.Shown+=delegate{filter.Focus();};
                form.KeyPreview=true;
                form.KeyDown+=delegate(object sender,KeyEventArgs args){
                    if(args.KeyCode==Keys.Escape){args.SuppressKeyPress=true;form.Close();}
                };
                update();
                form.ResumeLayout(true);
                form.ShowDialog(this);
            }
            if(chosen==null||closing||IsDisposed)return;
            var demo=EngineeringModel.Demo.Make(chosen.ToLowerInvariant());
            if(demo!=null)BeginInvoke(new Action(()=>{if(!closing&&!IsDisposed)PresentAssembly(demo,source,true);}));
        }

        private bool TryCadShow(string text, CommandSource source, bool choosing)
        {
            if (source != CommandSource.Voice && source != CommandSource.Desktop) return false;
            var existing = cadShow != null && !cadShow.IsDisposed && cadShow.IsDemo ? cadShow : null;
            if (existing != null)
            {
                var words = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).ToLowerInvariant().TrimEnd(' ','.','!','?'));
                if (words == "close the cad demo" || words == "close cad demo")
                {
                    existing.Close();
                    return true;
                }
                if (existing.DemoCommand(words))
                {
                    if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
                    existing.Activate();
                    return true;
                }
            }
            string product;
            bool request = EngineeringModel.Demo.Request(text,out product);
            if (!request)
            {
                if (!choosing) return false;
                product = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd(' ','.','!','?').ToLowerInvariant());
                if (product.StartsWith("a ",StringComparison.Ordinal)) product = product.Substring(2);
                if (product.Length==0) return false;
            }
            var demo = EngineeringModel.Demo.Make(product);
            if (demo!=null) LocalRouting.Note(new RoutePlan(ReplyTier.Direct,"Local engineering viewer · illustrative assembly"));
            if (demo==null && !request) return false;
            Append("You",text,ink);
            workQuestion = null;
            if (demo == null)
            {
                OfferCatalogue(source);
                return true;
            }
            // Never replace the user's existing OBJ, notes, drawing, comparison or unsaved preview.
            if (existing != null && !existing.CanReplayDemo)
            {
                ReportLocalReply("The demo has edits or a file operation in progress. Finish or save your work and close it first.",source);
                return true;
            }
            EndResearch();
            songPicks=null;
            if (existing == null)
            {
                existing = new EngineeringViewer { Icon = Icon, StartPosition = FormStartPosition.Manual };
                var area = Screen.FromControl(this).WorkingArea;
                existing.Size = new Size(Math.Min(area.Width, Math.Max(existing.Width,(int)(area.Width*.72))),
                    Math.Min(area.Height, Math.Max(existing.Height,(int)(area.Height*.78))));
                existing.Location = new Point(area.Left + Math.Max(0,(area.Width-existing.Width)/2),
                    area.Top + Math.Max(0,(area.Height-existing.Height)/2));
                existing.Show(this);
                cadShow = existing;
                existing.AnimationChanged += () => { if(!closing) UpdateActions(); };
                existing.FormClosed += delegate { if (cadShow == existing) cadShow = null; if(!closing) UpdateActions(); };
            }
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Activate();
            existing.PlayDemo(demo, assistant != null && assistant.Preferences.ReduceMotion);
            if (assistant != null) assistant.Engine.ProjectUpdate("Explored the CAD demo · "+demo.Title+".",true);
            ReportLocalReply(demo.Title + " · " + demo.Mesh.Parts.Length + " parts. " + demo.Explanation,
                source);
            return true;
        }
    }

    internal sealed partial class EngineeringViewer
    {
        private Timer demoTimer;
        private Button demoMove, demoExport;
        private readonly Stopwatch demoTime = new Stopwatch();
        private int startValue, endValue;
        private bool reduced, updatingSlider, openingOrbit;
        internal event Action AnimationChanged;
        internal bool Animating { get { return demoTimer.Enabled; } }
        internal bool IsDemo { get; private set; }
        internal string DemoSubject { get; private set; }
        internal bool CanReplayDemo { get { return IsDemo && !loading && !dirty && preview == null && comparison == null &&
            notes.TextLength==0 && project.Drawing==null && project.Items.Count==0; } }

        private Button inspect;
        private Control[] originalHeader;

        private void ToggleInspector(bool show)
        {
            var space = (TableLayoutPanel)viewport.Parent;
            space.SuspendLayout();
            tools.Visible = show;
            space.ColumnStyles[0].Width = show ? 56 : 100;
            space.ColumnStyles[1].Width = show ? 44 : 0;
            viewport.Margin = show ? new Padding(0,8,8,8) : new Padding(0,8,0,8);
            space.ResumeLayout(true);
            foreach(var control in originalHeader) control.Visible=show;
            inspect.Text=show ? "Hide tools" : "Inspect";
        }

        private void SetupDemo(FlowLayoutPanel bar)
        {
            originalHeader=new Control[bar.Controls.Count];
            bar.Controls.CopyTo(originalHeader,0);
            inspect = ActionButton("Inspect",()=>ToggleInspector(!tools.Visible));
            demoMove = ActionButton("Reassemble",()=>AnimateDemo(demoTimer.Enabled ? 100-endValue : explode.Value>0 ? 0 : 100));
            demoExport = ActionButton("Export OBJ…", () => { StopAnimation(); if (IsDemo) SaveMesh(model); });
            inspect.Visible = demoMove.Visible = demoExport.Visible = false;
            bar.Controls.AddRange(new Control[]{demoMove,inspect,demoExport});
            demoTimer = new Timer { Interval = 15 };
            demoTimer.Tick += delegate {
                double duration = openingOrbit ? 3200 : 190+650*Math.Sqrt(Math.Abs(endValue-startValue)/100.0);
                double t = DesktopButton.SurfaceMotionEnabled ? Math.Min(1,demoTime.Elapsed.TotalMilliseconds/duration) : 1;
                // Inspect the assembled form first. Separate the parts as it
                // comes around, then land on the original dimensioned view.
                if (openingOrbit)
                {
                    viewport.OpeningOrbit = t >= 1 ? 0f : (float)(2*Math.PI*SurfaceMotion.Pace(t));
                    viewport.Invalidate();
                }
                double smooth=SurfaceMotion.Pace(openingOrbit ? (t-.50)*2 : t);
                updatingSlider = true;
                try { explode.Value = startValue + (int)Math.Round((endValue-startValue)*smooth); }
                finally { updatingSlider=false; }
                if (t>=1) StopAnimation();
            };
            explode.ValueChanged += delegate { if (!updatingSlider) StopAnimation(); };
            explode.MouseDown += delegate { StopAnimation(); };
            viewport.MouseDown += delegate { StopAnimation(); };
            Disposed += delegate { demoTimer.Dispose(); };
        }

        internal void StopAnimation()
        {
            if (demoTimer==null || IsDisposed || Disposing) return;
            bool active=demoTimer.Enabled;
            demoTimer.Stop();
            if(active && AnimationChanged!=null) AnimationChanged();
            demoTime.Stop();
            demoMove.Text = explode.Value>0 ? "Reassemble" : "Explode";
        }

        private void AnimateDemo(int target, bool orbit=false)
        {
            StopAnimation();
            if (!explode.Enabled || loading || explode.Value==target) return;
            if (preview != null) { status.Text="Discard the size preview first to animate the source."; return; }
            if (reduced || !DesktopButton.SurfaceMotionEnabled)
            {
                explode.Value=target;
                return;
            }
            openingOrbit=orbit;
            startValue=explode.Value;
            endValue=target;
            demoMove.Text=target==0 ? "Explode" : "Reassemble";
            demoTime.Restart();
            demoTimer.Start();
            if(AnimationChanged!=null) AnimationChanged();
        }

        private void EndDemo()
        {
            StopAnimation();
            if (IsDemo)
            {
                ToggleInspector(true);
                Text=FormBorderStyle==FormBorderStyle.None ? RoninIdentity.Display + " · The Forge" : RoninIdentity.Display + " · Engineering viewer";
            }
            DemoSubject=null;
            reduced=false;
            IsDemo=inspect.Visible=demoMove.Visible=demoExport.Visible=false;
        }

        internal void PlayDemo(EngineeringModel.Demo demo, bool reduceMotion)
        {
            ShowModel(demo.Title,demo.Mesh);
            unit.SelectedIndex=1;
            dirty=false;
            tools.SelectedIndex=0;
            reduced=reduceMotion;
            IsDemo=inspect.Visible=demoMove.Visible=demoExport.Visible=true;
            ToggleInspector(false);
            DemoSubject=demo.Title;
            viewport.DemoTitle=demo.Title;
            viewport.Showcase=true;
            size.Text=string.Format("{0} parts   ·   {1:G4} × {2:G4} × {3:G4} mm",model.Parts.Length,
                model.Dimensions.X, model.Dimensions.Y, model.Dimensions.Z);
            Text=RoninIdentity.Display + " · " + demo.Title;
            status.Text=demo.Explanation+"\r\nDrag to orbit   ·   Scroll to zoom   ·   Export saves the assembled mesh";
            AnimateDemo(100,true);
        }

        internal bool DemoCommand(string words)
        {
            if (!IsDemo) return false;
            switch(words)
            {
                case "explode it": case "explode": case "explode assembly": case "explode the assembly":
                case "explode the model": case "take it apart": AnimateDemo(100); return true;
                case "reassemble": case "reassemble it": case "reassemble the model": case "put it back together":
                case "reassemble the assembly": AnimateDemo(0); return true;
                case "stop animation": case "stop the animation": case "pause animation": StopAnimation(); return true;
                default: return false;
            }
        }
    }
}
