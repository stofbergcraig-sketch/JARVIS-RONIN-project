using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;
using Film=Hermes.Platform.LocalPaths.LocalDocument;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private LocalPaths.FolderScope descriptionFolder,filmFolder;
        private Action<string> runDescription;
        private Action<string,bool> findFilm;
        private Action<StoryShelf.Story> selectStory;
        private StoryShelf stories;
        private FilmShelf films;
        private FilmPlayer filmPlayer;
        private string lastStory="";
        private DateTime storyAt;

        private void CloseLibrary()
        {
            if(filmPlayer!=null && !filmPlayer.IsDisposed)filmPlayer.Close();
            descriptionFolder=filmFolder=null;stories=null;films=null;
        }
        private void LibraryPage(PersonalTool key,ToolSheet sheet)
        {
            if(key==PersonalTool.Files)DescriptionPage(sheet);
            else if(key==PersonalTool.Progress)StoryPage(sheet);
            else FilmPage(sheet);
        }
        private void LoadStories()
        {
            if(stories==null)stories=settings.ReadPersonal<StoryShelf>();
        }
        private void LibraryRequest(string prompt,CommandSource source,ref bool handled)
        {
            string q=prompt.ToLowerInvariant();
            if(q=="open my film library" || q=="show my movies" || q=="browse my films" || q=="show my films" || q=="open my films")
            {
                handled=true;OpenPersonalTool(PersonalTool.Films);return;
            }
            if(filmPlayer!=null && !filmPlayer.IsDisposed &&
                Regex.IsMatch(q,@"^(?:pause|resume|continue) (?:my |the |this )?(?:local )?(?:film|movie)$"))
            {
                handled=true;filmPlayer.ControlFilm(!q.StartsWith("pause",StringComparison.Ordinal));return;
            }
            var film=Regex.Match(prompt,@"^(?<action>play|watch|resume|continue|start)(?: watching)? (?:the |my |a )?(?:local )?(?:film|movie)(?: called)?(?: (?<name>.{1,140}))?$",RegexOptions.IgnoreCase);
            if(film.Success)
            {
                handled=true;OpenPersonalTool(PersonalTool.Films);
                if(findFilm!=null)findFilm(film.Groups["name"].Value,!q.StartsWith("start ",StringComparison.Ordinal));return;
            }
            string description=DescriptionQuery.ParseRequest(prompt);
            if(description!=null)
            {
                handled=true;OpenPersonalTool(PersonalTool.Files);if(runDescription!=null)runDescription(description);return;
            }
            var entry=StoryShelf.Parse(prompt);
            if(entry!=null)
            {
                handled=true;
                LoadStories();
                var previous=stories.Find(entry.Title);
                if(previous!=null && previous.Position==entry.Position)entry=previous;
                if(previous!=null && (previous.Season>entry.Season || previous.Season==entry.Season && previous.Number>entry.Number ||
                    (previous.Season==0)!=(entry.Season==0) || previous.Note!="" && previous.Position!=entry.Position))
                {
                    OpenPersonalTool(PersonalTool.Progress);
                    if(selectStory!=null)selectStory(entry);
                    personal.Current.Note("Review the new position, then save. This replaces the previous bookmark and note.");
                    return;
                }
                PutStory(entry);
                if(selectStory!=null)selectStory(entry);
                ReportFileText("Marked "+entry.Title+" at "+entry.Position+". I’ll avoid spoilers.",ShouldReadAttachment(source));
                return;
            }
            bool follow=(DateTime.UtcNow-storyAt).TotalMinutes<3 && StoryShelf.FollowUp(q);
            if(!follow)storyAt=DateTime.MinValue;
            if(!follow && !StoryShelf.StoryQuestion(prompt))return;
            LoadStories();
            if(stories.Stories.Count==0)return;
            var mention=stories.Mentioned(prompt);
            if(mention==null && follow)mention=stories.Find(lastStory);
            if(mention==null)return;
            handled=true;lastStory=mention.Title;storyAt=DateTime.UtcNow;
            ReportFileText(StoryShelf.Reply(mention,prompt),ShouldReadAttachment(source));
        }
        private void PutStory(StoryShelf.Story entry)
        {
            var updated=settings.ReadPersonal<StoryShelf>();
            updated.Save(entry);settings.SavePersonal(updated);stories=updated;
            lastStory=entry.Title;storyAt=DateTime.UtcNow;
        }
        private void StoryPage(ToolSheet p)
        {
            LoadStories();
            p.Label("Questions about a tracked title use only this bookmark and your note. No plot searches. Move the bookmark to replace its note.");
            var list=p.List("My shows and comics",120);
            var title=ToolSheet.Editor("Show or comic","",90);
            var type=ToolSheet.Picker("Format","Series","Comic");
            var season=ToolSheet.Editor("Season","1",3);
            var number=ToolSheet.Editor("Episode or issue","1",5);
            p.Fields(ToolSheet.Titled(title,"Title"),ToolSheet.Titled(type,"Format"));
            var seasonCell=ToolSheet.Titled(season,"Season");
            var position=ToolSheet.Titled(number,"Episode");
            p.Fields(seasonCell,position);
            type.SelectedIndexChanged+=delegate {
                seasonCell.Enabled=type.SelectedIndex==0;
                if(seasonCell.Enabled && season.Text=="")season.Text="1";
                if(!seasonCell.Enabled)season.Clear();
                position.GetControlFromPosition(0,0).Text=type.SelectedIndex==0?"Episode":"Issue";
            };
            p.Section("What I know so far  ·  optional");
            var note=p.Field("My spoiler-safe note","",450);
            note.Multiline=true;note.Height=68;note.ScrollBars=ScrollBars.Vertical;
            Action<StoryShelf.Story> display=item=>{
                title.Text=item==null?"":item.Title;
                type.SelectedIndex=item!=null && item.Season==0?1:0;
                season.Text=item==null?"1":item.Season==0?"":item.Season.ToString();
                number.Text=item==null?"1":item.Number.ToString();
                note.Text=item==null?"":item.Note;
            };
            list.SelectedIndexChanged+=delegate {if(list.SelectedIndex>=0)display((StoryShelf.Story)list.SelectedItem);};
            selectStory=entry=>{
                list.Items.Clear();list.Items.AddRange(stories.Stories.Cast<object>().ToArray());
                if(entry!=null)list.SelectedItem=stories.Find(entry.Title);
                display(entry);
            };
            p.Disposed+=delegate {selectStory=null;};
            p.Line(p.Button("Save bookmark",()=>{
                int s=0,n;
                if(StoryShelf.Key(title.Text)=="" || type.SelectedIndex==0 && (!Int32.TryParse(season.Text,out s) || s<1 || s>999) ||
                    !Int32.TryParse(number.Text,out n) || n<1 || n>99999)
                {p.Note("Enter a title and a positive whole number for each position.");return;}
                var item=new StoryShelf.Story{Title=title.Text.Trim(),Season=s,Number=n,Note=Regex.Replace(note.Text.Trim(),@"\s+"," ")};
                var old=stories.Find(item.Title);
                if(old!=null && old.Position!=item.Position && old.Note!="" && old.Note==item.Note)
                {p.Note("Clear or update the previous note before moving your bookmark.");return;}
                if(old!=null && old.Position!=item.Position && !p.Confirm("Replace your bookmark at "+old.Position+" with "+item.Position+"?"))return;
                PutStory(item);selectStory(item);p.Note("Saved here. Ask “Where am I up to in "+item.Title+"?”");
            }),p.Button("New title",()=>{list.ClearSelected();display(null);title.Focus();}),p.Button("Forget title",()=>{
                var selected=list.SelectedItem as StoryShelf.Story;
                if(selected==null){p.Note("Select the title you want to forget first.");return;}
                if(!SanityCheck.Confirm(p.FindForm(),"Forget title",
                    "Remove "+selected.Title+", its note and spoiler protection from this device?",
                    "Keep this bookmark to retain your progress."))return;
                var updated=settings.ReadPersonal<StoryShelf>();
                var saved=updated.Find(selected.Title);
                if(saved==null || saved.Position!=selected.Position || saved.Note!=selected.Note)
                {
                    stories=updated;selectStory(saved);p.Note("This bookmark changed. Check the current entry first.");return;
                }
                updated.Stories.Remove(saved);settings.SavePersonal(updated);stories=updated;
                if(lastStory==selected.Title){lastStory=null;storyAt=DateTime.MinValue;}
                selectStory(null);p.Note("Bookmark and note removed.");
            }));
            selectStory(stories.Stories.FirstOrDefault());
        }
        private static LocalPaths.FolderScope PickPersonalFolder(ToolSheet p,string explanation)
        {
            using(var dialog=new FolderBrowserDialog{Description=explanation,ShowNewFolderButton=false})
            {
                if(dialog.ShowDialog(p.FindForm())!=DialogResult.OK)return null;
                return new LocalPaths.FolderScope(dialog.SelectedPath);
            }
        }
        private void DescriptionPage(ToolSheet p)
        {
            p.Section("Local folder  ·  forgotten when Ronin closes");
            var folder=p.Label(descriptionFolder==null?"Choose a project folder first.":descriptionFolder.Root);
            p.Section("Describe a file, its type or when it changed");
            var term=p.Field("Description","",150);
            var contents=p.Check("Also check small Word and plain text files for clues",false);
            var result=p.List("Best matches",160);
            var detail=p.Readout("Why this matched",84);
            result.SelectedIndexChanged+=delegate {
                var selected=result.SelectedItem as DescriptionFinder.Hit;detail.Text=selected==null?"":selected.Detail;
            };
            CancellationTokenSource active=null;
            Action stop=delegate {if(active!=null)active.Cancel();};
            personalCancel+=stop;
            p.Disposed+=delegate {stop();personalCancel-=stop;runDescription=null;};
            runDescription=async text=>{
                term.Text=text;
                stop();result.Items.Clear();detail.Clear();
                var request=new DescriptionQuery(text,DateTime.Today);
                if(descriptionFolder==null){p.Note("Choose a folder. Your description is ready.");return;}
                if(!request.Useful){p.Note("Add a subject, a type or a date such as October.");return;}
                var root=descriptionFolder;
                bool body=contents.Checked;
                var job=new CancellationTokenSource(); active=job;
                try
                {
                    p.Note("Looking in this folder…    "+request.Description);
                    var batch=await Task.Run(()=>new DescriptionFinder(root,request,body,job.Token),job.Token);
                    if(p.IsDisposed || job.IsCancellationRequested)return;
                    result.Items.AddRange(batch.Hits.Take(75).Cast<object>().ToArray());
                    if(result.Items.Count>0)result.SelectedIndex=0;
                    p.Note(batch.Status);
                }
                catch(OperationCanceledException){if(active==job)p.Note("Stopped looking.");}
                catch(Exception){if(active==job)p.Note("Couldn’t read that folder. Choose an available local folder.");}
                finally {if(active==job)active=null;job.Dispose();}
            };
            p.Line(p.Button("Choose folder",()=>{
                var picked=PickPersonalFolder(p,"Choose one local folder to search, including its subfolders.");
                if(picked==null)return;
                descriptionFolder=picked;folder.Text=picked.Root;
                if(term.Text.Length!=0)runDescription(term.Text);
                else {stop();result.Items.Clear();detail.Clear();}
            }),p.Button("Find matches",()=>runDescription(term.Text)),p.Button("Stop",stop),p.Button("Clear folder",()=>{
                stop();descriptionFolder=null;folder.Text="No folder selected";result.Items.Clear();detail.Clear();contents.Checked=false;term.Clear();p.Note("Folder forgotten.");
            }),p.Button("Show in folder",()=>{
                var hit=result.SelectedItem as DescriptionFinder.Hit;
                if(hit==null){p.Note("Choose a result first.");return;}
                if(p.Confirm("Show "+hit.File.Name+" in File Explorer?"))hit.File.ShowInExplorer();
            }));
            term.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;runDescription(term.Text);}};
        }
    }
}
