using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly ToolStripItem personalEntry;
        private PersonalDesk personal;
        private readonly AwayFeed away=new AwayFeed();
        private ReplyStrip captions;
        private CaptionChoice captionChoice=new CaptionChoice();

        private void StartPersonalTools()
        {
            if(settings==null || assistant==null)return;
            try { captionChoice=settings.ReadPersonal<CaptionChoice>(); }
            catch(Exception ex) { if(!Program.IsStorageError(ex))throw; ShowState("Reply captions unavailable"); }
            LoadListeningTools();
            StartDisplayLayouts();
        }

        private void EndPersonalTools()
        {
            if(personal!=null && !personal.IsDisposed)personal.Dispose();
            personal=null;
            DismissReplyCaption();
            CloseListeningTools();
            CloseLibrary();
            EndWindowConversation();
            EndDisplayLayouts();
            StopPhoneLink();
            StopModelTools();
        }

        private void OpenPersonalTool(PersonalTool tool)
        {
            if(IsDisposed || closing || settings==null || assistant==null)return;
            if(personal==null || personal.IsDisposed)
            {
                var form=new PersonalDesk(BuildToolSheet,tool);
                personal=form;
                form.FormClosed+=delegate { if(personal==form)personal=null; };
                form.Show(this);
            }
            else
            {
                if(personal.WindowState==FormWindowState.Minimized)personal.WindowState=FormWindowState.Normal;
                personal.SelectTool(tool);
                personal.Activate();
            }
        }
        private void BuildToolSheet(PersonalTool key,ToolSheet sheet)
        {
            switch(key)
            {
                case PersonalTool.Checks: ChecksPage(sheet);break;
                case PersonalTool.Captions: CaptionsPage(sheet);break;
                case PersonalTool.Recap: RecapPage(sheet);break;
                case PersonalTool.Corrections: case PersonalTool.Heard: case PersonalTool.Microphone:
                case PersonalTool.Interruptions: ListeningPage(key,sheet);break;
                case PersonalTool.Progress: case PersonalTool.Films: case PersonalTool.Files: LibraryPage(key,sheet);break;
                case PersonalTool.Revision: RevisionPage(sheet);break;
                case PersonalTool.Inventory: InventoryPage(sheet);break;
                case PersonalTool.Displays: LayoutsPage(sheet);break;
                case PersonalTool.Phone: PhonePage(sheet);break;
                case PersonalTool.Screen: ConversationPage(sheet);break;
                default: ModelPage(key,sheet);break;
            }
        }

        // A request has already cleared Stop, ongoing confirmations and source checks.
        // Return only directly handled requests. Never send a field, correction or
        // screen answer through the model/tool router as another command.
        private bool TryPersonalRequest(string input,CommandSource source,bool fromComposer)
        {
            if(settings==null || assistant==null || input.Length>CommandRequest.MaxTextLength)return false;
            string prompt=PersonalToolInfo.Request(input);
            if(prompt.Length==0)return false;
            string q=prompt.ToLowerInvariant();
            Action consume=delegate {if(fromComposer)command.Clear();};
            // Even with no media playing, “One sec” sets the start of the recap.
            // Return to the ordinary media route so pause and restore keep their existing permissions.
            if(LocalIntents.IsStepAway(q))
            {
                away.Begin(DateTime.UtcNow);
                return false;
            }
            if(q=="what did i miss" || q=="what have i missed" || q=="while i was away" ||
                q=="what happened while i was away" || q=="catch me up" || q=="while you were away" ||
                q=="what's happened since i left")
            {
                consume();
                Append("You",input,ink);
                try { ReportFileText(RecapText(),ShouldReadAttachment(source),ReplySource.History); }
                catch(Exception ex)
                {
                    if(!Program.IsStorageError(ex))throw;
                    ShowState("I couldn’t read the agenda right now.");
                }
                return true;
            }
            if(q=="i'm stepping away" || q=="i am stepping away" || q=="i'll be away" || q=="start away recap")
            {
                consume();away.Begin(DateTime.UtcNow);
                ReportLocalReply("I’ll keep track of updates here. Ask “What did I miss?” when you return.",source);
                return true;
            }
            if(q=="hide reply captions" || q=="turn off reply captions" || q=="stop reply captions")
            {
                consume();
                bool saved=SetCaptions(false,captionChoice.Seconds);
                if(personal!=null && !personal.IsDisposed && personal.Page==PersonalTool.Captions)
                {
                    personal.ReloadTool();
                    personal.Current.Note(saved?"Floating replies off.":"Off for now. Couldn’t save caption settings.");
                }
                return true;
            }
            if(q=="turn on reply captions" || q=="enable reply captions")
            {
                consume();OpenPersonalTool(PersonalTool.Captions);
                personal.Current.Note("Tick Show replies to let text appear over other apps.");return true;
            }
            bool handled=false;
            try
            {
                ListeningRequest(prompt,source,ref handled);
                if(!handled) LibraryRequest(prompt,source,ref handled);
                if(!handled) RevisionRequest(prompt,source,ref handled);
                if(!handled) InventoryRequest(prompt,source,ref handled);
                if(!handled) WindowQuestion(prompt,source,ref handled);
                if(!handled) ModelRequest(prompt,source,ref handled);
                if(!handled) LayoutRequest(prompt,source,ref handled);
                if(!handled) PhoneRequest(prompt,source,ref handled);
            }
            catch(Exception ex)
            {
                if(!Program.IsStorageError(ex))throw;
                ShowState("I couldn’t finish that local action. Check Personal tools.");handled=true;
            }
            if(handled)consume();
            return handled;
        }

        private bool checkingPersonalTools;
        private void ChecksPage(ToolSheet p)
        {
            var version=Application.ProductVersion;
            var id=ReviewChecks.Image();
            var records=settings.ReadPersonal<ReviewChecks>();
            var tests=ReviewChecks.Prompts(checkingPersonalTools);
            var grades=records.For(id);
            var group=p.Choice("Check group","Essentials    ·    7 checks","Personal tools    ·    19 checks");
            group.SelectedIndex=checkingPersonalTools?1:0;
            p.Section("RONIN "+version+"    ·    "+id.Substring(0,12));
            var location=p.Field("Running executable",Application.ExecutablePath,1024);location.ReadOnly=true;
            var list=p.List("Personal checks",141);
            var detail=p.Readout("How to check",92);
            p.Label("Optional note   ·   Choose a result to save");
            var note=p.Field("Optional observation","",240);
            note.AccessibleDescription="Add a note, then choose a result.";
            Action<int> fill=index=>{
                var marks=checkingPersonalTools?grades.TrialMarks:grades.Marks;
                list.BeginUpdate();
                list.Items.Clear();
                for(int i=0;i<tests.Length;i++)
                    list.Items.Add((i+1).ToString("00")+"    "+ReviewChecks.Label(marks[i])+"    ·    "+tests[i][2]);
                list.EndUpdate();
                list.SelectedIndex=index;
                p.Note(marks.Count(x=>x==1)+" passed   ·   "+marks.Count(x=>x==2)+" failed   ·   "+
                    marks.Count(x=>x==0)+" untested. Only your choices count.");
            };
            list.SelectedIndexChanged+=delegate {
                int i=list.SelectedIndex;
                if(i<0)return;
                detail.Text=tests[i][3];note.Text=(checkingPersonalTools?grades.TrialNotes:grades.Notes)[i];
            };
            Action<int> mark=grade=>{
                int i=list.SelectedIndex;
                if(i<0)return;
                var updated=settings.ReadPersonal<ReviewChecks>();
                var target=updated.For(id);
                (checkingPersonalTools?target.TrialMarks:target.Marks)[i]=grade;
                (checkingPersonalTools?target.TrialNotes:target.Notes)[i]=note.Text.Trim();
                settings.SavePersonal(updated);
                grades=target;fill(i);
            };
            p.Line(p.Button("Pass",()=>mark(1)),p.Button("Fail",()=>mark(2)),p.Button("Untested",()=>mark(0)),
                p.Button("Next check",()=>list.SelectedIndex=(list.SelectedIndex+1)%tests.Length));
            p.Label("Each build starts untested. Return here to continue at the first untested item.");
            Action first=()=>{
                int next=Array.IndexOf(checkingPersonalTools?grades.TrialMarks:grades.Marks,0);
                fill(next<0?0:next);
            };
            group.SelectedIndexChanged+=delegate {
                checkingPersonalTools=group.SelectedIndex==1;
                tests=ReviewChecks.Prompts(checkingPersonalTools);first();
            };
            first();
        }

        private void AddRecap(string kind,string item,DateTime occurred)
        {
            if(!closing)away.Add(kind,item,occurred);
        }
        private string RecapText()
        {
            var now=DateTime.UtcNow;
            var notes=settings.ListScheduled().Where(x=>x.DueUtc>now && x.DueUtc<now.AddHours(24)).OrderBy(x=>x.DueUtc)
                .Select(x=>x.DueUtc.ToLocalTime().ToString("ddd HH:mm")+"   "+x.Message);
            var recent=settings.ReadResponsibilities();
            return away.Describe(notes,recent.Completed.Where(x=>x.At>=away.Since.Ticks && x.At<=now.Ticks).Select(x=>x.Label),
                recent.Rules.Count(x=>x.Waiting),Jobs.Count(x=>x.Active));
        }
        private void RecapPage(ToolSheet p)
        {
            var view=p.Readout("Updates and reminders",290);
            Action refresh=delegate {view.Text=RecapText();p.Note("Since "+away.Since.ToLocalTime().ToString("ddd d MMM, HH:mm")+"   ·   Kept for this session");};
            p.Line(p.Button("Refresh",refresh),p.Button("Start a new recap",delegate {
                away.Begin(DateTime.UtcNow);refresh();
            }));
            p.Label("Includes delivered reminders, website changes, finished jobs and the next 24 hours. Say “I’m stepping away” to set a fresh starting point.");
            refresh();
        }
        private void CaptionsPage(ToolSheet p)
        {
            var enabled=p.Check("Show replies above other windows while muted",captionChoice.Enabled);
            p.Section("Reading time per page");
            var seconds=p.Choice("Caption reading time","5 seconds","9 seconds","15 seconds");
            seconds.SelectedIndex=Array.IndexOf(CaptionChoice.Times,captionChoice.Seconds);
            p.Label("Anyone looking at this display can see the replies. Private screen, file and history answers stay in Ronin. Click a caption to dismiss it.");
            Action save=delegate {
                if(seconds.SelectedIndex<0)return;
                bool saved=SetCaptions(enabled.Checked,CaptionChoice.Times[seconds.SelectedIndex]);
                p.Note(!saved?"Couldn’t save caption settings.":enabled.Checked?"Replies appear when Mute sound is on.":"Floating replies off.");
            };
            enabled.CheckedChanged+=delegate {save();};
            seconds.SelectedIndexChanged+=delegate {save();};
            p.Line(p.Button("Preview",delegate { if(seconds.SelectedIndex>=0)ShowStrip("Your next appointment is at half past nine, sir.",CaptionChoice.Times[seconds.SelectedIndex],true); }),
                p.Button("Dismiss",DismissReplyCaption));
        }
        private bool SetCaptions(bool enabled,int seconds)
        {
            var choice=new CaptionChoice { Enabled=enabled, Seconds=seconds };
            if(!enabled){captionChoice.Enabled=false;DismissReplyCaption();}
            try {settings.SavePersonal(choice);captionChoice=choice;ShowState(enabled?"Reply captions on":"Reply captions off");return true;}
            catch(Exception ex){if(!Program.IsStorageError(ex))throw;ShowState("Couldn’t save reply captions");return false;}
        }
        private void CaptionAnswer(string text)
        {
            ShowStrip(text,captionChoice.Seconds,false);
        }
        private bool MayShowStrip(bool preview)
        {
            return !closing && !IsDisposed && Visible && !ScreenInUse && !ConversationLive &&
                (preview || captionChoice.Enabled && QuietSpeech && !FocusQuiet && OrbFileCount==0);
        }
        private void ShowStrip(string text,int seconds,bool preview)
        {
            DismissReplyCaption();
            if(!MayShowStrip(preview) || String.IsNullOrWhiteSpace(text))return;
            var strip=new ReplyStrip();
            captions=strip;
            strip.Disposed+=delegate {if(captions==strip)captions=null;};
            strip.Display(this,text,seconds,()=>MayShowStrip(preview));
        }
        private void DismissReplyCaption()
        {
            if(captions!=null)captions.Dispose();
            captions=null;
        }
    }

    internal sealed class ReplyStrip : Form
    {
        private readonly Timer timer=new Timer();
        private readonly Label words;
        private string line;
        private int position;
        private DateTime next;
        internal ReplyStrip()
        {
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            bool contrast=SystemInformation.HighContrast;
            BackColor=contrast?SystemColors.WindowText:PersonalDesk.Accent;Opacity=contrast?1:0.97;TopMost=true;
            AccessibleName="Floating reply captions";
            AccessibleDescription="Click to dismiss. You can also say hide reply captions.";
            Padding=new Padding(1);
            words=new Label { Dock=DockStyle.Fill,BackColor=contrast?SystemColors.Window:Paper.Control,ForeColor=contrast?SystemColors.WindowText:Paper.Ink,TextAlign=ContentAlignment.MiddleCenter,
                Font=new Font("Segoe UI Semibold",14f),UseMnemonic=false,Padding=new Padding(16,10,16,10) };
            Controls.Add(words);words.Click+=delegate {Close();};
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var cp=base.CreateParams;cp.ExStyle|=0x08000080;return cp;}}
        // The next page is measured only when needed. Even a long URL or wide glyphs
        // must fit, and a slow reader should still reach the end of a long answer.
        internal static string ReadPage(string text,ref int start,Font font,Size available)
        {
            const TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
            int height=TextRenderer.MeasureText("Ag",font,Size.Empty,flags).Height;
            int rows=Math.Max(1,available.Height/Math.Max(1,height));
            var result=new List<string>();
            while(start<text.Length && result.Count<rows)
            {
                int low=1,high=Math.Min(512,text.Length-start);
                while(low<high)
                {
                    int middle=(low+high+1)/2;
                    if(TextRenderer.MeasureText(text.Substring(start,middle),font,Size.Empty,flags).Width<=available.Width)low=middle;
                    else high=middle-1;
                }
                int end=start+low;
                if(end<text.Length)
                {
                    int split=text.LastIndexOf(' ',end,low);
                    if(split>start)end=split;
                    else
                    {
                        if(char.IsHighSurrogate(text[end-1]))end=end>start+1?end-1:end+1;
                        while(end<text.Length && Char.GetUnicodeCategory(text,end)==UnicodeCategory.NonSpacingMark)end++;
                    }
                }
                result.Add(text.Substring(start,end-start));
                start=end;
                while(start<text.Length && text[start]==' ')start++;
            }
            return String.Join(Environment.NewLine,result);
        }
        private void Advance(int seconds)
        {
            var room=new Size(words.ClientSize.Width-words.Padding.Horizontal-8,words.ClientSize.Height-words.Padding.Vertical-4);
            words.Text=ReadPage(line,ref position,words.Font,room);
            next=DateTime.UtcNow.AddSeconds(seconds);
        }
        internal void Display(Form owner,string text,int seconds,Func<bool> stillAllowed)
        {
            Rectangle area=Screen.FromControl(owner).WorkingArea;
            int d=owner.DeviceDpi;
            int width=Math.Min(760*d/96,area.Width-28);
            int height=Math.Min(148*d/96,area.Height/3);
            if(width<96 || height<words.Font.Height+32){Dispose();return;}
            Bounds=new Rectangle(area.Left+(area.Width-width)/2,area.Bottom-height-24,width,height);
            line=Regex.Replace(text,@"\s+"," ").Trim();
            PerformLayout();
            Advance(seconds);
            timer.Interval=180;
            timer.Tick+=delegate
            {
                if(!stillAllowed()){Close();return;}
                if(DateTime.UtcNow<next)return;
                if(position>=line.Length)Close();else Advance(seconds);
            };
            Show(owner);timer.Start();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !IsDisposed){timer.Dispose();line=null;words.Font.Dispose();}
            base.Dispose(disposing);
        }
    }
}
