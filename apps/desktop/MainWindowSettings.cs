using RoninIdentity = Hermes.Core.RoninIdentity;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        // Search only fixed page names and keywords, never saved content or account data.
        internal sealed class SettingLink
        {
            internal readonly string Title, Page, Heading, Keywords;
            internal readonly ToolStripItem Owner;
            internal readonly Action Open;

            internal SettingLink(string title, string page, string heading, string keywords, ToolStripItem owner, Action open)
            {
                Title = title;
                Page = page;
                Heading = heading;
                Keywords = title + " " + page + " " + heading + " " + keywords + " " + owner.Text;
                Owner = owner;
                Open = open;
            }

            internal bool Matches(string query)
            {
                return query.Split(new[] { ' ', '-', ',', '/' }, StringSplitOptions.RemoveEmptyEntries)
                    .All(word => Keywords.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            public override string ToString() { return Title; }

            internal void SelectPage(Form dialog)
            {
                var tabs = dialog.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TabControl>().Single();
                var page = tabs.TabPages.Cast<TabPage>().FirstOrDefault(p => p.Text == Page);
                if (page == null) return;
                // Select at load, after handle creation but before the first visible frame.
                var viewport = page.Controls.OfType<Panel>().Single();
                var grid = viewport.Controls.OfType<TableLayoutPanel>().Single();
                var label = grid.Controls.OfType<Label>().FirstOrDefault(c => c.Text == Heading);
                Action reveal = () => {
                    if (label != null) viewport.AutoScrollPosition = new Point(0, Math.Max(0,label.Top - grid.Padding.Top));
                };
                dialog.Load += delegate {
                    tabs.SelectedTab = page;
                    reveal();
                };
                // WinForms can move the viewport while it assigns the first input focus.
                dialog.Shown += delegate {
                    if (tabs.SelectedTab != page) return;
                    tabs.Focus();
                    reveal();
                };
            }
        }

        internal IEnumerable<SettingLink> SettingsIndex()
        {
            var entries = new List<SettingLink>();
            Action<ToolStripItem,string,string,string,string> page = (owner,title,tab,heading,words) => {
                SettingLink link = null;
                link = new SettingLink(title,tab,heading,words,owner,delegate {
                    if (!owner.Enabled) return;
                    if (owner == voiceItem) ShowVoiceSettings(link);
                    else ShowAssistantSettings(null,null,link);
                });
                entries.Add(link);
            };
            page(assistantItem,"Local chat","Conversation","Local chat","assistant automatic model gemma ollama qwen ai");
            page(assistantItem,"Name, reply style and updates","Conversation","Personal instructions","chat address preferences personality detail length notices");
            page(assistantItem,"Link ChatGPT Work","Conversation","ChatGPT Work","account shortcut");
            page(assistantItem,"Motion and button effects","Appearance","Motion","reduce animations hover liquid ripple sweep iris underline theme");
            page(assistantItem,"Cinematic research","Appearance","Cinematic research","film show off showreel engineering cinema topics search pictures slide show autoplay auto advance chapter wikipedia");
            page(assistantItem,"Project context","Project tools","Current project","edit local context anchor goal constraints folder json");
            page(assistantItem,"Local link","Project tools","Local link","pairing companion browser code localhost");
            page(assistantItem,"Mission control","Project tools","Mission control","jobs queue quiet hours agenda monitor startup checks workshop pack");
            page(assistantItem,"Public research","Project tools","Public research","exa wikipedia blender public sources websites");
            page(assistantItem,"Session planner","Project tools","Session planner","plan next minutes nous local agent timebox");
            page(assistantItem,"Session bookmark","Project tools","Session bookmark","goodnight session handoff resume done next step leave off");
            page(assistantItem,"Log triage","Project tools","Log triage","messy paste errors logs draft fix breakdown blocker private");
            page(assistantItem,"Tactical pause","Project tools","Tactical pause","strain frustrated stuck suggestions automatic");
            page(assistantItem,"Challenge this","Project tools","Challenge this","devil's advocate devils advocate assumption local test");
            page(assistantItem,"Sanity Check","Project tools","Sanity Check","confirmation consequences safety risk destructive overwrite delete");
            page(assistantItem,"Memory ledger","Memory ledger","Memory ledger","notes remember preferences");
            page(assistantItem,"Saved chats and privacy","Saved exchanges","Privacy and retention","history memory export delete days");
            page(assistantItem,"Recent tasks","Recent tasks","Recent tasks","activity log history outcomes");
            page(voiceItem,"HERMES local voice","Speech","HERMES · local voice","adaptive speaking trained jarvis rvc playback preview pace pitch timbre");
            page(voiceItem,RoninIdentity.Spoken + " volume and read aloud","Speech",RoninIdentity.Spoken + " volume","voice sound typed replies audio");
            page(voiceItem,"Microphone and dictation","Listening","Recognition mode","input speech recognition whisper language test mic");
            page(voiceItem,"Wake words and pauses","Listening","Hands-free","hey " + RoninIdentity.Key + " hands free follow up voice confidence wake word");
            page(voiceItem,"Interruptions","Listening","Interrupt a reply","stop hang on oi cancel hold wait speaking");
            if (voice != null && voice.Speaker != null)
                page(voiceItem,"Busy Room","Listening","Busy Room","noise speaker profile enrol filter");
            page(voiceItem,"Startup greeting","Greeting","Opening voice","boot voice audio clip wake reply");

            // Only commands that open a view belong here. Enter must never toggle a
            // permission, start a task or switch a mode as a side effect of searching.
            Action<ToolStripItem,string> view = (item,words) => {
                if (item != null) entries.Add(new SettingLink(item.Text.TrimEnd('…'),null,null,words,item,
                    delegate { if (item.Enabled) item.PerformClick(); }));
            };
            Action<ToolStripMenuItem,string,string> menu = (item,title,words) => {
                entries.Add(new SettingLink(title,null,null,words,item,delegate {
                    if (!item.Enabled) return;
                    if (orbActive) minimalBox.Checked = false;
                    PresentMenu(settingsButton,settingsMenu);
                    item.Select();
                    if (item.HasDropDownItems) item.ShowDropDown();
                }));
            };
            foreach (ToolStripMenuItem item in settingsMenu.Items.OfType<ToolStripMenuItem>())
            {
                switch (item.Text)
                {
                    case "Orb effects": menu(item,"Orb effects","emotion mood celebration angry happy sad neutral"); break;
                    case "Dream & startup": menu(item,"Dream and startup","boot animation intro idle clock appointment screensaver"); break;
                    case "Change app shortcut": menu(item,"Change app shortcut","netflix prime disney launcher"); break;
                    case "Allow RAM readings": menu(item,"RAM reading permission","memory usage monitor access"); break;
                    case "Support and shortcuts": menu(item,"Support and shortcuts","technical details version diagnostics report key"); break;
                    case "Music and movies": menu(item,"Music and movies","movie mode saved songs"); break;
                }
                switch (item.Text)
                {
                    case "Orb gallery…": view(item,"appearance orb style colour color theme design marble blue gold"); break;
                    case "Audio controls": view(item,"windows system output device speaker volume sound"); break;
                    case "Controls / Functions": view(item,"voice hud screen guide highlight hotkey mute mic resume last task stop speaking cancel task interruption preview voice check test my microphone dictation test interruptions"); break;
                    case "Film protocols": view(item,"music ac/dc acdc back in black youtube brave play a tune wake up daddy's home daddys home avengers suit up hud house party track approval revoke"); break;
                    case "Local tools": view(item,"permissions approve apps folders pc"); break;
                    case RoninIdentity.About: view(item,"features help guide examples"); break;
                    case "Preview bug report…": view(item,"support diagnostic"); break;
                    case "Daily tools":
                    case "Music and movies":
                        if (item.Text == "Daily tools") menu(item,"Daily tools","morning agenda quick tools");
                        foreach (ToolStripMenuItem child in item.DropDownItems.OfType<ToolStripMenuItem>())
                            switch (child.Text)
                            {
                                case "Morning briefing…": view(child,"agenda weather news priorities focus"); break;
                                case "Workspaces…": view(child,"monitor layout arrange screens apps"); break;
                                case "Website watch…": view(child,"web site track page"); break;
                                case "Personal soundtrack…": view(child,"music song preferences"); break;
                            }
                        break;
                }
            }
            if(personalEntry!=null)
            {
                view(personalEntry,"checklist workshop library voice");
                foreach(var info in Hermes.Core.PersonalToolInfo.All)
                    entries.Add(new SettingLink(info.Title,null,null,info.Group+" "+info.Names+" "+info.Hint,personalEntry,
                        delegate { if(personalEntry.Enabled)OpenPersonalTool(info.Key); }));
            }
            return entries.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        private bool settingsSearchOpen;

        private void FindSetting()
        {
            // Release the menu (and its accessibility caller) before entering a
            // modal message loop, just as we do for the orb gallery.
            if (settingsSearchOpen || closing || !IsHandleCreated) return;
            settingsSearchOpen = true;
            BeginInvoke(new Action(delegate {
                try { if (!closing && !IsDisposed && Visible) ShowSettingsSearch(); }
                finally { settingsSearchOpen = false; }
            }));
        }

        private void ShowSettingsSearch()
        {
            CloseSurface();
            SettingLink picked = null;
            using (var form = UtilityWindow("Find a setting", new Size(460,392)))
            {
                var grid = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=4 };
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,104));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
                var title = MakeLabel(form,"Find a setting",15,FontStyle.Bold,Paper.Ink,ContentAlignment.MiddleLeft);
                var query = new TextBox { AccessibleName="Search settings", Dock=DockStyle.Top, MaxLength=96,
                    BorderStyle=BorderStyle.FixedSingle, BackColor=surface, ForeColor=ink, TabIndex=0 };
                var results = new ListBox { AccessibleName="Matching settings", Dock=DockStyle.Fill, TabIndex=1,
                    BackColor=surface, ForeColor=ink, IntegralHeight=false, BorderStyle=BorderStyle.None };
                Paper.NativeDetail(results);
                if (!SystemInformation.HighContrast)
                {
                    results.BackColor=Paper.Ground;
                    results.DrawMode=DrawMode.OwnerDrawFixed;
                    results.DrawItem += delegate(object sender, DrawItemEventArgs e) {
                        if (e.Index < 0 || e.Index >= results.Items.Count) return;
                        var link = (SettingLink)results.Items[e.Index];
                        bool selected = (e.State & DrawItemState.Selected) != 0;
                        SettingsSheet.SearchRow(e,selected,Paper.Ground);
                        var row = Rectangle.Inflate(e.Bounds,-9,-1);
                        var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                        var label = link.Page ?? (((ToolStripMenuItem)link.Owner).HasDropDownItems ? "Menu" : "");
                        var tag = TextRenderer.MeasureText(label,e.Font).Width + 8;
                        TextRenderer.DrawText(e.Graphics,label,e.Font,row,subdued,flags | TextFormatFlags.Right);
                        row.Width = Math.Max(1,row.Width - tag);
                        TextRenderer.DrawText(e.Graphics,link.Title,e.Font,row,
                            !link.Owner.Enabled ? Paper.Shade(142) : ink,flags);
                        e.DrawFocusRectangle();
                    };
                }
                var hint = new Label { AccessibleName="Settings search status", Dock=DockStyle.Fill,
                    TextAlign=ContentAlignment.MiddleLeft, ForeColor=subdued, AutoEllipsis=true };
                var open = MakeButton("Open",true);
                open.TabIndex=2;
                foreach (Control row in new Control[] {title,new SettingsField(query,true){TabIndex=0},results})
                {
                    grid.Controls.Add(row,0,grid.Controls.Count);
                    grid.SetColumnSpan(row,2);
                }
                grid.Controls.Add(hint,0,3);
                grid.Controls.Add(open,1,3);
                form.Controls.Add(grid);
                var entries = SettingsIndex();
                Action update = delegate {
                    var current = results.SelectedItem as SettingLink;
                    open.Enabled = current != null && current.Owner.Enabled;
                    hint.Text = current == null ? "No results. Try voice, memory or colour." :
                        !open.Enabled ? "Currently unavailable" :
                        "Say “" + Hermes.Core.SettingsSpeech.Example(current.Title) + "”   ·   Enter to open";
                };
                Action filter = delegate {
                    var previous = results.SelectedItem;
                    results.BeginUpdate();
                    results.Items.Clear();
                    foreach (var entry in entries)
                        if (entry.Matches(query.Text)) results.Items.Add(entry);
                    if (results.Items.Count > 0)
                        results.SelectedIndex = previous != null && results.Items.Contains(previous) ? results.Items.IndexOf(previous) : 0;
                    results.EndUpdate();
                    update();
                };
                results.SelectedIndexChanged += delegate { update(); };
                query.TextChanged += delegate { filter(); };
                open.Click += delegate { picked = results.SelectedItem as SettingLink; form.Close(); };
                results.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
                    if (results.IndexFromPoint(e.Location) >= 0) open.PerformClick();
                };
                query.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if ((e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && results.Items.Count > 0)
                    {
                        results.SelectedIndex = Math.Max(0,Math.Min(results.Items.Count-1,
                            results.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1)));
                        e.SuppressKeyPress = true;
                    }
                };
                form.KeyPreview = true;
                form.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; form.Close(); }
                    else if (e.KeyData == (Keys.Control | Keys.F)) { e.SuppressKeyPress=true; query.Focus(); query.SelectAll(); }
                };
                form.AcceptButton=open;
                filter();
                form.ResumeLayout(true);
                form.Shown += delegate {
                    if (results.DrawMode == DrawMode.OwnerDrawFixed)
                        results.ItemHeight = Math.Max(results.Font.Height,results.ClientSize.Height / 7);
                    query.Focus();
                };
                form.ShowDialog(this);
            }
            if (picked != null && !closing) picked.Open();
        }
    }
}
