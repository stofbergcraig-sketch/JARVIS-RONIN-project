using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    // Modeless, so the owner can keep a checklist open while using the main
    // window. Only the selected page is alive. Leaving a page tears down
    // its subscriptions, pending previews and timers.
    internal sealed class PersonalDesk : Form
    {
        private readonly ListBox navigation;
        private readonly SettingsChoice jump;
        private readonly Panel host;
        private readonly Action<PersonalTool,ToolSheet> show;
        private readonly TableLayoutPanel body;
        private readonly Label heading;
        private readonly Font titleFont, sectionFont;
        private readonly Label title;
        private ToolSheet current;
        private bool narrow;
        internal PersonalTool Page { get { return ((PersonalToolInfo)navigation.SelectedItem).Key; } }
        internal ToolSheet Current { get { return current; } }

        internal PersonalDesk(Action<PersonalTool,ToolSheet> populate,PersonalTool page)
        {
            show=populate;
            SuspendLayout();
            PlannerStyle.Window(this,"Personal tools",new Size(982,726),new Size(520,430));
            titleFont=new Font("Segoe UI Semibold",18,FontStyle.Regular);
            sectionFont=new Font("Segoe UI Semibold",9,FontStyle.Regular);
            body=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Padding=new Padding(12) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,224));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,68));
            body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            navigation=new ListBox { AccessibleName="Personal tools", Dock=DockStyle.Fill,
                BorderStyle=BorderStyle.None, IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,
                Margin=new Padding(0,4,12,2),BackColor=Paper.Card,ForeColor=Paper.Ink,ItemHeight=31 };
            navigation.Items.AddRange(PersonalToolInfo.All);
            Paper.NativeDetail(navigation);
            navigation.DrawItem+=DrawNavigation;
            jump=new SettingsChoice { AccessibleName="Switch personal tool",DropDownStyle=ComboBoxStyle.DropDownList,
                Anchor=AnchorStyles.Left|AnchorStyles.Right,Visible=false,MaxDropDownItems=11 };
            PlannerStyle.Field(jump);
            jump.Items.AddRange(PersonalToolInfo.All);
            navigation.SelectedIndexChanged+=delegate {jump.SelectedIndex=navigation.SelectedIndex;Change();};
            jump.SelectedIndexChanged+=delegate {if(jump.SelectedIndex>=0 && jump.SelectedIndex!=navigation.SelectedIndex)navigation.SelectedIndex=jump.SelectedIndex;};
            heading=new Label { Text="PERSONAL TOOLS", ForeColor=Accent,Font=sectionFont,TextAlign=ContentAlignment.MiddleLeft,
                Dock=DockStyle.Fill,Padding=new Padding(12,0,0,0) };
            title=new Label { Font=titleFont,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Dock=DockStyle.Fill,Padding=new Padding(8,0,0,0) };
            host=new Panel { BackColor=Paper.Card, Dock=DockStyle.Fill,Padding=new Padding(1),Margin=new Padding(0,4,0,2) };
            body.Controls.Add(heading,0,0);
            body.Controls.Add(navigation,0,1);
            var banner=new Panel { Dock=DockStyle.Fill,Margin=Padding.Empty };
            banner.Controls.Add(title);
            jump.Dock=DockStyle.Top;
            banner.Controls.Add(jump);
            body.Controls.Add(banner,1,0);
            body.Controls.Add(host,1,1);
            Controls.Add(body);
            Shown+=delegate { Fit();FocusMenu(); };
            SizeChanged+=delegate { if(IsHandleCreated)Fit(); };
            DpiChanged+=delegate { if(IsHandleCreated) BeginInvoke(new Action(Fit)); };
            ResumeLayout(true);
            SelectTool(page);
        }

        internal static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.WindowText : HermesTheme.Amber; } }
        private void FocusMenu(){if(narrow)jump.Focus();else navigation.Focus();}
        private void Fit()
        {
            if(IsDisposed || WindowState==FormWindowState.Minimized)return;
            float d=DeviceDpi/96f;
            bool small=ClientSize.Width<795*d;
            if(narrow!=small)
            {
                bool focused=navigation.Focused || jump.Focused;
                narrow=small;
                navigation.Visible=heading.Visible=title.Visible=!small;
                jump.Visible=small;
                if(focused)FocusMenu();
            }
            body.ColumnStyles[0].Width=narrow?0:(int)(224*d);
            body.RowStyles[0].Height=narrow?Math.Max((int)(34*d),jump.Height+4):(int)(60*d);
            navigation.ItemHeight=Math.Max(navigation.Font.Height+6,(int)(31*d));
            if(current!=null) current.Fit();
            navigation.Invalidate();
        }

        private void DrawNavigation(object sender,DrawItemEventArgs e)
        {
            if(e.Index<0 || e.Index>=navigation.Items.Count)return;
            var info=(PersonalToolInfo)navigation.Items[e.Index];
            bool selected=(e.State&DrawItemState.Selected)!=0, high=SystemInformation.HighContrast;
            var r=e.Bounds;
            using(var b=new SolidBrush(selected?(high?SystemColors.Highlight:Paper.Edge):Paper.Card))
                e.Graphics.FillRectangle(b,r);
            if(selected || (e.Index>0 && ((PersonalToolInfo)navigation.Items[e.Index-1]).Group!=info.Group))
                using(var b=new SolidBrush(selected?(high?SystemColors.HighlightText:Accent):Paper.Edge))
                    e.Graphics.FillRectangle(b,r.X,r.Y,selected?Math.Max(2,DeviceDpi/32):r.Width,selected?r.Height:1);
            r.Inflate(-Math.Max(6,DeviceDpi/9),0);
            TextRenderer.DrawText(e.Graphics,info.Title,e.Font,r,selected?(high?SystemColors.HighlightText:Accent):Paper.Ink,
                TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(navigation.Focused)e.DrawFocusRectangle();
        }

        internal void SelectTool(PersonalTool page)
        {
            var info=PersonalToolInfo.Find(page);
            if(navigation.SelectedItem!=info) navigation.SelectedItem=info;
        }
        internal void ReloadTool(){if(!IsDisposed && !Disposing)Change();}

        private void Change()
        {
            if(navigation.SelectedItem==null || IsDisposed)return;
            var info=(PersonalToolInfo)navigation.SelectedItem;
            heading.Text=info.Group.ToUpperInvariant()+"   /   "+(navigation.SelectedIndex+1).ToString("00");
            title.Text=info.Title;
            Text=RoninIdentity.Display+" · "+info.Title;
            host.SuspendLayout();
            try
            {
                if(current!=null)current.Dispose();
                current=new ToolSheet(info);
                host.Controls.Add(current);
                try { show(info.Key,current); }
                catch(Exception error)
                {
                    if(!Program.IsStorageError(error)) throw;
                    current.Note("This page couldn’t load your local data. Close it and try again. Nothing was replaced.");
                }
                current.Build();
            }
            finally {host.ResumeLayout(true);}
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(key==Keys.Escape){Close();return true;}
            if(key==(Keys.Control|Keys.L)){FocusMenu();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void Dispose(bool disposing)
        {
            bool release=disposing && !IsDisposed;
            base.Dispose(disposing);
            if(release){titleFont.Dispose();sectionFont.Dispose();}
        }
    }

    internal sealed class ToolSheet : UserControl
    {
        private readonly TableLayoutPanel rows;
        private readonly Label status;
        private readonly Panel scroll;
        internal ToolSheet(PersonalToolInfo info)
        {
            AccessibleName=info.Title;
            AutoScaleMode=AutoScaleMode.None;
            BackColor=Paper.Card;ForeColor=Paper.Ink;
            Dock=DockStyle.Fill;
            scroll=new Panel {Dock=DockStyle.Fill, AutoScroll=true,Padding=new Padding(12,8,12,8)};
            if(!SystemInformation.HighContrast)Paper.NativeDetail(scroll);
            rows=new TableLayoutPanel { Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=0 };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            rows.SuspendLayout();
            scroll.Controls.Add(rows);
            status=new Label { AutoSize=false,Dock=DockStyle.Bottom,TextAlign=ContentAlignment.MiddleLeft, AccessibleName="Tool status",
                Padding=new Padding(15,4,10,4),BackColor=Paper.Control,ForeColor=PersonalDesk.Accent,UseMnemonic=false,Height=54 };
            status.Text="Try saying “"+info.Example+"”";
            Controls.Add(scroll);Controls.Add(status);
            Label intro=Label(info.Hint);intro.ForeColor=Paper.Ink;
        }

        internal void Build()
        {
            rows.ResumeLayout(true);
            Fit();
        }
        internal void Fit()
        {
            int min=Math.Max(Font.Height*3,54*DeviceDpi/96);
            var need=TextRenderer.MeasureText(status.Text,status.Font,new Size(Math.Max(150,Width-status.Padding.Horizontal-8),0),
                TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
            status.Height=Math.Min(Math.Max(min,need.Height+status.Padding.Vertical+2),Math.Max(min,Height/3));
        }
        internal void Note(string value){if(!IsDisposed && !Disposing && status.Text!=value){status.Text=value;Fit();}}
        internal string Status {get {return status.Text;}}
        internal T Add<T>(T c) where T:Control
        {
            rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            c.Margin=new Padding(4,6,4,6);
            rows.Controls.Add(c,0,rows.RowCount++);
            return c;
        }
        internal Label Label(string text)
        {
            return Add(new Label {Text=text,AutoSize=true,Dock=DockStyle.Top,ForeColor=Paper.Note,UseMnemonic=false});
        }
        internal Label Section(string text)
        {
            Label section=Label(text);section.ForeColor=PersonalDesk.Accent;section.Margin=new Padding(4,14,4,3);return section;
        }
        internal FlowLayoutPanel Line(params Control[] controls)
        {
            var flow=new FlowLayoutPanel { AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,WrapContents=true };
            flow.Controls.AddRange(controls);
            return Add(flow);
        }
        internal Button Button(string label,Action action)
        {
            var b=PlannerStyle.Button(label,delegate {
                if(IsDisposed)return;
                try {action();}
                catch(Exception ex)
                {
                    if(!Program.IsStorageError(ex))throw;
                    Note("Couldn’t finish that action. Check the selection and local storage, then try again.");
                }
            });
            b.AccessibleName=label; b.AutoSize=true; b.Height=35;b.Margin=new Padding(0,2,8,3);
            b.Padding=new Padding(5,1,5,1);
            return b;
        }
        internal TextBox Field(string name,string text,int max=150)
        {
            return Add(Editor(name,text,max));
        }
        internal static TextBox Editor(string name,string text,int max=150)
        {
            var f=new TextBox {AccessibleName=name, Text=text??"", Dock=DockStyle.Top, MaxLength=max };
            PlannerStyle.Field(f);return f;
        }
        internal static TableLayoutPanel Titled(Control input,string label)
        {
            var box=new TableLayoutPanel { Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                ColumnCount=1,RowCount=2,Margin=new Padding(4,2,4,2)};
            box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            box.Controls.Add(new Label { Text=label,AutoSize=true,ForeColor=Paper.Note,Dock=DockStyle.Top,UseMnemonic=false,Margin=new Padding(0,0,0,4)},0,0);
            input.Margin=Padding.Empty;
            box.Controls.Add(input,0,1);
            return box;
        }
        internal void Fields(params Control[] fields)
        {
            var row=new TableLayoutPanel { Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                ColumnCount=fields.Length,RowCount=1};
            for(int i=0;i<fields.Length;i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/fields.Length));
                row.Controls.Add(fields[i],i,0);
            }
            Add(row).Margin=new Padding(0,3,0,3);
        }
        internal TextBox Readout(string name,int height)
        {
            var f=new TextBox { AccessibleName=name,ReadOnly=true,Multiline=true,Dock=DockStyle.Top,
                ScrollBars=ScrollBars.Vertical,Height=height};
            PlannerStyle.Field(f);return Add(f);
        }
        internal CheckBox Check(string name,bool state)
        {
            return Add(new CheckBox { Text=name, AccessibleName=name,Checked=state,AutoSize=true,UseMnemonic=false,
                Dock=DockStyle.Top,Cursor=Cursors.Hand });
        }
        internal ListBox List(string name,int height)
        {
            var list=new ListBox { AccessibleName=name,Dock=DockStyle.Top,Height=height,
                IntegralHeight=false,HorizontalScrollbar=true };
            PlannerStyle.Field(list);return Add(list);
        }
        internal ComboBox Choice(string name,params string[] items)
        {
            return Add(Picker(name,items));
        }
        internal static ComboBox Picker(string name,params string[] items)
        {
            var c=new SettingsChoice {AccessibleName=name,Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
            c.Items.AddRange(items); if(c.Items.Count>0)c.SelectedIndex=0;
            PlannerStyle.Field(c);return c;
        }
        internal bool Confirm(string question)
        {
            return MessageBox.Show(FindForm(),question,RoninIdentity.Display,MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
    }
}
