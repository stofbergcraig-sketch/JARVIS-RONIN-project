using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private static readonly Regex ProjectEdit = new Regex(
            @"\A(?:(?<goal>set (?:my |the )?(?:current )?project goal (?:to|as)|(?:my |our |the )?project goal is)|" +
            @"(?<next>(?:set (?:my |the )?next step to|(?:my |our |the )?next step is))|" +
            @"(?<progress>project update|record (?:a )?project update|project milestone))[: ,]+(?<value>.+)\z",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        private bool TryProjectSession(string text,CommandSource source)
        {
            if (assistant==null || (source!=CommandSource.Desktop && source!=CommandSource.Voice)) return false;
            string input=IntentRouter.CommandText(text).Trim().TrimEnd('!','?','.').Replace('’','\'');
            string phrase=IntentRouter.WithoutClosingPlease(input.ToLowerInvariant());
            bool handoff=Regex.IsMatch(phrase,
                @"\A(?:(?:i'm|im|i am|we're|we are) done(?: for (?:today|now|the day))?|good ?night(?: " + RoninIdentity.Key + @"| sir)?|(?:(?:i'm|i am|im) )?taking a break|(?:save|bookmark) (?:my |the |this )?(?:session|session bookmark|session handoff))\z");
            bool resume=Regex.IsMatch(phrase,
                @"\A(?:where did (?:we|i) leave off|(?:resume|recap) (?:my |the |our )?(?:last )?session|(?:show|read|open) (?:my |the |last )?(?:session bookmark|session handoff|handoff note))\z");
            bool overview=Regex.IsMatch(phrase,
                @"\A(?:(?:what(?:'s| is)|show(?: me)?|read) (?:my |our |the )?(?:current )?(?:project context|project goal|next step|project constraints|project folders?|working folders?)|what (?:am i|are we) working on|project context)\z");
            bool editor=Regex.IsMatch(phrase,@"\A(?:open|edit|update) (?:my |the )?(?:current )?project context\z");
            bool forget=phrase=="forget session bookmark" || phrase=="delete session bookmark";
            var update=ProjectEdit.Match(input);
            if (!handoff && !resume && !overview && !editor && !forget && !update.Success) return false;
            string directory=assistant.DataDirectory;
            string reply,spoken=null;
            AppendCore("You",text,ink,!update.Success);
            try
            {
                if (forget)
                {
                    if (SanityCheck.Confirm(this,"Delete bookmark",
                        "Your last three-line session note will be deleted from this PC. This cannot be undone.",
                        "Cancel to keep the note. Your project settings and conversation stay as they are."))
                    {
                        ProjectContext.ForgetBookmark(directory);
                        reply="The local session bookmark is clear.";
                    }
                    else reply="The bookmark is unchanged.";
                }
                else if (resume)
                {
                    var last=ProjectContext.ReadBookmark(directory);
                    reply=last ?? AddressLine("No bookmark yet, sir. Say “I’m done” to save the session.");
                    if (last!=null) spoken="I’ve put our last bookmark on screen.";
                }
                else if (update.Groups["progress"].Success)
                {
                    string value=update.Groups["value"].Value.Trim();
                    if (value.Length>240 || value.Any(char.IsControl))
                        reply="Keep each update to one line of up to 240 characters.";
                    else
                    {
                        assistant.Engine.ProjectUpdate(value);
                        reply=AddressLine("Noted for this session, sir. Say “I’m done” to save it.");
                    }
                }
                else
                {
                    var project=ProjectContext.ReadChecked(directory);
                    if (handoff)
                    {
                        string note=assistant.Engine.Bookmark(project);
                        string previous=ProjectContext.ReadBookmark(directory);
                        if (!String.IsNullOrWhiteSpace(previous) && previous!=note && !assistant.Engine.HasSessionProgress &&
                            !phrase.StartsWith("save ",StringComparison.Ordinal) && !phrase.StartsWith("bookmark ",StringComparison.Ordinal))
                        {
                            spoken="There’s no new progress to record. I’ve kept our last bookmark.";
                            reply=spoken+"\n"+previous;
                        }
                        else if (!String.IsNullOrWhiteSpace(previous) && previous!=note &&
                            !SanityCheck.Confirm(this,"Replace","This replaces the only saved session note.\r\n\r\n"+previous,
                                "Cancel to keep it. Copy the original from View bookmark before saving again."))
                            reply="I’ve kept your previous bookmark.";
                        else
                        {
                            if (previous!=note) ProjectContext.SaveBookmark(directory,note);
                            spoken=phrase.StartsWith("good",StringComparison.Ordinal)
                                ? AddressLine("Goodnight, sir. I've marked our place for tomorrow.")
                                : AddressLine("Very good, sir. I've saved our place on this PC.");
                            reply=spoken+"\n"+note;
                        }
                    }
                    else if (editor)
                        reply=EditProjectContext(project,directory) ? "Project context saved on this PC." : "Project context unchanged.";
                    else if (overview)
                    {
                        reply=project.Description();
                        spoken="I’ve put your project details on screen.";
                    }
                    else
                    {
                        var value=update.Groups["value"].Value.Trim();
                        bool goal=update.Groups["goal"].Success;
                        string prior=goal ? project.Goal : project.Next;
                        if (prior.Length>0 && value!=prior && !SanityCheck.Confirm(this,"Replace",
                            "This replaces your saved "+(goal?"goal":"next step")+" on this PC.\r\n\r\n"+prior+"\r\n→ "+value,
                            "Cancel to keep the original. Say “Project update” to record a separate milestone."))
                            reply="I’ve kept your project details unchanged.";
                        else
                        {
                            if (goal) project.Goal=value;
                            else project.Next=value;
                            project.Save(directory);
                            reply=goal ? "Project goal saved on this PC." : "Next step saved on this PC.";
                        }
                    }
                }
            }
            catch (Exception error)
            {
                if (!ProjectContext.IsFileError(error)) throw;
                reply="I couldn’t use the local project files. Check project-context.json and session-bookmark.txt in your " + RoninIdentity.Display + " profile.";
            }
            // Keep saved session details on screen only.
            ReportLocalReply(reply,source,spoken);
            return true;
        }

        private bool EditProjectContext(ProjectContext project,string directory)
        {
            using (var dialog=new Form { Name="ProjectEditor",MinimizeBox=false,MaximizeBox=false })
            {
                dialog.SuspendLayout();
                // Use the planner's independent 96-DPI font, size and minimum.
                // The owner's font may already have been scaled on a second display.
                PlannerStyle.Window(dialog,"Current project",new Size(550,492),new Size(500,504));
                dialog.Text="Current project";
                var panel=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=11,Padding=new Padding(14),AutoScroll=true };
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
                var inputs=new TextBox[4];
                string[] labels={"Current goal","Start here next time","Constraints · one per line","Folders · labels only, no access granted"};
                string[] values={project.Goal,project.Next,string.Join("\r\n",project.Constraints),string.Join("\r\n",project.Folders)};
                for (int i=0;i<4;i++)
                {
                    var label=new Label { Text=labels[i],AutoSize=true,ForeColor=ink,Margin=new Padding(3,6,3,4) };
                    panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    panel.Controls.Add(label,0,2*i);
                    panel.SetColumnSpan(label,2);
                    var box=new TextBox { Name="ProjectField"+i,AccessibleName=labels[i],Text=values[i],Dock=DockStyle.Fill,
                        BackColor=surface,ForeColor=ink,BorderStyle=BorderStyle.FixedSingle,Multiline=i>1,
                        MinimumSize=i>1 ? new Size(0,54) : Size.Empty,
                        MaxLength=i<2 ? 240 : 1940,ScrollBars=i>1 ? ScrollBars.Vertical : ScrollBars.None };
                    panel.RowStyles.Add(new RowStyle(i<2 ? SizeType.AutoSize : SizeType.Percent,50));
                    panel.Controls.Add(box,0,2*i+1);
                    panel.SetColumnSpan(box,2);
                    inputs[i]=box;
                }
                var path=new TextBox { Text=System.IO.Path.Combine(directory,ProjectContext.FileName),ReadOnly=true,
                    AccessibleName="Local JSON file",Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,BackColor=BackColor,ForeColor=subdued,
                    Multiline=true,WordWrap=true,ScrollBars=ScrollBars.Vertical };
                panel.RowStyles.Add(new RowStyle(SizeType.Absolute,70));
                panel.Controls.Add(path,0,8);
                panel.SetColumnSpan(path,2);
                var status=new Label { AutoSize=true,ForeColor=accent,Text="Local, plain text. Leave out passwords and private keys." };
                panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                panel.Controls.Add(status,0,9);
                panel.SetColumnSpan(status,2);
                var cancel=MakeButton("Cancel",false);
                cancel.DialogResult=DialogResult.Cancel;
                var save=MakeButton("Save project",true);
                save.Name="SaveProjectContext";
                save.Click+=delegate {
                    try
                    {
                        var edited=new ProjectContext { Goal=inputs[0].Text,Next=inputs[1].Text,Constraints=inputs[2].Lines,Folders=inputs[3].Lines };
                        var disk=ProjectContext.ReadChecked(directory);
                        if (disk.Goal!=project.Goal || disk.Next!=project.Next || !disk.Folders.SequenceEqual(project.Folders) ||
                            !disk.Constraints.SequenceEqual(project.Constraints))
                        {
                            status.Text="Project changed on disk. Reopen to see the latest notes.";
                            return;
                        }
                        if ((disk.Goal.Length>0 && disk.Goal!=edited.Goal || disk.Next.Length>0 && disk.Next!=edited.Next ||
                            disk.Constraints.Except(edited.Constraints).Any() || disk.Folders.Except(edited.Folders).Any()) &&
                            !SanityCheck.Confirm(dialog,"Replace","This edit removes or replaces saved project details. The previous version won’t be kept.",
                            "Cancel to keep the original and add a separate line instead.")) return;
                        edited.Save(directory);
                        dialog.DialogResult=DialogResult.OK;
                    }
                    catch (Exception error)
                    {
                        if (!ProjectContext.IsFileError(error)) throw;
                        status.Text=error is System.IO.InvalidDataException ? error.Message : "Unable to save the local file.";
                    }
                };
                panel.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
                panel.Controls.Add(cancel,0,10);
                panel.Controls.Add(save,1,10);
                dialog.Controls.Add(panel);
                dialog.ResumeLayout(true);
                dialog.CancelButton=cancel;
                dialog.ActiveControl=inputs[0];
                CancelVoice();
                if (voice!=null) voice.SuspendWake(true);
                try { return dialog.ShowDialog(this)==DialogResult.OK; }
                finally
                {
                    ApplyVoiceSettings();
                    if (voice!=null) voice.SuspendWake(false);
                }
            }
        }
    }
}
