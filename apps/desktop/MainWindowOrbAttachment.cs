using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private readonly AttachedFile[] orbFiles = new AttachedFile[4];
        private CancellationTokenSource attachmentWork;
        private CancellationTokenSource downloadWait;
        private int activeOrbSlot;
        private static readonly Regex FileQuestion = new Regex(
            @"^(?:(?:could|can) you )?(?:summari[sz]e|describe|explain|tell me (?:about|what)|what|which|how|does|do|is|are|where|when|who)\b",
            RegexOptions.CultureInvariant);
        private static readonly Regex FileReference = new Regex(
            @"\b(?:it|this|that|these|those|they|them|both|files?|documents?|attachments?|pdfs?|images?)\b",
            RegexOptions.CultureInvariant);
        private static readonly Regex BothFiles = new Regex(@"\b(?:these|those|they|them|both|files|documents|attachments|pdfs|images)\b",
            RegexOptions.CultureInvariant);

        private AttachedFile ActiveOrbFile { get { return orbFiles[activeOrbSlot]; } }
        private int OrbFileCount { get { return orbFiles.Count(f=>f!=null); } }

        private void InitializeOrbDrop()
        {
            core.AllowDrop = true;
            core.DragEnter += SetOrbDropEffect;
            core.DragOver += SetOrbDropEffect;
            core.DragLeave += (_, __) => core.SetDropTarget(false);
            core.DragDrop += DropOnOrb;
            core.AttachmentRemoveRequested += () => ClearOrbAttachment(CommandSource.Desktop, 0);
            core.ExtraRemoveRequested += index => ClearOrbAttachment(CommandSource.Desktop,index);
            core.ComparisonRemoveRequested += () => ClearOrbAttachment(CommandSource.Desktop, 1);
        }

        private void AddOrbAttachmentMenu(ToolStripDropDown items)
        {
            var group = new ToolStripMenuItem("Attachments") { DropDown = HermesTheme.Menu() };
            group.DropDownItems.Add("Choose files…", null, async delegate
            {
                if (!CanAttachToOrb) return;
                using (var picker = new OpenFileDialog { CheckFileExists = true, RestoreDirectory = true, Multiselect = true,
                    Filter = "All files|*.*|Images and documents|*.png;*.jpg;*.jpeg;*.bmp;*.docx;*.pdf;*.xlsx;*.pptx;*.txt;*.md;*.csv;*.log;*.json", DereferenceLinks = false,
                    Title = "Attach up to four files to " + RoninIdentity.Spoken })
                {
                    if (picker.ShowDialog(this) != DialogResult.OK || !CanAttachToOrb) return;
                    try { await LoadOrbFilesAsync(picker.FileNames); }
                    catch (Exception error) { DisplayAttachmentError(error); }
                }
            });
            group.DropDownItems.Add("Wait for a download…", null, async delegate
            {
                if (downloadWait != null || !CanAttachToOrb || !CheckOrbCapacity(1)) return;
                using (var picker = new OpenFileDialog { CheckFileExists = true, RestoreDirectory = true,
                    Filter = "Active browser downloads|*.crdownload;*.part", DereferenceLinks = false,
                    Title = "Attach when the browser finishes and removes the temporary extension" })
                {
                    if (picker.ShowDialog(this) == DialogResult.OK && CanAttachToOrb) await QueueDownloadAsync(picker.FileName);
                }
            });
            group.DropDownItems.Add("Paste screenshot", null, delegate
            {
                if (!CanAttachToOrb || !CheckOrbCapacity(1)) return;
                try
                {
                    using (var image = Clipboard.GetImage())
                    {
                        if (image == null) ReportAttachment("Copy a screenshot first, then choose Paste screenshot.", false);
                        else AddOrbBitmap(image);
                    }
                }
                catch (Exception error) { DisplayAttachmentError(error); }
            });
            var read = group.DropDownItems.Add("Read this", null, delegate { Submit("read this"); });
            var summary = group.DropDownItems.Add("Summarise", null, delegate { Submit(OrbFileCount >= 2 ? "summarise these files" : "summarise this file"); });
            var compare = group.DropDownItems.Add("Compare these", null, delegate { Submit("compare these"); });
            var assignment = group.DropDownItems.Add("Check my assignment", null, delegate { Submit("Check my assignment"); });
            var result = group.DropDownItems.Add("View last reply", null, delegate { ViewOrbReply(); });
            var clear = group.DropDownItems.Add("Clear attachments", null, delegate { Submit("clear attachments"); });
            group.DropDownOpening += delegate {
                compare.Visible = items != orbMenu;
                compare.Enabled = OrbFileCount >= 2 && !hasTurn;
                assignment.Enabled = compare.Enabled && OrbFileCount==2 && assistant != null;
                read.Enabled = summary.Enabled = clear.Enabled = OrbFileCount != 0 && !hasTurn;
                result.Enabled = !string.IsNullOrEmpty(lastReply);
            };
            items.Items.Add(group);
        }

        private void ViewOrbReply()
        {
            if (string.IsNullOrWhiteSpace(lastReply)) return;
            using (var viewer = UtilityWindow(RoninIdentity.Display + " · Last reply", new Size(430, 250)))
            {
                var content = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                    BackColor = surface, ForeColor = ink, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill,
                    Text = lastReply.Replace("\r\n", "\n").Replace("\n", Environment.NewLine), AccessibleName = "Last reply" };
                viewer.Controls.Add(content);
                viewer.KeyPreview = true;
                viewer.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) viewer.Close(); };
                viewer.Shown += delegate { content.Select(0, 0); };
                viewer.ResumeLayout(true);
                viewer.ShowDialog(this);
            }
        }

        private void SetOrbDropEffect(object sender, DragEventArgs e)
        {
            bool allowed = CanAttachToOrb && OrbFileCount < orbFiles.Length && (e.AllowedEffect & DragDropEffects.Copy) != 0 && e.Data != null &&
                (e.Data.GetDataPresent(DataFormats.FileDrop, false) || e.Data.GetDataPresent(DataFormats.Bitmap, false));
            e.Effect = allowed ? DragDropEffects.Copy : DragDropEffects.None;
            core.SetDropTarget(allowed);
        }

        private bool CanAttachToOrb
        {
            get { return !closing && !hasTurn && !RoutineActive && launchRequest == null && !checkpoint.Pending && !InboxActive && hearingTest == null; }
        }

        private bool CheckOrbCapacity(int count)
        {
            if (count > 0 && count + OrbFileCount <= orbFiles.Length) return true;
            ReportAttachment(OrbFileCount > 0 ? "The orb holds up to four files. Remove a file to make room." :
                "Choose up to four files to attach.", false);
            return false;
        }

        private async void DropOnOrb(object sender, DragEventArgs e)
        {
            core.SetDropTarget(false);
            if (!CanAttachToOrb || e.Data == null || (e.AllowedEffect & DragDropEffects.Copy) == 0) return;
            try
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop, false))
                {
                    var files = e.Data.GetData(DataFormats.FileDrop, false) as string[];
                    if (files != null) await LoadOrbFilesAsync(files);
                }
                else if (e.Data.GetDataPresent(DataFormats.Bitmap, false) && CheckOrbCapacity(1))
                {
                    var bitmap = e.Data.GetData(DataFormats.Bitmap, false) as Bitmap;
                    if (bitmap != null) AddOrbBitmap(bitmap);
                }
            }
            catch (Exception error) { DisplayAttachmentError(error); }
        }

        private async Task QueueDownloadAsync(string path)
        {
            if (downloadWait != null || closing) return;
            using (var pending = new CancellationTokenSource(TimeSpan.FromMinutes(15)))
            {
                downloadWait = pending;
                NoteActivity("Waiting for download");
                ShowState("Waiting for download · Stop to cancel");
                UpdateActions();
                try
                {
                    using (var ready = await Task.Run(() => LocalPaths.WaitForDownload(path,pending.Token),pending.Token))
                    {
                        await WaitForQuietAsync(() => !CanAttachToOrb || multiWork != null || (voice != null && voice.IsTurnActive), pending.Token);
                        if (closing || !CheckOrbCapacity(1)) return;
                        await LoadOrbFilesAsync(new[] { ready.Pathname });
                        if (!closing && !pending.IsCancellationRequested && ActiveOrbFile != null &&
                            String.Equals(ActiveOrbFile.Path,ready.Pathname,StringComparison.OrdinalIgnoreCase))
                            NoteActivity("Download attached",Path.GetFileName(ready.Pathname));
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!closing) { NoteActivity("Download wait ended"); ShowState("Download wait ended · the browser was left alone"); }
                }
                catch (Exception error) { NoteActivity("Download unavailable"); DisplayAttachmentError(error); }
                finally { downloadWait = null; if (!closing) UpdateActions(); }
            }
        }

        internal static async Task WaitForQuietAsync(Func<bool> busy, CancellationToken token)
        {
            while (busy()) await Task.Delay(120,token);
            token.ThrowIfCancellationRequested();
        }

        private async Task LoadOrbFilesAsync(string[] paths)
        {
            if (!CheckOrbCapacity(paths.Length)) return;
            using (var lifetime = new CancellationTokenSource())
            {
                attachmentWork = lifetime;
                hasTurn = true;
                ShowState(paths.Length == 1 ? "Reading attachment" : "Reading " + paths.Length + " attachments");
                UpdateActions();
                var files = new List<AttachedFile>(2);
                var thumbnails = new List<Image>(2);
                try
                {
                    var known = new HashSet<string>(orbFiles.Where(file => file != null && file.Path != null).Select(file => file.Path),
                        StringComparer.OrdinalIgnoreCase);
                    await Task.Run(() =>
                    {
                        foreach (var path in paths)
                        {
                            using (var file = OrbAttachment.Read(path, lifetime.Token))
                            {
                                if (!known.Add(file.Pathname)) throw new InvalidDataException("That file is already attached.");
                                byte[] image = file.Photo == null ? null : VisionImage.Encode(file.Photo);
                                files.Add(new AttachedFile(file, image));
                                thumbnails.Add(file.Thumbnail());
                            }
                        }
                    }, lifetime.Token);
                    if (closing || lifetime.IsCancellationRequested) return;
                    for (int i = 0; i < files.Count; i++)
                    {
                        StoreOrbFile(files[i], thumbnails[i]);
                        thumbnails[i] = null;
                    }
                    RefreshOrbContext();
                }
                catch (OperationCanceledException) { }
                finally
                {
                    foreach (var thumbnail in thumbnails) if (thumbnail != null) thumbnail.Dispose();
                    attachmentWork = null;
                    hasTurn = false;
                    if (!closing) UpdateActions();
                }
                if (!closing && !lifetime.IsCancellationRequested) AnnounceOrbFiles(files);
            }
        }

        private void AddOrbBitmap(Image image)
        {
            using (var normalized = OrbAttachment.CopyPhoto(image, "Screenshot"))
            {
                var file = new AttachedFile(normalized, VisionImage.Encode(normalized.Photo));
                StoreOrbFile(file, normalized.Thumbnail());
                RefreshOrbContext();
                AnnounceOrbFiles(new[] { file });
            }
        }

        private void StoreOrbFile(AttachedFile file, Image thumbnail)
        {
            int slot = Array.IndexOf(orbFiles,null);
            if (slot<0) { if(thumbnail!=null)thumbnail.Dispose(); throw new InvalidDataException("All four slots are in use."); }
            orbFiles[slot] = file;
            activeOrbSlot = slot;
            SetOrbThumbnail(slot, thumbnail);
        }

        private void SetOrbThumbnail(int slot, Image thumbnail)
        {
            core.SetFileThumbnail(slot, thumbnail);
        }

        private void RefreshOrbContext()
        {
            var file = ActiveOrbFile;
            if (file == null || file.Image == null) file = orbFiles.FirstOrDefault(item => item != null && item.Image != null);
            if (assistant != null)
            {
                if (file == null) assistant.Engine.Images.Clear();
                else assistant.Engine.Images.Set(file.Image);
                assistant.LastQuestion = null;
                assistant.LastAnswer = null;
            }
            workQuestion = null;
        }

        private GemmaConversationProvider FileProvider { get { return assistant==null ? new GemmaConversationProvider(automatic:true) : assistant.Chat; } }

        private CancellationTokenSource warmingVision;
        private readonly System.Diagnostics.Stopwatch lastVisionLoad = new System.Diagnostics.Stopwatch();

        private async void PrepareOrbVision()
        {
            if (warmingVision != null || (lastVisionLoad.IsRunning && lastVisionLoad.ElapsedMilliseconds < 60000)) return;
            using (var source = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
            {
                warmingVision = source;
                try
                {
                    await WaitForQuietAsync(() => voice != null && voice.IsTurnActive, source.Token);
                    if (closing || !orbFiles.Any(f => f != null && f.Image != null)) return;
                    if (await FileProvider.PrepareVisionAsync(source.Token) && !source.IsCancellationRequested)
                        lastVisionLoad.Restart();
                }
                catch (OperationCanceledException) { }
                finally { warmingVision = null; }
            }
        }

        private void AnnounceOrbFiles(IEnumerable<AttachedFile> files)
        {
            if (assistant!=null && !VoicePolicy.Isolated && !assistant.Preferences.CommandsOnly && files.Any(file => file.Image != null) && (MicrophoneBlocked && QuietSpeech)==false) PrepareOrbVision();
            string action = files.Any(f => f.DetailsOnly) ? "I can keep a reference to that file, sir, but can’t read its contents." :
                OrbFileCount > 2 ? OrbFileCount+" files are ready. Say “Compare these.”" :
                OrbFileCount == 2 ? "Both files are ready, sir. Say “Compare these.”" : "What shall I do with this, sir?";
            action = AddressLine(action);
            string names = string.Join("\n", files.Select(file => file.Name + " attached." + (file.Coverage == null ? "" : " " + file.Coverage)));
            ReportFileText(names + " " + action, false);
            if (voice == null || QuietSpeech) return;
            voice.ReadAnswer(action);
            if (assistant != null && assistant.Preferences.HandsFree && !MicrophoneBlocked)
                voice.ListenAfterReply();
        }

        private void CancelAttachmentWork()
        {
            pageChange = null;
            if (downloadWait != null) downloadWait.Cancel();
            if (attachmentWork != null) attachmentWork.Cancel();
        }

        private async Task<bool> HandleOrbAttachmentAsync(string input, CommandSource source, bool fromComposer)
        {
            string phrase = IntentRouter.WithoutClosingPlease(IntentRouter.CommandText(input).TrimEnd('.', '?', '!').ToLowerInvariant());
            bool compare = RequestPart.ComparesAttachments(phrase) ||
                (OrbFileCount >= 2 && (phrase == "what changed" || phrase == "what are the differences"));
            bool clearAll = Regex.IsMatch(phrase,@"\A(?:please )?(?:clear|remove|detach) (?:(?:both|all|the|all four|all 4) )?(?:the )?(?:files|images|attachments)(?: from (?:the |your )?orb)?\z") || phrase == "clear the orb";
            if ((clearAll || compare) && OrbFileCount>2 && Regex.IsMatch(phrase,@"\b(?:both|two|2)\b"))
            {
                ReportAttachment("Which two? There are "+OrbFileCount+" attachments. Say “Clear all attachments” or “Compare all” for the whole set.",ShouldReadAttachment(source));
                return true;
            }
            bool clear = phrase == "clear attachment" || phrase == "clear the attachment" || phrase == "remove the attachment" ||
                phrase == "remove that file from your orb" || phrase == "remove the file from your orb" ||
                phrase == "remove this file from the orb" || phrase == "remove the file from the orb" ||
                phrase == "remove that from your orb" || phrase == "detach the file" || phrase == "detach this file";
            int? removeSlot = null;
            if (phrase == "remove file one" || phrase == "remove file 1" || phrase == "remove the first file") removeSlot = 0;
            if (phrase == "remove file two" || phrase == "remove file 2" || phrase == "remove the second file") removeSlot = 1;
            if (phrase == "remove file three" || phrase == "remove file 3" || phrase == "remove the third file") removeSlot = 2;
            if (phrase == "remove file four" || phrase == "remove file 4" || phrase == "remove the fourth file") removeSlot = 3;
            var file = ActiveOrbFile;
            if (compare || clearAll || clear || removeSlot.HasValue)
            {
                if (fromComposer) command.Clear();
                if (compare)
                {
                    if (OrbFileCount >= 2)
                    {
                        var batch = orbFiles.Where(item=>item!=null).ToArray();
                        await RunAttachmentTurnAsync(input, source,
                            batch.All(item=>item.Image!=null) ? "Comparing images locally" : "Comparing attachments",
                            TimeSpan.FromSeconds(90),
                            (token, chunk) => {
                                var model = FileProvider;
                                return Task.Run(() => OrbFileComparison.CompareBatchAsync(batch, token, model, chunk), token);
                            });
                    }
                    else
                    {
                        Append("You", input, ink);
                        ReportAttachment("Attach two files to the orb, then say “Compare these.”", ShouldReadAttachment(source));
                    }
                }
                else
                {
                    Append("You", input, ink);
                    if (clear && OrbFileCount >= 2)
                        ReportAttachment("Which file? Say “Remove file” and its number, or “Clear attachments.”", ShouldReadAttachment(source));
                    else
                        ClearOrbAttachment(source, removeSlot ?? (clear && file != null ? activeOrbSlot : (int?)null));
                }
                return true;
            }

            if (file == null) return false;
            if (phrase == "save for later" || phrase == "save this for later" || phrase == "keep this for later")
            {
                if (fromComposer) command.Clear();
                try { ReportAttachment(SaveOrbAttachment(file), ShouldReadAttachment(source)); }
                catch (Exception error)
                {
                    if (!Program.IsStorageError(error)) throw;
                    ReportAttachment("Local inbox storage is unavailable.", ShouldReadAttachment(source));
                }
                return true;
            }

            bool read = phrase == "read this" || phrase == "read the file" || phrase == "read this file" || phrase == "read this document";
            var selected = read ? new[] { file } : AttachmentQuestionTargets(phrase, input, source, orbFiles, activeOrbSlot);
            if (selected == null) return false;
            if (fromComposer) command.Clear();
            if (read && file.Text != null)
            {
                Append("You", input, ink);
                string excerpt = OrbAttachment.Excerpt(file.Text, 560);
                ReportFileText(excerpt + (excerpt.Length == file.Text.Length ? "" : "\n\nMore text follows in the original file."),
                    ShouldReadAttachment(source));
            }
            else
            {
                if (selected.Any(item => item == null))
                    ReportAttachment("There is no file attached in that slot.", ShouldReadAttachment(source));
                else
                    await AskAttachmentAsync(input, phrase, source, selected);
            }
            return true;
        }

        private async Task AskAttachmentAsync(string input, string phrase, CommandSource source, AttachedFile[] selected)
        {
            currentFileQuestion = phrase;
            await RunAttachmentTurnAsync(input, source,
                selected.Length == 1 && selected[0].Image != null ? "Reading image locally" : "Reading attached files",
                TimeSpan.FromSeconds(75),
                (token, chunk) => OrbFileComparison.AnswerAsync(phrase, selected, token,
                    FileProvider, chunk));
        }

        internal static AttachedFile[] AttachmentQuestionTargets(string phrase, string input, CommandSource source,
            AttachedFile[] files, int active)
        {
            if (!FileQuestion.IsMatch(phrase) || !FileReference.IsMatch(phrase)) return null;
            if (IntentRouter.Route(new CommandRequest(Guid.NewGuid(), source, CommandScope.LocalSystem,
                input, CultureInfo.CurrentUICulture)) != null) return null;
            var selected=new List<AttachedFile>();
            string[] numbers={"one","two","three","four"}, ordinals={"first","second","third","fourth"};
            for(int i=0;i<4;i++)
                if(Regex.IsMatch(phrase,@"\b(?:(?:file|image|document|attachment) (?:"+numbers[i]+"|"+(i+1)+")|"+ordinals[i]+@" (?:file|image|document|attachment))\b"))
                    selected.Add(i<files.Length ? files[i] : null);
            if(selected.Count!=0)return selected.ToArray();
            return BothFiles.IsMatch(phrase) ? files.Where(item => item != null).ToArray() : new[] { files[active] };
        }

        private string CheckAssignmentPair(string phrase, bool missing)
        {
            var pair=orbFiles.Where(item=>item!=null).ToArray();
            if(pair.Length>2) return "Keep just the brief and your draft attached so I can check the right pair.";
            return AssignmentCheck.Answer(pair.ElementAtOrDefault(0),pair.ElementAtOrDefault(1),phrase,missing);
        }

        private bool ShouldReadAttachment(CommandSource source)
        {
            return source == CommandSource.Voice || (assistant != null && assistant.Preferences.ReadTypedReplies);
        }

        private void ClearOrbAttachment(CommandSource source, int? slot)
        {
            if (closing) return;
            bool removed = RemoveOrbFiles(slot);
            ReportAttachment(removed ? (slot.HasValue ? "Attachment cleared." : "Attachments cleared.") :
                "There is no file attached in that slot.", ShouldReadAttachment(source));
        }

        private bool RemoveOrbFiles(int? slot)
        {
            bool removed = false;
            for (int i = 0; i < orbFiles.Length; i++)
            {
                if ((slot.HasValue && slot.Value != i) || orbFiles[i] == null) continue;
                if (orbFiles[i] == guidedRegion) { guidedRegion = null; previousInstruction = null; remainingInstructions = new string[0]; }
                if (orbFiles[i].ScreenTimeUtc.HasValue && orbFiles[i].Image!=null)
                    Array.Clear(orbFiles[i].Image,0,orbFiles[i].Image.Length);
                orbFiles[i] = null;
                SetOrbThumbnail(i, null);
                removed = true;
            }
            if (removed)
            {
                if (orbFiles[activeOrbSlot] == null) activeOrbSlot = Math.Max(0,Array.FindIndex(orbFiles,item=>item!=null));
                CancelAttachmentWork();
                if (warmingVision != null && !orbFiles.Any(file => file != null && file.Image != null)) warmingVision.Cancel();
                RefreshOrbContext();
            }
            return removed;
        }

        private string SaveOrbAttachment(AttachedFile item)
        {
            if (settings == null) return "Local inbox storage is unavailable.";
            const string prefix = "File to revisit: ";
            string path = item.Path;
            string relative = null;
            if (path == null && assistant != null)
            {
                byte[] image = item.Image;
                if (image == null) return "Attach a file or screenshot first.";
                var folder = Program.ValidateDataDirectory(Path.Combine(assistant.DataDirectory, "Saved attachments"));
                Directory.CreateDirectory(folder);
                using (var saved = Directory.EnumerateFiles(folder, "Screenshot-*").GetEnumerator())
                {
                    int count = 0;
                    while (count < 10 && saved.MoveNext()) count++;
                    if (count >= 10) return "The Saved attachments folder is full. Move a saved screenshot before adding another.";
                }
                string extension = image[0] == 0x89 ? ".png" : ".jpg";
                relative = "Screenshot-" + Guid.NewGuid().ToString("N") + extension;
                path = Path.Combine(folder, relative);
                using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(image, 0, image.Length);
            }

            string note = path != null && prefix.Length + path.Length <= 180 ? prefix + path :
                OrbAttachment.Excerpt(relative == null ? "File to revisit: " + item.Name :
                    "Screenshot in Saved attachments: " + relative, 180);
            bool savedReference = false;
            try
            {
                savedReference = settings.CaptureThought(note);
                if (!savedReference) return "Could not save the reference. Check that the inbox has room.";
            }
            finally
            {
                if (!savedReference && relative != null && File.Exists(path)) File.Delete(path);
            }
            return relative == null ? "Saved a reference to the file in your inbox." :
                "Screenshot saved locally in Saved attachments. I added its location to your inbox.";
        }

        private async Task RunAttachmentTurnAsync(string input, CommandSource source, string status, TimeSpan timeout,
            Func<CancellationToken, Action<string>, Task<string>> operation)
        {
            using (var lifetime = new CancellationTokenSource())
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            using (var reading = new System.Windows.Forms.Timer { Interval = 1000 })
            {
                deadline.CancelAfter(timeout);
                bool screenOrigin = ScreenInUse;
                attachmentWork = lifetime;
                hasTurn = true;
                var id = Guid.NewGuid();
                lock (previewGate) { previewTurn = id; }
                BeginTurnVoice(source, id);
                Append("You", input, ink);
                ShowState(status);
                UpdateActions();

                // The first image can take several seconds even with a warm chat model.
                // Report elapsed time, never a made-up percentage. A newer status always wins.
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                string caption = status;
                int streaming = 0;
                reading.Tick += delegate
                {
                    if (closing || IsDisposed || deadline.IsCancellationRequested || attachmentWork != lifetime ||
                        this.status.Text != caption)
                    {
                        reading.Stop();
                        return;
                    }
                    if (Volatile.Read(ref streaming) != 0)
                    {
                        reading.Stop();
                        ShowState("Replying");
                        return;
                    }
                    caption = status + " · " + (elapsed.ElapsedMilliseconds / 1000) + " s · Esc to cancel";
                    ShowState(caption);
                };
                reading.Start();
                string response = null;
                TurnState state = TurnState.Complete;
                try
                {
                    response = await operation(deadline.Token, chunk => {
                        if (String.IsNullOrEmpty(chunk) || deadline.IsCancellationRequested) return;
                        Interlocked.Exchange(ref streaming, 1);
                        PostPreview(id, chunk);
                    });
                    deadline.Token.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(response))
                    {
                        response = "The local model returned an empty reply.";
                        state = TurnState.Unavailable;
                    }
                }
                catch (OperationCanceledException)
                {
                    state = lifetime.IsCancellationRequested ? TurnState.Stopped : TurnState.TimedOut;
                    response = state == TurnState.Stopped ? null : "That took too long. Try a smaller file or image.";
                }
                catch (ProviderException error)
                {
                    // An aborted HTTP request can surface as a transport error after Esc.
                    state = lifetime.IsCancellationRequested ? TurnState.Stopped :
                        deadline.IsCancellationRequested ? TurnState.TimedOut : TurnState.Unavailable;
                    response = state == TurnState.Stopped ? null : state == TurnState.TimedOut ?
                        "That took too long. Try a smaller file or image." : error.Message;
                }
                finally { reading.Stop(); attachmentWork = null; currentFileQuestion = null; hasTurn = false; }
                if (closing) return;
                if (FinishPageRevision(lifetime)) return;
                if (state == TurnState.Complete) RenderPreview(id);
                else
                {
                    HidePreview();
                    ClearSpokenStream();
                    if (voice != null) voice.Stop();
                }
                ClosePreviewInput();
                if (response != null)
                {
                    PresentReplyCore(id, response, state == TurnState.Complete, false);
                    MarkLocalReply(response, screenOrigin ? ReplySource.Screen : ReplySource.File);
                }
                ShowState(ResultStatus(state));
                CompleteTurnVoice(new TurnResult(id, state, response ?? "Stopped."));
                UpdateActions();
            }
        }

        private void ReportAttachment(string message, bool speak)
        {
            Append(HermesTheme.AssistantName, message, ink);
            lastReply = message;
            ShowState(OrbFileCount > 0 ? "Attachment ready" : "Ready");
            if (speak && voice != null && !QuietSpeech) voice.ReadAnswer(message);
            UpdateActions();
        }

        private void DisplayAttachmentError(Exception error)
        {
            if (closing || IsDisposed || Disposing) return;
            if (!(Program.IsStorageError(error) || error is ExternalException || error is Win32Exception)) throw error;
            if (!closing) ReportAttachment(error is InvalidDataException ? error.Message :
                "I couldn't read that attachment. Choose a readable local file on this PC.", false);
        }
    }
}
