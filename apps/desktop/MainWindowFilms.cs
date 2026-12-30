using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Hermes.Core;
using Hermes.Platform;
using Hermes.Storage;
using Film=Hermes.Platform.LocalPaths.LocalDocument;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private sealed class FilmPick
        {
            internal readonly string Title, Tags, Reason;
            internal FilmPick(string title, string tags, string reason) {Title=title;Tags=tags;Reason=reason;}
        }
        // A spoiler-free local shortlist. No account access, scraped ratings or
        // uploaded watch history. Only a requested public title lookup leaves the PC.
        private static readonly FilmPick[] FilmPicks={
            new FilmPick("The Martian","sci-fi space engineering adventure","A stranded engineer’s sort of puzzle. Every small practical fix earns its keep."),
            new FilmPick("The Prestige","mystery thriller drama","Two rival magicians, an unhealthy appetite for perfection and a plot worth watching closely."),
            new FilmPick("Hot Fuzz","action comedy british funny","A village fête, a very serious policeman and some wonderfully dry British dialogue."),
            new FilmPick("Arrival","sci-fi space drama thoughtful","A first-contact story where listening is more useful than a bigger weapon."),
            new FilmPick("Rush","sport racing engineering drama","An absorbing rivalry between two drivers with quite different ideas about risk."),
            new FilmPick("Kiki’s Delivery Service","animation family fantasy cosy feel-good","A gentle story about setting out on your own and finding your feet."),
            new FilmPick("Knives Out","mystery comedy thriller","An eccentric household, a precise whodunnit and just enough mischief."),
            new FilmPick("Alien","horror sci-fi space thriller","A patient, claustrophobic thriller with superb industrial design."),
            new FilmPick("Iron Man","action superhero marvel engineering","A workshop, a prototype and an enthusiast with very little respect for the test procedure."),
            new FilmPick("About Time","romance romantic comedy british cosy feel-good","An affectionate British romance that makes ordinary days feel important."),
            new FilmPick("Spider-Man: Into the Spider-Verse","animation superhero marvel action family","Bold comic-book artwork and a genuinely funny story about learning on the job."),
            new FilmPick("Apollo 11","documentary engineering space","Real mission footage and the sound of people solving problems under pressure."),
            new FilmPick("The Grand Budapest Hotel","comedy funny drama","An impeccably run hotel, a badly behaved clientele and remarkably precise comic timing."),
            new FilmPick("The Lord of the Rings: The Fellowship of the Ring","adventure fantasy","An absorbing journey through a world that feels lived in."),
            new FilmPick("1917","war drama british","A tense journey with a remarkable sense of continuous motion."),
            new FilmPick("The Thing","sci-fi horror mystery","An isolated team, mounting suspicion and superb practical effects.")
        };
        private int lastPick=-1;
        private DateTime pickExpires;
        private string pickGenre;

        private bool TryFilmPick(string text,CommandSource source,out string reply,out BraveVisit visit)
        {
            visit=null;reply=null;
            string q=SongPhrase(text);
            if(q.Length>180)return false;
            bool recent=lastPick>=0 && DateTime.UtcNow<pickExpires;
            const string site=@"letter ?box(?:d|ed)(?:\.com)?";
            const string open=@"(?:open|bring up|pull up|visit|go to|show me)";
            bool existing=Regex.IsMatch(q,@"^"+open+@" (?:that|it|this|that film|that movie|the film|your pick) on "+site+@"$");
            bool web=existing;
            if(existing && !recent){reply="Which film? Ask me for a recommendation first.";return true;}
            if(!existing)
            {
                string pick=Regex.Replace(q,@"^"+open+@" "+site+@"[, ]+(?:and (?:then )?|then )?","");
                pick=Regex.Replace(pick,@"(?: (?:on|from) "+site+@"|,? (?:and |then )"+open+@" (?:(?:it|that) on )?"+site+@")$","");
                web=pick!=q;
                const string genreNames=@"sci[- ]?fi|science fiction|space|engineering|adventure|mystery|thriller|drama|action|comedy|british|funny|thoughtful|sport|racing|animated|animation|family|fantasy|cosy|feel[- ]good|horror|superhero|marvel|romance|romantic|documentary|war";
                var match=Regex.Match(pick,@"^(?:recommend|pick|choose|suggest|find|give)(?: me)? (?:(?:a|an|another|one) )?"+
                    @"(?:(?:good|great|(?<fresh>new|recent)) )?(?:(?:(?<genre>"+genreNames+@") )?(?:film|movie)(?: recommendation)?|(?<genre>documentary))"+
                    @"(?: for me)?(?: to watch)?(?: for)?(?: tonight| this evening)?$");
                bool another=recent && Regex.IsMatch(pick,@"^(?:another|a different|one more) (?:film|movie)$");
                if(!match.Success && !another && !Regex.IsMatch(pick,@"^(?:what (?:film|movie) should i watch|what should i watch tonight)(?: tonight)?$"))return false;
                string genre=match.Groups["genre"].Value;
                if(genre=="" && (another||pick.Contains("another ")))genre=pickGenre??"";
                if(genre=="science fiction"||genre=="sci fi"||genre=="scifi")genre="sci-fi";
                if(genre=="feel good")genre="feel-good";
                if(genre=="animated")genre="animation";
                int index=lastPick;
                for(int i=0;i<FilmPicks.Length;i++)
                {
                    index=(index+1)%FilmPicks.Length;
                    if(genre=="" || Array.IndexOf(FilmPicks[index].Tags.Split(' '),genre)>=0)break;
                }
                lastPick=index; pickGenre=genre; pickExpires=DateTime.UtcNow.AddMinutes(5);
                reply="I’d go with "+FilmPicks[index].Title+". "+FilmPicks[index].Reason;
                if(match.Groups["fresh"].Success)
                    reply="I can’t verify new releases from my local list. For an older pick, "+reply;
            }
            if(web)
            {
                string title=FilmPicks[lastPick].Title;
                visit=BraveVisit.Parse("Open https://letterboxd.com/search/films/"+Uri.EscapeDataString(title)+"/ in Brave",null);
                if(visit==null || visit.Error!=null)
                {
                    visit=null;reply=(reply==null?"":reply+" ")+"I couldn’t prepare the Letterboxd link.";return true;
                }
                if(reply!=null)visit=visit.WithFilmPick(reply);
            }
            return true;
        }

        private sealed class FilmRow
        {
            internal Film Item;
            internal int At;
            public override string ToString(){return (At==0?"Play":FilmPlayer.Position(At))+"    ·    "+Item.Relative;}
        }
        private void PlayLocalFilm(FilmRow row,bool resume,ToolSheet p)
        {
            if(row==null){p.Note("Choose a film first.");return;}
            if(filmPlayer!=null && !filmPlayer.IsDisposed)filmPlayer.Close();
            var item=row.Item;
            var old=films.Get(item.Relative,item.Size,item.Updated.Ticks);
            int from=resume && old!=null?old.Seconds:0;
            var player=new FilmPlayer(assistant.DataDirectory,item,from,second=>{
                if(films==null || second>=864000)return;
                films.Put(item.Relative,item.Size,item.Updated.Ticks,second);
                row.At=second;
                if(films.Folder!="")settings.SavePersonal(films);
            });
            filmPlayer=player;
            player.FormClosed+=delegate {
                if(filmPlayer==player)filmPlayer=null;
                if(!p.IsDisposed && !closing && findFilm!=null)findFilm(null,false);
            };
            player.Show(this);
            p.Note((from==0?"Playing from the beginning":"Resuming at "+FilmPlayer.Position(from))+". Choose Film sound in the player for audio.");
        }
        private void FilmPage(ToolSheet p)
        {
            if(films==null)films=settings.ReadPersonal<FilmShelf>();
            p.Section("Local MP4 and WebM videos");
            var folder=p.Label(filmFolder!=null?filmFolder.Root:films.Folder!=""?films.Folder:"Choose your film folder to begin.");
            var remember=p.Check("Remember this folder and playback positions on this PC",films.Folder!="");
            p.Section("Title");
            var title=p.Field("Film title","",140);
            var list=p.List("Local films",217);
            p.Label("Say “Resume my film” or “Play the film” followed by its name. A changed file starts from the beginning.");
            CancellationTokenSource active=null;
            Action stop=delegate {if(active!=null)active.Cancel();};
            personalCancel+=stop;
            p.Disposed+=delegate {stop();personalCancel-=stop;findFilm=null;};
            Action<bool> play=resume=>PlayLocalFilm(list.SelectedItem as FilmRow,resume,p);
            findFilm=async (name,resume)=>{
                stop();
                if(name!=null)title.Text=name;
                string search=StoryShelf.Key(title.Text);
                list.Items.Clear();
                if(films.Folder=="" && filmFolder==null){p.Note("Choose a film folder first.");return;}
                var root=filmFolder;string path=films.Folder,expectedId=films.DirectoryId;
                var job=new CancellationTokenSource();active=job;
                try
                {
                    p.Note("Checking local films…");
                    var page=await Task.Run(()=>{
                        if(root==null)
                        {
                            if(String.IsNullOrEmpty(expectedId))return null;
                            root=new LocalPaths.FolderScope(path);
                            if(root.DirectoryId!=expectedId)return null;
                        }
                        return root.Browse(true,job.Token);
                    },job.Token);
                    if(p.IsDisposed || closing || job.IsCancellationRequested)return;
                    if(page==null){p.Note("Couldn’t verify the saved film folder. Choose it again.");return;}
                    filmFolder=root;
                    var rows=page.Items.Where(i=>StoryShelf.Key(Path.GetFileNameWithoutExtension(i.Name)).Contains(search))
                        .Select(i=>{
                            var pos=films.Get(i.Relative,i.Size,i.Updated.Ticks);
                            return new FilmRow{Item=i,At=pos==null?0:pos.Seconds};
                        }).OrderByDescending(x=>x.At!=0).ThenBy(x=>x.Item.Name).ToList();
                    list.Items.AddRange(rows.Cast<object>().ToArray());
                    if(rows.Count>0)list.SelectedIndex=0;
                    p.Note(rows.Count+" film"+(rows.Count==1?"":"s")+(page.Limited?"  ·  Some items skipped. Narrow the folder.":"  ·  Double-click to resume."));
                    if(name==null)return;
                    var choices=rows.Where(x=>StoryShelf.Key(Path.GetFileNameWithoutExtension(x.Item.Name))==search).ToList();
                    if(search=="" && resume && films.Positions.Count>0)
                    {
                        // Skip completed or removed films when resuming without a title.
                        var recent=films.Positions.FirstOrDefault(pos=>pos.Seconds>0 && rows.Any(x=>
                            String.Equals(x.Item.Relative,pos.Name,StringComparison.OrdinalIgnoreCase) &&
                            x.Item.Size==pos.Bytes && x.Item.Updated.Ticks==pos.Modified));
                        if(recent!=null)choices=rows.Where(x=>films.Get(x.Item.Relative,x.Item.Size,x.Item.Updated.Ticks)==recent).ToList();
                    }
                    if(choices.Count==1 || search!="" && rows.Count==1 && !page.Limited)
                    {
                        list.SelectedItem=choices.Count==1?choices[0]:rows[0];play(resume);
                    }
                    else p.Note(rows.Count==0?"No film matched here. Check its title.":"Select the film you want from the list.");
                }
                catch(OperationCanceledException){if(active==job)p.Note("Stopped looking.");}
                catch(Exception){if(active==job)p.Note("Couldn’t open local films. Check the folder, file and video format.");}
                finally {if(active==job)active=null;job.Dispose();}
            };
            bool restoring=false;
            remember.CheckedChanged+=delegate {
                if(restoring)return;
                if(remember.Checked && filmFolder==null)
                {
                    restoring=true;remember.Checked=false;restoring=false;
                    p.Note("Choose the folder first, then turn on saving.");return;
                }
                string previous=films.Folder,previousId=films.DirectoryId;
                try
                {
                    films.Folder=remember.Checked?filmFolder.Root:"";
                    films.DirectoryId=remember.Checked?filmFolder.DirectoryId:"";
                    settings.SavePersonal(remember.Checked?films:new FilmShelf());
                    p.Note(remember.Checked?"Folder and positions saved locally.":"Forgotten on disk. Positions last until Ronin closes.");
                }
                catch(Exception ex)
                {
                    if(!Program.IsStorageError(ex))throw;
                    films.Folder=previous;films.DirectoryId=previousId;
                    restoring=true;remember.Checked=previous!="";restoring=false;
                    p.Note("Couldn’t change local storage. The previous setting still applies.");
                }
            };
            p.Line(p.Button("Choose film folder",()=>{
                var local=PickPersonalFolder(p,"Choose your local MP4 or WebM collection. Subfolders are included.");
                if(local==null)return;
                if(filmPlayer!=null)filmPlayer.Close();
                if(filmFolder==null || filmFolder.DirectoryId!=local.DirectoryId ||
                    !String.Equals(filmFolder.Root,local.Root,StringComparison.OrdinalIgnoreCase))
                {
                    var next=new FilmShelf {Folder=remember.Checked?local.Root:"",DirectoryId=remember.Checked?local.DirectoryId:""};
                    settings.SavePersonal(next);films=next;
                }
                filmFolder=local;folder.Text=local.Root;findFilm(null,false);
            }),p.Button("Search films",()=>findFilm(null,false)),p.Button("Resume",()=>play(true)),p.Button("From start",()=>play(false)),
            p.Button("Forget collection",()=>{
                if(!p.Confirm("Forget this folder and its saved positions? Your videos will stay on disk."))return;
                if(filmPlayer!=null)filmPlayer.Close();
                stop();settings.SavePersonal(new FilmShelf());films=new FilmShelf();filmFolder=null;
                remember.Checked=false;list.Items.Clear();title.Clear();folder.Text="No folder selected";p.Note("Collection forgotten.");
            }));
            list.DoubleClick+=delegate {play(true);};
            title.TextChanged+=delegate {stop();list.Items.Clear();p.Note("Press Enter or choose Search films to update the list.");};
            title.KeyDown+=(s,e)=>{if(e.KeyCode==System.Windows.Forms.Keys.Enter){e.SuppressKeyPress=true;findFilm(null,false);}};
            if(films.Folder!="" || filmFolder!=null)findFilm(null,false);
        }
    }
}
