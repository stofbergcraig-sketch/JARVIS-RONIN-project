using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private CancellationTokenSource multiWork;
        private readonly List<string> lesson = new List<string>();
        private string lessonName;
        private RoutinePlan lessonReview;
        private sealed class Observation
        {
            internal string Label;
            internal string Result;
            public override string ToString() { return Label; }
        }
        private readonly List<Observation> activityLines = new List<Observation>();
        private Form observatory;
        private ListBox observations;
        private CoreGraphic sky;

        private void NoteActivity(string label, string result = null)
        {
            if (closing) return;
            if (result != null && result.Length > 1200) result = result.Substring(0,1200) + "…";
            activityLines.Insert(0, new Observation { Label = DateTime.Now.ToString("HH:mm:ss") + "   " + label, Result = result });
            if (activityLines.Count > 15) activityLines.RemoveAt(15);
            if (observations == null || observations.IsDisposed) return;
            var selected = observations.SelectedIndex > 0 ? observations.SelectedItem : null;
            observations.BeginUpdate();
            observations.Items.Clear();
            observations.Items.AddRange(activityLines.ToArray());
            observations.SelectedIndex = selected != null && observations.Items.Contains(selected) ?
                observations.Items.IndexOf(selected) : 0;
            observations.EndUpdate();
            sky.SetActivity(hasTurn || multiWork != null ? CoreActivity.Working : CoreActivity.Idle,
                !SystemInformation.IsMenuAnimationEnabled);
        }

        private void OpenObservatory()
        {
            if (observatory != null && !observatory.IsDisposed) { observatory.Activate(); return; }
            var form = observatory = new Form { Text = RoninIdentity.Display + " · Observatory", WindowState = FormWindowState.Maximized,
                BackColor = surface, ForeColor = ink, KeyPreview = true, MinimumSize = new Size(560,360) };
            form.KeyDown += (sender,e) => { if (e.KeyCode == Keys.Escape) form.Close(); };
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(24) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            sky = new CoreGraphic(accent, border) { Dock = DockStyle.Fill, AccessibleName = RoninIdentity.Display + " activity" };
            sky.SetDesign(core.Design, colourOverride);
            panel.Controls.Add(sky,0,0);
            panel.SetRowSpan(sky,3);
            panel.Controls.Add(new Label { Text = "Observatory   ·   this session", AutoSize = true, ForeColor = Paper.Ink,
                Font = new Font("Segoe UI", 17, FontStyle.Bold), Margin = new Padding(8,8,8,22) },1,0);
            observations = new ListBox { Dock = DockStyle.Fill, ForeColor = ink, BackColor = surface,
                BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 12), HorizontalScrollbar = true, AccessibleName = "Recent actions" };
            panel.Controls.Add(observations,1,1);
            var detail = new TextBox { AccessibleName = "Selected task result", Multiline = true, ReadOnly = true,
                Dock = DockStyle.Fill, ForeColor = ink, BackColor = surface, BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI",12), ScrollBars = ScrollBars.Vertical, Margin = new Padding(4,16,4,4) };
            panel.Controls.Add(detail,1,2);
            observations.SelectedIndexChanged += delegate {
                var entry = observations.SelectedItem as Observation;
                detail.Text = entry == null ? "" : entry.Result ?? entry.Label;
            };
            form.Controls.Add(panel);
            var frames = new System.Windows.Forms.Timer { Interval = 40 };
            frames.Tick += delegate { if (form.WindowState != FormWindowState.Minimized && SystemInformation.IsMenuAnimationEnabled) sky.AdvanceFrame(.04); };
            form.FormClosed += delegate { frames.Dispose(); observations = null; sky = null; };
            form.Show(this);
            if (activityLines.Count == 0) NoteActivity("Waiting for a task");
            else
            {
                observations.Items.AddRange(activityLines.ToArray());
                observations.SelectedIndex = 0;
                sky.SetActivity(hasTurn || multiWork != null ? CoreActivity.Working : CoreActivity.Idle,
                    !SystemInformation.IsMenuAnimationEnabled);
            }
            frames.Start();
        }

        private void EndLesson() { lesson.Clear(); lessonReview = null; lessonName = null; }

        private bool TryLesson(string input, CommandSource source)
        {
            string phrase = IntentRouter.CommandText(input).TrimEnd('!', '.', '?').ToLowerInvariant();
            const string prefix = "teach " + RoninIdentity.Key + " ";
            string answer = null;
            if (phrase == "open the observatory" || phrase == "open observatory")
            { OpenObservatory(); return true; }
            if (phrase.StartsWith(prefix, StringComparison.Ordinal))
            {
                var name = RoutinePlan.NameFrom(phrase.Substring(prefix.Length));
                if (name == null) answer = "Give this routine a short name.";
                else if (lessonName != null) answer = "Finish or discard the current lesson first.";
                else
                {
                    lessonName = name;
                    answer = "Teaching “" + name + "”. Demonstrate two to five app, site, volume, reminder or timer commands. Say “Review lesson” before saving, or “Discard lesson”.";
                }
            }
            else if (phrase == "discard lesson") { EndLesson(); answer = "Lesson discarded."; }
            else if (phrase == "review lesson")
            {
                string error;
                lessonReview = RoutinePlan.Create(lessonName, lesson, out error);
                answer = lessonReview == null ? error : "Review “" + lessonName + "”\n" +
                    String.Join("\n", lesson.Select((s,i) => (i+1) + ". " + s)) + "\nSay “Save lesson” or “Discard lesson”.";
            }
            else if (phrase == "save lesson")
            {
                if (lessonReview == null) answer = "Review the lesson first.";
                else if (settings == null || !storageAvailable) answer = "Local routine storage is unavailable.";
                else try
                {
                    if (settings.LoadRoutine(lessonName) != null) answer = "That name already exists. Your saved routine is unchanged.";
                    else if (!settings.SaveRoutine(lessonReview)) answer = "The routine list is full.";
                    else { answer = "Saved. Say “Preview routine " + lessonName + "” before running it."; EndLesson(); }
                }
                catch (Exception e) { if (!Program.IsStorageError(e)) throw; answer = "The routine could not be saved."; }
            }
            if (answer == null) return false;
            Append("You", input, ink);
            ReportAttachment(answer, false);
            return true;
        }

        private void ObserveDemonstration(CommandRequest request, TurnResult result)
        {
            if (result.CompletedAction.HasValue)
                NoteActivity(result.CompletedAction.Value + "  ·  " + ResultStatus(result.State), result.Message);
            if (lessonName == null || result.State != TurnState.Complete || !result.CompletedAction.HasValue ||
                lesson.Count >= 5 || request.Scope != CommandScope.LocalSystem ||
                (request.Source != CommandSource.Desktop && request.Source != CommandSource.Voice)) return;
            var step = RoutineStep.Create(request.Text, request.Source);
            if (step == null || step.Bind(request).ToolId != LocalTools.Id(result.CompletedAction.Value)) return;
            lessonReview = null;
            lesson.Add(request.Text);
            Append(HermesTheme.AssistantName, "Lesson · " + lesson.Count + " of 5 recorded. Review or discard at any time.", subdued);
        }

        private async Task<bool> TryMultiAsync(string text, CommandSource source, bool fromComposer)
        {
            var parts = ExplicitRequests.Parse(text, source);
            if (parts == null) return false;
            if (fromComposer) command.Clear();
            Append("You", text, ink);
            if (parts.Length == 0 || multiWork != null)
            {
                ReportAttachment(multiWork != null ? "The previous group is still running." :
                    "Please split those requests. I can group up to four local checks, sums, a comparison and music playback.", false);
                return true;
            }
            using (var work = new CancellationTokenSource(TimeSpan.FromSeconds(95)))
            {
                multiWork = work;
                UpdateActions();
                string outcome = "Group stopped";
                try
                {
                    bool complete = await ExplicitRequests.Run(parts, part => RunPart(part, work.Token), work.Token);
                    work.Token.ThrowIfCancellationRequested();
                    outcome = complete ? "Group finished" : "Group incomplete";
                    if (!closing && !complete && parts.Any(p => p.Stage > 0))
                        Append(HermesTheme.AssistantName, "One check failed. Any steps that depended on it were skipped.", subdued);
                }
                catch (OperationCanceledException) { }
                finally
                {
                    multiWork = null;
                    if (!closing) { NoteActivity(outcome); UpdateActions(); }
                }
            }
            return true;
        }

        private async Task<bool> RunPart(RequestPart part, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var request = part.Request;
            NoteActivity(part.Kind + "  ·  checking");
            string reply;
            bool success = false;
            try
            {
                if (part.Kind == RequestKind.Compare)
                {
                    var batch=orbFiles.Where(f=>f!=null).ToArray();
                    if (batch.Length<2 || batch.Any(f=>f.DetailsOnly))
                        reply = "Comparison needs at least two readable attachments.";
                    else
                    {
                        var model = FileProvider;
                        reply = await Task.Run(() => OrbFileComparison.CompareBatchAsync(batch,token,model),token);
                        token.ThrowIfCancellationRequested();
                        if (!batch.SequenceEqual(orbFiles.Where(f=>f!=null))) reply = "The attachments changed. Comparison discarded.";
                        else success = !String.IsNullOrWhiteSpace(reply) && !reply.StartsWith("I couldn’t get a comparison");
                    }
                }
                else if (part.Kind == RequestKind.Play)
                {
                    var observer = nowPlaying; var target = mediaSession;
                    if (observer == null || target == null || mediaActing) reply = "No available media player.";
                    else
                    {
                        if (!mediaPlaying) await observer.ApplyAsync(target, PlaybackAction.Play, 0, token);
                        for (int i = 0; i < 8 && !mediaPlaying && target == mediaSession; i++) await Task.Delay(125, token);
                        success = target == mediaSession && mediaPlaying;
                        reply = success ? "Playback is active." : "I couldn't verify playback.";
                    }
                }
                else
                {
                    var reader = session.MemoryReader();
                    using (token.Register(reader.Stop))
                    {
                        token.ThrowIfCancellationRequested();
                        var result = part.Calculation ?? await reader.RunAsync(request, allowed, delegate { });
                        reply = result.Message;
                        success = result.State == TurnState.Complete;
                    }
                }
            }
            catch (Exception error)
            {
                if (error is OperationCanceledException) throw;
                if (!(error is ProviderException || WindowsNowPlaying.IsUnavailable(error) || Program.IsStorageError(error))) throw;
                reply = "That check was unavailable.";
            }
            token.ThrowIfCancellationRequested();
            if (closing) return false;
            NoteActivity(part.Kind + (success ? "  ·  complete" : "  ·  unavailable"), reply);
            Append(HermesTheme.AssistantName, request.Text + "\n" + reply, ink);
            return success;
        }
    }
}
