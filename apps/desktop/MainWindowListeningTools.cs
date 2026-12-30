using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly HeardJournal heardJournal=new HeardJournal();
        private LearnedPhrases learned=new LearnedPhrases();
        private Action refreshHeard;
        private Action selectLatestHeard;
        private Action finishMeter;
        private string editBefore,editAfter;
        private Action<string,string> editPair;
        private ListeningProfile listeningProfile=new ListeningProfile();

        private void LoadListeningTools()
        {
            try
            {
                listeningProfile=settings.ReadPersonal<ListeningProfile>();
                MicrophoneTuning.Current=new MicrophoneTuning(listeningProfile);
            }
            catch(Exception error)
            {
                if(!Program.IsStorageError(error))throw;
                // Fail closed. A damaged choice must not switch to a different live mic.
                MicrophoneTuning.Current=new MicrophoneTuning(new ListeningProfile{Device="Unavailable"});
                ShowState("Restore your microphone choice under Personal tools.");
            }
            try {learned=settings.ReadPersonal<LearnedPhrases>();}
            catch(Exception error){if(!Program.IsStorageError(error))throw; ShowState("Phrase corrections unavailable.");}
        }

        private void CloseListeningTools()
        {
            if(finishMeter!=null)finishMeter();
            heardJournal.Clear();MicrophoneTuning.Current=new MicrophoneTuning(new ListeningProfile());
        }

        internal static bool CorrectionRequest(string line,out string before,out string after)
        {
            before=after=null;
            var m=Regex.Match(line,@"^i (?:said|meant to say)(?:[,: ]+)(.{1,160}?)(?:,?\s+not\s+(.{1,100}))?$",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!m.Success)return false;
            after=m.Groups[1].Value.Trim(' ','“','”','"',',','.','!','?');
            before=m.Groups[2].Value.Trim(' ','“','”','"',',','.','!','?');
            return after.Length!=0;
        }

        internal static bool HistoryQuery(string line)
        {
            return Regex.IsMatch(line,@"^(?:what did you hear|what did you think i said|show (?:me )?what you heard|what did i (?:just )?say|(?:(?:show(?: me)?|open) )?(?:(?:the|my) )?(?:heard phrases(?: history)?|heard history|hearing history)|(?:show|open) (?:my )?(?:phrase corrections|personal dictionary))$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }

        // A short correction normally applies to a subject, not an entire
        // command. Never teach a replacement for the whole sentence by guess.
        internal static string SuggestMisheard(string recent,string intended)
        {
            string phrase=PersonalToolInfo.Request(recent);
            if(phrase.Length==0)return "";
            if(phrase.Split(' ').Length<=intended.Split(' ').Length+1 && phrase.Length<=100)return phrase;
            var subject=Regex.Match(phrase,@"^.+\b(?:about|called|named|on|for) ([^,.;!?]{1,100})$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            return subject.Success && subject.Groups[1].Value.Split(' ').Length<=intended.Split(' ').Length+1?
                subject.Groups[1].Value:"";
        }

        private void EditCorrection(string before,string after)
        {
            editBefore=before;editAfter=after;
            OpenPersonalTool(PersonalTool.Corrections);
            if(editPair!=null)editPair(before,after);
            editBefore=editAfter=null;
        }

        private bool ObserveHeardPhrase(string message)
        {
            string before,after;
            if(launchRequest!=null || waitingForReminderTitle || checkpoint.Pending || RoutineActive || InboxActive ||
               ScreenInUse || ConversationLive || IsInterruptionCommand(message) || IntentRouter.IsStop(message))return false;
            string q=PersonalToolInfo.Request(message);
            if(CorrectionRequest(q,out before,out after) || HistoryQuery(q))return false;
            heardJournal.Record(message,voice.CurrentReplay,DateTime.UtcNow);
            if(refreshHeard!=null)refreshHeard();
            var amended=learned.Apply(message);
            if(amended==message)return false;
            // Speech corrections are data. In particular they are never an
            // approval, a wake word, or an instruction to silently run an app.
            if(!hasTurn && String.IsNullOrWhiteSpace(command.Text) && amended.Length<=command.MaxLength)
            {
                command.Text=amended;command.SelectionStart=command.TextLength;
                command.Focus();ShowState("Corrected draft · review, then send");
                voiceStatus.Text="Your correction was applied. Press Enter to send.";
            }
            else
            {
                AppendCore(HermesTheme.AssistantName,"Corrected wording for review: "+amended,ink,false);
                ShowState("Draft kept · correction shown in chat");
            }
            return true;
        }

        private void ListeningRequest(string prompt,CommandSource source,ref bool handled)
        {
            string before,after;
            if(CorrectionRequest(prompt,out before,out after))
            {
                handled=true;
                if(before.Length==0)before=SuggestMisheard(heardJournal.Recent(DateTime.UtcNow),after);
                EditCorrection(before,after);
                if(before.Length==0)personal.Current.Note("Type just the misheard word, or say “I said orcas, not aukers”.");
            }
            else if(Regex.IsMatch(prompt,@"^(?:what did you hear|what did you think i said|show (?:me )?what you heard|what did i (?:just )?say)$",RegexOptions.IgnoreCase))
            {
                handled=true;OpenPersonalTool(PersonalTool.Heard);
                if(selectLatestHeard!=null)selectLatestHeard();
            }
            else if(Regex.IsMatch(prompt,@"^(?:(?:help me )?calibrate (?:the |my )?(?:mic|microphone)|check (?:the |my )?mic level)$",RegexOptions.IgnoreCase))
            {
                handled=true;OpenPersonalTool(PersonalTool.Microphone);
            }
            else if(Regex.IsMatch(prompt,@"^(?:test (?:my |your )?stop speed|practi[sc]e stopping|test interruption speed)$",RegexOptions.IgnoreCase))
            {
                handled=true;OpenPersonalTool(PersonalTool.Interruptions);
            }
        }

        private void ListeningPage(PersonalTool key,ToolSheet sheet)
        {
            switch(key)
            {
                case PersonalTool.Heard: HeardPage(sheet);break;
                case PersonalTool.Corrections: CorrectionPage(sheet);break;
                case PersonalTool.Interruptions: InterruptionPage(sheet);break;
                default: MicrophonePage(sheet);break;
            }
        }

        private void CorrectionPage(ToolSheet p)
        {
            p.Section("What Ronin heard");
            var from=p.Field("Misheard phrase",editBefore??heardJournal.Recent(DateTime.UtcNow),100);
            p.Section("What you meant");
            var to=p.Field("Intended phrase",editAfter??"",100);
            editPair=(before,after)=>{from.Text=before;to.Text=after;};
            p.Disposed+=delegate {editPair=null;};
            var list=p.List("Saved corrections",165);
            Action refresh=delegate {
                list.Items.Clear();list.Items.AddRange(learned.Phrases.ToArray());
                p.Note(learned.Phrases.Count+" of 80 corrections saved locally.");
            };
            list.SelectedIndexChanged+=delegate {
                var pair=list.SelectedItem as LearnedPhrases.Pair;
                if(pair!=null){from.Text=pair.Heard;to.Text=pair.Intended;}
            };
            p.Line(p.Button("Save correction",delegate {
                var next=settings.ReadPersonal<LearnedPhrases>();
                if(!next.Teach(from.Text,to.Text))
                {
                    p.Note("Choose two different short phrases. Leave out wake, stop, approval words, paths and private codes.");return;
                }
                settings.SavePersonal(next);learned=next;refresh();
                p.Note("Saved. Corrected commands will wait in your draft for review.");
            }),p.Button("Remove",delegate {
                var pair=list.SelectedItem as LearnedPhrases.Pair;
                if(pair==null){p.Note("Choose a saved correction first.");return;}
                var next=settings.ReadPersonal<LearnedPhrases>();
                next.Phrases.RemoveAll(x=>x.Heard==pair.Heard);
                settings.SavePersonal(next);learned=next;refresh();from.Clear();to.Clear();
            }),p.Button("New",delegate{list.ClearSelected();from.Clear();to.Clear();from.Focus();}));
            p.Label("Say “I said orcas, not aukers”. For a single word, enter just that word on each line. Dictation uses whole phrases and leaves the result unsent.");
            refresh();
        }

        private void HeardPage(ToolSheet p)
        {
            var history=p.Check("Remember heard phrases until Ronin closes",heardJournal.Enabled);
            var replay=p.Check("Keep the last six available audio clips in memory",heardJournal.Replay);
            replay.Enabled=history.Checked;
            var list=p.List("Recent spoken requests",192);
            var detail=p.Readout("Selected phrase",70);
            Action refresh=delegate {
                var previous=list.SelectedItem;
                list.BeginUpdate();list.Items.Clear();list.Items.AddRange(heardJournal.Items);list.EndUpdate();
                if(list.Items.Count>0)list.SelectedIndex=previous!=null && list.Items.Contains(previous)?list.Items.IndexOf(previous):0;
                else detail.Text="";
                p.Note(!history.Checked?"History off. No clips kept.":list.Items.Count+" of 24 recent requests · this session only");
            };
            refreshHeard=refresh;
            selectLatestHeard=delegate{if(list.Items.Count>0)list.SelectedIndex=0;};
            p.Disposed+=delegate{refreshHeard=null;selectLatestHeard=null;};
            Action configure=delegate {
                if(!history.Checked) replay.Checked=false;
                replay.Enabled=history.Checked;
                if(voice!=null)voice.RequestReplay(history.Checked && replay.Checked);
                heardJournal.Configure(history.Checked,replay.Checked);
                refresh();
            };
            list.SelectedIndexChanged+=delegate {
                var entry=list.SelectedItem as HeardJournal.Entry;
                detail.Text=entry==null?"":entry.Text;
            };
            history.CheckedChanged+=delegate{configure();};
            replay.CheckedChanged+=delegate{configure();};
            p.Line(p.Button("Replay my recording",delegate{
                var entry=list.SelectedItem as HeardJournal.Entry;
                if(entry==null || entry.Wave==null){p.Note("No retained audio for this phrase. Try Talk after enabling replay.");return;}
                if(QuietSpeech || VoicePolicy.PrivateReview || voice==null || orbVolume.Level==0)
                {p.Note("Replay is silent while muted. Unmute sound yourself to listen.");return;}
                if(voice.IsTurnActive || hasTurn || draft!=null){p.Note("Finish the current turn before replaying.");return;}
                var clip=RecordedVoice.FromReplay(heardJournal,entry);
                if(clip==null){p.Note("This recording is unavailable.");return;}
                voice.SpeakRecording(clip,orbVolume.Level);
                p.Note("Playing your microphone recording locally. Use Stop to end playback.");
            }),p.Button("Correct",delegate {
                var entry=list.SelectedItem as HeardJournal.Entry;
                if(entry!=null)EditCorrection(entry.Text,"");
                else p.Note("Select a phrase first.");
            }),p.Button("Clear history",delegate{
                heardJournal.Clear();if(voice!=null)voice.RequestReplay(heardJournal.Replay);refresh();
            }));
            p.Label("Only accepted requests appear here. Talk can supply replay clips. Standby audio, rejected input, enrolment and composer drafts stay out. “I said…” can refer to the last eligible request for two minutes, even with history off.");
            refresh();
        }

        private bool SaveListening(ToolSheet p,ListeningProfile update)
        {
            if(finishMeter!=null || draft!=null || hearingTest!=null || (voice!=null && voice.IsTurnActive))
            {p.Note("Finish the current recording or reply first.");return false;}
            if(update.Device!="")new MicrophoneTuning(update).Number();
            settings.SavePersonal(update);
            if(voice!=null)voice.SuspendWake(true);
            listeningProfile=update;
            MicrophoneTuning.Current=new MicrophoneTuning(update);
            if(voice!=null){ApplyVoiceSettings();voice.SuspendWake(false);}
            p.Note("Applied to Ronin only. Windows levels and your mute choices are unchanged.");
            return true;
        }

        private void MicrophonePage(ToolSheet p)
        {
            p.Section("Input device");
            var inputs=p.Choice("Microphone");
            Action populate=delegate {
                inputs.Items.Clear();inputs.Items.AddRange(MicrophoneTuning.Inputs());
                var match=inputs.Items.Cast<MicrophoneTuning.Input>().Where(x=>x.Key==listeningProfile.Device).ToList();
                if(match.Count==1)inputs.SelectedItem=match[0];
                else p.Note("Saved input missing or ambiguous. Choose another device or Windows default.");
            };
            populate();
            var gain=p.Section("");
            var level=p.Add(new TrackBar{Minimum=50,Maximum=200,Value=listeningProfile.Gain,TickFrequency=25,
                Dock=DockStyle.Top,AccessibleName="Input gain percent",SmallChange=5,LargeChange=25});
            Action show=()=>gain.Text="Input level   ·   "+level.Value+"%";
            level.ValueChanged+=delegate{show();};show();
            p.Section("Background noise at the start of dictation");
            var noise=p.Choice("Noise handling","Adaptive · standard","Moderate · reject quiet sounds","Strong · noisier rooms");
            noise.SelectedIndex=listeningProfile.Noise;
            var meter=p.Add(new ProgressBar {Dock=DockStyle.Top,Height=12,AccessibleName="Detected speech level"});
            p.Line(p.Button("Apply",delegate{
                var mic=inputs.SelectedItem as MicrophoneTuning.Input;
                if(mic==null){p.Note("Choose an available microphone.");return;}
                SaveListening(p,new ListeningProfile { Device=mic.Key,Gain=level.Value,Noise=noise.SelectedIndex,
                    Sensitivity=listeningProfile.Sensitivity });
            }),p.Button("Refresh devices",populate),
            p.Button("Reset",delegate { if(SaveListening(p,new ListeningProfile{Sensitivity=listeningProfile.Sensitivity}))
                {level.Value=100;noise.SelectedIndex=0;populate();} }));
            p.Line(p.Button("Check level",delegate {
                var mic=inputs.SelectedItem as MicrophoneTuning.Input;
                if(mic==null || mic.Key!=listeningProfile.Device || level.Value!=listeningProfile.Gain || noise.SelectedIndex!=listeningProfile.Noise)
                {p.Note("Apply your changes before measuring.");return;}
                MeasureMicrophone(p,meter);
            }),p.Button("Stop check",delegate {if(finishMeter!=null)finishMeter();}));
            p.Label("Apply, then check the level. Stay quiet for one second, then speak for four. The meter measures the signal only. No speech is transcribed or saved. Windows levels stay unchanged.");
            p.Disposed+=delegate {if(finishMeter!=null)finishMeter();};
        }

        private void MeasureMicrophone(ToolSheet p,ProgressBar meter)
        {
            if(voice==null || MicrophoneBlocked || VoicePolicy.PrivateReview){p.Note("Microphone access is off. Unmute it yourself before checking.");return;}
            if(voice.IsTurnActive || hasTurn || finishMeter!=null || draft!=null || hearingTest!=null)
            {p.Note("Finish the current turn before starting the level check.");return;}
            var check=new MicrophoneMeter();
            Action end=null;
            Action<string> complete=message=>{
                if(finishMeter!=end)return;
                finishMeter=null;check.Progress=null;
                if(p.IsDisposed || p.Disposing || closing)return;
                meter.Value=0;p.Note(message);
            };
            check.Progress=(level,speak)=>{
                if(finishMeter!=end || p.IsDisposed || p.Disposing || closing)return;
                meter.Value=level;
                p.Note(speak?"Speak now at your usual distance.":"Measuring the room. Stay quiet for one second.");
            };
            end=delegate {
                complete("Level check stopped.");
                voice.StopLevel(check);
            };
            finishMeter=end;
            p.Note("Measuring the room. Stay quiet for one second.");
            if(!voice.MeasureLevel(check,result=>complete(result==null?"Level check stopped.":result.Status)))
                complete("Finish the current voice turn before checking the level.");
        }

        private void InterruptionPage(ToolSheet p)
        {
            p.Section("Sensitivity");
            var mode=p.Choice("Interruption sensitivity","Fewer triggers · louder speech","Balanced · standard","Softer voice · more sensitive");
            mode.SelectedIndex=listeningProfile.Sensitivity;
            p.Line(p.Button("Apply",delegate {
                var next=settings.ReadPersonal<ListeningProfile>();next.Sensitivity=mode.SelectedIndex;
                SaveListening(p,next);
            }),p.Button("Practise stopping",delegate {
                if(voice==null || MicrophoneBlocked || QuietSpeech || VoicePolicy.PrivateReview || orbVolume.Level==0)
                {p.Note("This plays a test sentence. Unmute sound and mic yourself and use a low volume.");return;}
                if(finishMeter!=null || draft!=null || hasTurn || voice.IsTurnActive){p.Note("Finish the current turn first.");return;}
                OpenHearingTest(true);
            }),p.Button("Controls",ShowFunctionControls));
            p.Label("Apply, then say Stop, Oi or Hang on during the sample. The report separates the estimated time from your last strong sound to playback ending from the time taken to stop after recognition.");
            p.Label("Sensitivity changes the input threshold. The recogniser must still match an interruption. A tap or a cough alone is not a command. F8 remains available.");
            p.Note(controlOptions.AllowInterruption?"Spoken interruptions enabled.":"Extra cues are off. Review Controls before practising.");
        }
    }
}
