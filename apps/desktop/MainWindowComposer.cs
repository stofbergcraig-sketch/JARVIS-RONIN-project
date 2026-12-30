using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private sealed class DraftTake
        {
            internal readonly CancellationTokenSource Cancel=new CancellationTokenSource();
            internal readonly TaskCompletionSource<bool> Stop=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal volatile int Level;
            internal Task<byte[]> Capture;
            internal bool HasInput { get { return Capture!=null && !Capture.IsCompleted; } }
            internal bool RestoreStandby;
            internal bool Transcribing;
            internal bool Discarded;
        }

        private const string ReleaseDraftInput="Releasing the microphone. Try again in a moment.";
        private const string FinishDraftDecode="Cancelling transcription…";
        private DraftTake draft;
        private IComposerAudio composerAudio=new ComposerAudio();
        private readonly DraftFeedback draftStatus=new DraftFeedback {Name="DraftStatus",AccessibleRole=AccessibleRole.StatusBar,
            ForeColor=Paper.Note,BackColor=Paper.Ground,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        private DesktopButton discard,commandShortcut;
        private bool arrangingComposer,showingDraftConflict;
        private ComposerButton DraftButton {get{return (ComposerButton)send;}}

        private void SetupComposer()
        {
            DraftButton.Level=()=>draft==null?0:draft.Level;
            DraftButton.Meter=draftStatus.AddLevel;
            discard=ActionLink("DiscardTake","Cancel","Discard dictation. Escape.",()=>DiscardDraft(true));
            discard.Dock=DockStyle.None;
            discard.Visible=draftStatus.Visible=false;
            controls.Dock=DockStyle.None;
            controls.Padding=Padding.Empty;
            controls.Margin=Padding.Empty;
            ((DesktopButton)stop).Face=ButtonFace.Pill;
            miniCommandHost.Controls.AddRange(new Control[]{controls,draftStatus,discard});
            miniCommandHost.Resize+=delegate {ArrangeComposer();};
            command.TextChanged+=delegate {if(draft==null && draftStatus.Text.Length!=0)DraftNote("");};
            command.FontChanged+=delegate {if(command.Parent!=null)command.Parent.PerformLayout();};
            Deactivate+=delegate {DiscardDraft(false);};
            VisibleChanged+=delegate {if(!Visible)DiscardDraft(false);};
            miniCommandHost.VisibleChanged+=delegate {if(!miniCommandHost.Visible)DiscardDraft(false);};
        }

        private void ArrangeComposer()
        {
            if(arrangingComposer || unit==0 || discard==null || closing || IsDisposed || Disposing)return;
            arrangingComposer=true;
            try
            {
                int w=miniCommandHost.ClientSize.Width;
                if(w<1)return;
                var font=compact?ShellFont(13):DashboardFont(15);
                command.Font=font;
                commandShortcut.Font=compact?ShellFont(11):DashboardFont(11);
                send.Font=stop.Font=draftStatus.Font=discard.Font=compact?ShellFont(12):DashboardFont(13);
                int h=Math.Max(font.Height+ScalePixels(9),compact?ScalePixels(shellTier==0?33:36):U(40));
                int gap=compact?ScalePixels(6):U(10);
                int tasks=Math.Max(ScalePixels(52),compact?ScalePixels(60):U(62));
                // Follow the transcript width where possible without stretching
                // a short draft across an ultra-wide display.
                int total=compact?w:Math.Min(w,Math.Max(U(490),Math.Min(U(650),w*47/100)));
                int x=(w-total)/2;
                bool feedback=draftStatus.Text.Length!=0;
                int cancel=draft!=null && !draft.Discarded?tasks:0;
                int available=Math.Max(1,total-cancel-gap);
                int note=0;
                int meter=0;
                if(feedback)
                {
                    var measured=TextRenderer.MeasureText(draftStatus.Text,draftStatus.Font,new Size(available,Int32.MaxValue),
                        TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
                    if(draftStatus.Recording && !SystemInformation.HighContrast &&
                        DesktopButton.SurfaceMotionEnabled && measured.Height<=draftStatus.Font.Height+2)
                        meter=Math.Min(ScalePixels(70),available-measured.Width-ScalePixels(6));
                    note=Math.Max(measured.Height+6,cancel>0?ScalePixels(29):0);
                }
                draftStatus.ReserveMeter(meter>=ScalePixels(44)?meter:0);
                int top=compact?ScalePixels(3):U(8);
                int height=h+top+note+(compact?ScalePixels(4):0);
                if(root.RowStyles[2].Height!=height)root.RowStyles[2].Height=height;
                draftStatus.SetBounds(x,0,available,note);
                discard.SetBounds(x+total-cancel,0,cancel,note);
                if(controls.ColumnStyles[1].Width!=tasks)controls.ColumnStyles[1].Width=tasks;
                controls.GetControlFromPosition(0,0).Margin=new Padding(0,0,gap,0);
                stop.Margin=Padding.Empty;
                controls.SetBounds(x,top+note,total,h);
            }
            finally{arrangingComposer=false;}
        }

        private void DraftNote(string message,bool conflict=false,bool recording=false)
        {
            if(closing || IsDisposed || Disposing || discard==null)return;
            showingDraftConflict=conflict;
            draftStatus.Recording=recording;
            draftStatus.Text=draftStatus.AccessibleName=message;
            draftStatus.Visible=message.Length!=0;
            discard.Visible=draft!=null && !draft.Discarded;
            ArrangeComposer();
        }

        private void ActionForDraft(bool hasText,bool allowed)
        {
            // The in-place hint belongs to this particular blocked attempt.
            // Reassess the explanation, never reattempt microphone access.
            if(showingDraftConflict && draft==null && !closing && Visible && Enabled && miniCommandHost.Visible)
            {
                string issue=hasText?null:DraftConflict();
                if(issue!=draftStatus.Text)DraftNote(issue??"",issue!=null);
            }
            DraftAction next=draft!=null && !draft.Discarded ?
                (draft.Transcribing || draft.Stop.Task.IsCompleted ? DraftAction.Cancel : DraftAction.Stop) :
                hasText ? DraftAction.Send : draft!=null ? DraftAction.Releasing : DraftAction.Dictate;
            DraftButton.SetAction(next);
            send.Enabled=next!=DraftAction.Releasing && (next!=DraftAction.Send || allowed);
            // Only Send can be the form default. Empty Enter never takes the mic.
            IButtonControl accept=next==DraftAction.Send && allowed?send:null;
            if(AcceptButton!=accept)AcceptButton=accept;
            dockTips.SetToolTip(send,send.AccessibleDescription);
        }

        private string DraftConflict()
        {
            if(MicrophoneBlocked)return "Microphone muted. Turn off Mute mic to dictate.";
            if(!Visible || !miniCommandHost.Visible || orbActive || closing || !Enabled)return "Return to the message box to dictate.";
            if(wakeEnabled)return "Wake listening is on. Switch it off in Voice settings to dictate.";
            if(VoiceIsActive || hearingTest!=null || hasTurn || launchRequest!=null)
                return "A voice turn or task is active. Finish it first, or type your message.";
            return null;
        }

        private void UseComposer(object sender,EventArgs args)
        {
            if(closing || ((ThinkingComposer)command).Composing)return;
            if(SynchronizationContext.Current==null && DraftButton.Action==DraftAction.Dictate)
            {
                DraftNote("Return to the RONIN window and try again. Your draft is unchanged.");
                return;
            }
            var action=DraftButton.Action;
            if(action==DraftAction.Send)
            {
                if(!String.IsNullOrWhiteSpace(command.Text))
                    Submit(command.Text,fromComposer:true);
                return;
            }
            if(draft!=null)
            {
                if(draft.Discarded){DraftNote(draft.HasInput?ReleaseDraftInput:FinishDraftDecode);return;}
                if(action==DraftAction.Stop)
                {
                    draft.Stop.TrySetResult(true);
                    DraftNote("Finishing recording…");
                    UpdateActions();
                }
                else DiscardDraft(true);
                return;
            }
            if(!String.IsNullOrWhiteSpace(command.Text)){UpdateActions();return;}
            string issue=DraftConflict();
            if(issue!=null){DraftNote(issue,true);command.Focus();return;}
            StartDraft();
        }

        // Cancellation requests release. Only completion of Record proves the WinMM
        // handle was disposed. Never queue a hidden microphone start for later.
        private bool ComposerHasInput { get { return draft!=null && draft.HasInput; } }

        private bool ReleaseComposerForTalk()
        {
            DiscardDraft(false);
            if(!ComposerHasInput)return true;
            if(!closing && !IsDisposed)voiceStatus.Text=ReleaseDraftInput;
            return false;
        }

        private void DiscardDraft(bool edit)
        {
            var take=draft;
            if(take==null || take.Discarded)return;
            // Keep ownership until the device/child has actually stopped. Ignore a
            // late callback even if a provider completed just before cancellation.
            take.Discarded=true;
            take.Cancel.Cancel();
            if(closing || IsDisposed || Disposing)return;
            DraftNote(take.HasInput?ReleaseDraftInput:FinishDraftDecode);
            ActionForDraft(!String.IsNullOrWhiteSpace(command.Text),!hasTurn);
            if(edit && Visible)command.Focus();
        }

        private async void StartDraft(bool forWork=false)
        {
            var take=draft=new DraftTake();
            var token=take.Cancel.Token;
            string note="";
            try
            {
                DraftNote("Opening microphone…");
                UpdateActions();
                var source=composerAudio;
                note=source.Check();
                if(note!=null)return;
                note=DraftConflict();
                if(note!=null)return;
                token.ThrowIfCancellationRequested();
                DraftNote("Recording · Stop to transcribe · Esc to discard",recording:true);
                take.Capture=Task.Run(()=>source.Record(token,take.Stop.Task,v=>take.Level=v),token);
                byte[] wave=await take.Capture;
                try
                {
                    token.ThrowIfCancellationRequested();
                    if(!CurrentDraft(take))return;
                    if(wave==null || wave.Length<=44)
                    {
                        note="No clear speech. Check your microphone and try again.";
                        return;
                    }
                    take.Transcribing=true;
                    DraftNote("Transcribing locally…");
                    UpdateActions();
                    string result=await Task.Run(()=>source.Transcribe(wave,token),token);
                    token.ThrowIfCancellationRequested();
                    if(!CurrentDraft(take))return;
                    if(String.IsNullOrWhiteSpace(result))
                    {
                        note="No clear speech. Try again or type your message.";
                        return;
                    }
                    // Append to the live draft. Never replace a selection or
                    // commit text still being composed by the user's IME.
                    var edit=(ThinkingComposer)command;
                    while(edit.Composing)
                    {
                        await Task.Delay(50,token);
                        if(!CurrentDraft(take))return;
                    }
                    var typed=command.Text;
                    result=learned.Apply(result);
                    var addition=(typed.Length==0 || Char.IsWhiteSpace(typed[typed.Length-1])?"":" ")+result.Trim();
                    if(typed.Length+addition.Length>command.MaxLength)
                    {
                        note="That would exceed "+command.MaxLength+" characters. Your draft is unchanged. Dictate a shorter phrase.";
                        return;
                    }
                    command.Select(command.TextLength,0);
                    command.SelectedText=addition;
                    note=forWork?"Copy and paste into Work. Enter sends to RONIN.":"";
                }
                finally {if(wave!=null)Array.Clear(wave,0,wave.Length);}
            }
            catch(OperationCanceledException)
            {
                if(!token.IsCancellationRequested)note="Transcription timed out. Try a shorter phrase.";
            }
            catch(MicrophoneChangedException){note="Microphone changed. Check your Windows input and try again.";}
            catch(UnauthorizedAccessException){note="Check microphone access for desktop apps in Windows Privacy settings.";}
            catch(NAudio.MmException){note="Microphone busy or unavailable. Check desktop microphone access, device and other apps.";}
            catch(Exception ex)
            {
                if(ex is OutOfMemoryException || ex is StackOverflowException || ex is AccessViolationException)throw;
                note=take.Transcribing || ex is IOException ?
                    "Local transcription failed. Check the Whisper pack or type your message." :
                    "Couldn’t open the microphone. Check the device and Windows microphone privacy settings.";
            }
            finally
            {
                bool owned=draft==take;
                bool focus=owned && !take.Discarded && (send.Focused || discard.Focused);
                if(owned)draft=null;
                take.Cancel.Dispose();
                if(owned && !closing && !IsDisposed && !Disposing)
                {
                    if(!take.Discarded)DraftNote(note??"");
                    else if(draftStatus.Text==ReleaseDraftInput || draftStatus.Text==FinishDraftDecode)DraftNote("");
                    if(voiceStatus.Text==ReleaseDraftInput)voiceStatus.Text="Microphone released. Press F8 to talk.";
                    if(take.RestoreStandby && (wakeEnabled || orbActive) && Visible && !MicrophoneBlocked)
                        ApplyVoiceSettings();
                    UpdateActions();
                    if(focus && Visible)command.Focus();
                }
            }
        }

        private bool CurrentDraft(DraftTake take)
        {
            return !closing && !IsDisposed && !Disposing && draft==take && !take.Discarded && DraftConflict()==null;
        }
    }
}
