using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    // Native single-line edits silently drop the rest of a multiline paste.
    // Inspect only an explicit paste gesture, before that truncation happens.
    internal sealed class ThinkingComposer : TextBox
    {
        private readonly Action<string> review;
        internal bool Composing {get;private set;}
        internal string Prompt {get;set;}
        internal event EventHandler CompositionChanged;

        protected override bool IsInputKey(Keys keyData)
        {
            if(Composing && (keyData & Keys.KeyCode)==Keys.Return)return true;
            return base.IsInputKey(keyData);
        }
        internal ThinkingComposer(Action<string> review) { this.review = review; }

        // On a hidden/reparented single-line EDIT, changing the font and width
        // can strand the viewport beyond its last glyph. EM_SCROLLCARET alone
        // cannot recover it. Only reset that empty view, never a normal scroll.
        internal void RevealDraftAfterFit()
        {
            if (IsDisposed || !IsHandleCreated || !Visible || Composing || ClientSize.Width<30 ||
                TextLength<2 || GetCharIndexFromPosition(new Point(1,Height/2))<TextLength-1) return;
            int start=SelectionStart, count=SelectionLength;
            Select(0,0);
            ScrollToCaret();
            Select(start,count);
            ScrollToCaret();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            RevealDraftAfterFit();
        }

        internal static bool NeedsReview(string value)
        {
            return !String.IsNullOrEmpty(value) && (value.Length > CommandRequest.MaxTextLength ||
                value.TrimEnd('\r','\n').IndexOfAny(new[]{'\r','\n'}) >= 0);
        }

        private bool ReviewPaste()
        {
            if (ReadOnly || !Enabled) return false;
            string pasted;
            try { pasted = Clipboard.GetText(TextDataFormat.UnicodeText); }
            catch (ExternalException) { return true; }
            return ReviewText(pasted);
        }

        internal bool ReviewText(string pasted)
        {
            if (!NeedsReview(pasted)) return false;
            review(pasted);
            return true;
        }

        // Classic single-line EDIT treats Ctrl+Backspace as a literal DEL.
        // WM_CLEAR keeps the native undo stack and the selection semantics.
        internal void DeletePreviousWord()
        {
            if (ReadOnly || !Enabled || Composing) return;
            if (SelectionLength==0)
            {
                string value=Text;
                int end=SelectionStart, start=end;
                if (end==0) return;
                int[] starts=System.Globalization.StringInfo.ParseCombiningCharacters(value);
                int index=Array.BinarySearch(starts,end);
                index=(index<0 ? ~index : index)-1;
                while(index>=0 && Char.IsWhiteSpace(value,starts[index]))start=starts[index--];
                if(index>=0)
                {
                    bool word=WordAt(value,starts[index]);
                    while(index>=0 && !Char.IsWhiteSpace(value,starts[index]) && WordAt(value,starts[index])==word)
                        start=starts[index--];
                }
                Select(start,end-start);
            }
            var clear=Message.Create(Handle,0x0303,IntPtr.Zero,IntPtr.Zero);
            base.WndProc(ref clear);
        }
        private static bool WordAt(string text,int i)
        {
            char c=text[i];
            return Char.IsLetterOrDigit(text,i) || c=='_' ||
                ((c=='\'' || c=='\u2019') && i>0 && i+1<text.Length && Char.IsLetter(text,i-1) && Char.IsLetter(text,i+1));
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData==(Keys.Control|Keys.Back) && !Composing) { DeletePreviousWord(); return true; }
            if ((keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert)) && ReviewPaste())
                return true;
            return base.ProcessCmdKey(ref msg,keyData);
        }

        protected override void WndProc(ref Message message)
        {
            const int Paste = 0x0302, StartComposition = 0x010D, EndComposition = 0x010E;
            if(message.Msg==StartComposition || message.Msg==EndComposition || message.Msg==0x0008)
            {
                Composing=message.Msg==StartComposition;
                if(CompositionChanged!=null)CompositionChanged(this,EventArgs.Empty);
                Invalidate();
            }
            if (message.Msg==0x0102 && message.WParam.ToInt64()==127 && !Composing) {DeletePreviousWord();return;}
            if (message.Msg == Paste && ReviewPaste()) return;
            base.WndProc(ref message);
            // No label over the edit. Keep native cursor positioning, IME,
            // context menu and drop targets even when there is no text yet.
            if((message.Msg==15 || message.Msg==0x318 || message.Msg==0x317) && !Composing &&
                !String.IsNullOrEmpty(Prompt) && IsHandleCreated && !IsDisposed && TextLength==0)
            {
                using(var g=message.WParam==IntPtr.Zero ? CreateGraphics() : Graphics.FromHdc(message.WParam))
                    TextRenderer.DrawText(g,Prompt,Font,new Rectangle(3,0,Math.Max(1,Width-3),Height),Paper.Note,
                        TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|
                        TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            }
        }
    }

    internal sealed partial class MainWindow
    {
        private readonly ThinkingTools thinking = new ThinkingTools();
        private CancellationTokenSource challengeWork;

        private void CancelThinkingTools()
        {
            thinking.Cancel();
            CancelSessionPlan();
            if (challengeWork == null) return;
            var pending = challengeWork;
            challengeWork = null;
            hasTurn = false;
            pending.Cancel();
        }

        private bool TryThinkingTools(string text, CommandSource source)
        {
            if (source != CommandSource.Desktop && source != CommandSource.Voice) return false;
            if (String.IsNullOrWhiteSpace(text) || text.Length > CommandRequest.MaxTextLength) return false;
            var phrase = ThinkingTools.Phrase(text);
            if (TryPlanSession(phrase,text,source)) return true;
            if (phrase == "triage log" || phrase == "triage this log" || phrase == "triage my log" ||
                phrase == "log triage" || phrase == "messy data triage" || phrase == "review my log")
            {
                thinking.Cancel();
                ShowLogTriage("");
                return true;
            }
            string plan;
            DateTime now = DateTime.UtcNow;
            if (thinking.Challenge(phrase,now,out plan))
            {
                Append("You",text,ink);
                if (String.IsNullOrEmpty(plan))
                    ReportLocalReply(AddressLine("What’s the plan, sir? Start with “I think” or say “Challenge this” followed by your idea."),source);
                else ChallengeProposal(plan,source,assistant.Engine.ChallengePlan);
                return true;
            }
            if ((assistant.Preferences.SuggestPause || phrase=="tactical pause" || phrase=="take a tactical pause") && thinking.OfferPause(phrase,now))
            {
                Append("You",text,ink);
                var project=ProjectContext.Load(assistant.DataDirectory);
                assistant.Engine.UsedPause();
                string reset=assistant.Dialogue.AddressReply("Take a moment, sir. Start with the last step that worked.");
                string cue=project.Next.Length>0 ? "Your saved next step · "+project.Next :
                    project.Goal.Length>0 ? "Your project goal · "+project.Goal : "";
                if (cue.Length==0) ReportLocalReply(reset,source);
                else ReportLocalReply(reset+"\n"+cue,source,reset);
                return true;
            }
            return false;
        }

        private async void ChallengeProposal(string plan, CommandSource source, Func<string,CancellationToken,Task<string>> evaluate)
        {
            using (var work = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
            {
                challengeWork = work;
                hasTurn = true;
                ShowState("Checking the assumption");
                UpdateActions();
                string answer;
                try { answer = await evaluate(plan, work.Token); }
                catch (OperationCanceledException) { answer = "The local review timed out. Could you narrow the plan to one assumption?"; }
                catch (ProviderException) { answer = "I couldn’t reach the local model. What single result would rule this plan out?"; }
                finally
                {
                    if (challengeWork == work) hasTurn = false;
                }
                if (closing || IsDisposed || challengeWork != work) return;
                if (work.IsCancellationRequested) answer = "The local review timed out. Could you narrow the plan to one assumption?";
                challengeWork = null;
                // Free-form model output may contain project details. Keep it on screen.
                ReportLocalReply(answer,source,ThinkingTools.KnownChallenge(plan) == null ?
                    "I’ve put the review on screen." : null);
            }
        }

        private void ShowLogTriage(string initial)
        {
            if (closing || IsDisposed) return;
            if (initial.Length > LogTriage.Limit)
            {
                ShowState("Paste a smaller section · 524,288 characters maximum");
                return;
            }
            if (voice != null) { CancelVoice(); voice.SuspendWake(true); }
            try
            {
                using (var lifetime = new CancellationTokenSource())
                using (var dialog = UtilityWindow("Log triage · private", new Size(650,500)))
                {
                    dialog.FormBorderStyle = FormBorderStyle.Sizable;
                    dialog.MinimumSize = new Size(470,360);
                    var layout = Grid(1,4);
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    layout.RowStyles.Add(new RowStyle(SizeType.Percent,61));
                    layout.RowStyles.Add(new RowStyle(SizeType.Percent,39));
                    layout.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
                    layout.Controls.Add(new Label { Dock=DockStyle.Fill,AutoSize=true, Padding=new Padding(0,4,0,10),
                        Text="Paste a log here. No history, speech or uploads. Close to discard.",ForeColor=ink },0,0);
                    var input = new TextBox { Dock=DockStyle.Fill, AccessibleName="Private log", Text=initial,
                        MaxLength=LogTriage.Limit+1, Multiline=true, ScrollBars=ScrollBars.Both,WordWrap=false,
                        BackColor=surface,ForeColor=ink, BorderStyle=BorderStyle.FixedSingle };
                    var output = new TextBox { Dock=DockStyle.Fill, AccessibleName="First blocker",ReadOnly=true,
                        Multiline=true, ScrollBars=ScrollBars.Vertical,BackColor=surface,ForeColor=ink,BorderStyle=BorderStyle.None,
                        Margin=new Padding(4,12,4,4) };
                    layout.Controls.Add(input,0,1);
                    layout.Controls.Add(output,0,2);
                    var bar = Grid(4,1);
                    for (int i=0;i<4;i++) bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
                    var inspect = MakeButton("Find blocker",true);
                    var draft = MakeButton("Draft fix",false);
                    var detail = MakeButton("Breakdown",false);
                    var close = MakeButton("Close",false);
                    close.DialogResult = DialogResult.Cancel;
                    dialog.CancelButton = close;
                    bar.Controls.Add(inspect,0,0);
                    bar.Controls.Add(draft,1,0);
                    bar.Controls.Add(detail,2,0);
                    bar.Controls.Add(close,3,0);
                    layout.Controls.Add(bar,0,3);
                    dialog.Controls.Add(layout);
                    LogTriage report = null;
                    draft.Enabled = detail.Enabled = false;
                    input.TextChanged += delegate {
                        report = null;
                        draft.Enabled = detail.Enabled = false;
                        output.Text = input.TextLength > LogTriage.Limit ? "Paste a smaller section. This one exceeds 524,288 characters." : "";
                    };
                    inspect.Click += async delegate {
                        if (input.TextLength > LogTriage.Limit || input.TextLength == 0) return;
                        string copy = input.Text;
                        input.ReadOnly = true;
                        inspect.Enabled = draft.Enabled = detail.Enabled = false;
                        output.Text = "Checking locally…";
                        LogTriage next;
                        var token = lifetime.Token;
                        try { next = await Task.Run(() => new LogTriage(copy,token),token); }
                        catch (OperationCanceledException) { return; }
                        if (dialog.IsDisposed || !dialog.Visible) return;
                        report = next;
                        input.ReadOnly = false;
                        inspect.Enabled = detail.Enabled = true;
                        draft.Enabled = report.Line > 0;
                        output.Text = report.Summary;
                        if (report.Line > 0)
                        {
                            int start = input.GetFirstCharIndexFromLine(report.Line-1);
                            if (start >= 0) { input.Select(start,0); input.ScrollToCaret(); }
                        }
                    };
                    draft.Click += delegate { if (report != null) output.Text = report.Draft; };
                    detail.Click += delegate { if (report != null) output.Text = report.Breakdown(); };
                    dialog.FormClosing += delegate { lifetime.Cancel(); };
                    dialog.Shown += delegate { if (input.TextLength > 0) inspect.PerformClick(); };
                    dialog.ResumeLayout(true);
                    dialog.ShowDialog(this);
                }
            }
            finally { if (voice != null && !closing) voice.SuspendWake(false); }
        }
    }
}
