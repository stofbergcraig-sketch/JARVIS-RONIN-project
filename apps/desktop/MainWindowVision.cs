using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private bool HandleVisionCommand(string text, CommandSource source, bool fromComposer)
        {
            var phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(text).TrimEnd('.', '?', '!').ToLowerInvariant());
            bool attached = assistant != null && assistant.Engine.Images.HasImage;
            bool clear = phrase == "clear image" || phrase == "clear the image" || phrase == "remove the image";
            bool snapshot = phrase == "take a screenshot" || phrase == "take a screen shot" ||
                phrase == "capture part of my screen" || phrase == "select a screenshot";
            bool look = phrase == "what am i looking at" || phrase == "what's on my screen" ||
                phrase == "what’s on my screen";
            if (!clear && !snapshot && !(look && !attached) &&
                !(phrase == "tell me about this" && !attached)) return false;
            if (fromComposer) command.Clear();
            if (clear)
            {
                int slot = orbFiles[activeOrbSlot] != null && orbFiles[activeOrbSlot].Image != null ? activeOrbSlot : Array.FindIndex(orbFiles,item=>item!=null && item.Image!=null);
                bool removed = slot>=0 && orbFiles[slot] != null && orbFiles[slot].Image != null && RemoveOrbFiles(slot);
                ReportVisionNotice(text, removed ? "Image cleared." : "There is no image attached.", source);
                return true;
            }
            if (assistant == null || (!snapshot && !look))
            {
                ReportVisionNotice(text, assistant == null ? "Local image questions are unavailable." :
                    "Drop an image onto the orb or say “Take a screenshot,” then ask me about it.", source);
                return true;
            }
            TakeArea(text,source,look);
            return true;
        }

        private CancellationTokenSource pendingScreenRead;
        private System.Windows.Forms.Timer screenExpiry;
        private bool ScreenInUse { get { return orbFiles.Any(file=>file!=null && file.ScreenTimeUtc.HasValue); } }

        private async Task<Bitmap> ReadScreenOnce(Screen screen)
        {
            if (pendingScreenRead!=null) return null;
            using (var request=new CancellationTokenSource())
            {
                pendingScreenRead=request;
                try
                {
                    var result=await ScreenshotSelection.CaptureRegion(this,screen,request.Token);
                    if (!request.IsCancellationRequested && !closing && !IsDisposed) return result;
                    if (result!=null) result.Dispose();
                    return null;
                }
                catch(OperationCanceledException) { return null; }
                catch(Exception failure)
                {
                    if (!(failure is UnauthorizedAccessException || failure is System.Windows.Automation.ElementNotAvailableException ||
                        failure is ExternalException || failure is InvalidOperationException || failure is ArgumentException ||
                        failure is System.TimeoutException || failure is System.NotSupportedException)) throw;
                    if (!closing) ShowState("Choose one unobstructed area. Exclude private fields and other windows.");
                    return null;
                }
                finally { if(pendingScreenRead==request) pendingScreenRead=null; }
            }
        }

        private void StopScreenExpiry()
        {
            if (screenExpiry==null) return;
            screenExpiry.Stop();
            screenExpiry.Dispose();
            screenExpiry=null;
        }

        private void TrackScreenSelection(AttachedFile file)
        {
            file.ScreenTimeUtc=DateTime.UtcNow;
            if (screenExpiry!=null) return;
            screenExpiry=new System.Windows.Forms.Timer { Interval=1000 };
            screenExpiry.Tick+=delegate { ClearScreenSelections(DateTime.UtcNow,false); };
            screenExpiry.Start();
        }

        private void ClearScreenSelections(DateTime now, bool all)
        {
            bool removed=false;
            for (int i=0;i<orbFiles.Length;i++)
            {
                var file=orbFiles[i];
                if(file==null || !file.ScreenTimeUtc.HasValue || (!all && !file.ExpiredAt(now))) continue;
                removed|=RemoveOrbFiles(i);
            }
            if (!ScreenInUse) StopScreenExpiry();
            if (removed && !closing && !all) ShowState("That screen selection expired. Select again for a fresh reading.");
        }

        private async void TakeArea(string text,CommandSource source,bool look)
        {
            if (pendingScreenRead!=null || !CheckOrbCapacity(1)) return;
            CancelVoice();
            if (voice!=null) voice.SuspendWake(true);
            try
            {
                using(var screenshot=await ReadScreenOnce(Screen.FromPoint(Cursor.Position)))
                {
                    if (screenshot==null || closing || !CanAttachToOrb || !CheckOrbCapacity(1)) return;
                    var file=new AttachedFile("Screenshot",null,null,null,VisionImage.Encode(screenshot));
                    TrackScreenSelection(file);
                    StoreOrbFile(file,VisionImage.Resize(screenshot,128));
                    RefreshOrbContext();
                    ReportVisionNotice(text,"Screenshot attached locally for two minutes.",CommandSource.Desktop,false);
                    if (look)
                        BeginInvoke(new Action(()=>{ if (!closing && ActiveOrbFile==file)
                            Submit("What am I looking at in this screenshot?",source); }));
                }
            }
            catch (Exception error)
            {
                if (!(error is ExternalException || error is InvalidOperationException || error is IOException ||
                    error is ArgumentException || error is System.ComponentModel.Win32Exception)) throw;
                if (!closing) ReportVisionNotice(text, RoninIdentity.Spoken + " could not capture that area. Select a smaller region.",source,false);
            }
            finally
            {
                if (!closing)
                {
                    ApplyVoiceSettings();
                    if (voice!=null) voice.SuspendWake(false);
                }
            }
        }

        private void ReportVisionNotice(string text, string message, CommandSource source, bool speak = true)
        {
            Append("You", text, ink);
            Append(HermesTheme.AssistantName, message, ink);
            if (speak && assistant != null && voice != null && !mute.Checked &&
                (source == CommandSource.Voice || assistant.Preferences.ReadTypedReplies)) voice.ReadAnswer(message);
            ShowState("Ready");
            UpdateActions();
        }
    }
}
