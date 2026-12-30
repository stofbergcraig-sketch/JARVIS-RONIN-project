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

namespace Hermes.Desktop
{
    internal sealed partial class SceneDesk
    {
        internal Func<IList<KeyValuePair<string,string>>> FolderGrants;
        private DocumentRequest documentRequest;
        private LocalPaths.FolderScope currentFolder;
        private LocalPaths.SearchPage documents;
        private string folderAlias="",fileTerm="",fileKind="all";
        private int selectedFile=-1,fileRevision,pendingFolder=-1;
        private long revealBy;
        private CancellationTokenSource fileWork;
        private readonly Dictionary<string,byte[]> pictures=new Dictionary<string,byte[]>();
        internal bool SearchingFiles { get{return fileWork!=null;} }
        internal int FileCount {get{return documents==null?0:documents.Items.Count;}}
        internal bool FileConfirmation {get{return pendingFolder>=0;}}
        internal bool HasFolder {get{return currentFolder!=null;}}
        private void StopFileWork()
        {
            ++fileRevision;
            pendingFolder=-1;
            pictures.Clear();
            if(fileWork!=null){fileWork.Cancel();fileWork=null;}
        }
        private void ForgetFolder()
        {
            StopFileWork();currentFolder=null;documents=null;documentRequest=null;
            selectedFile=-1;folderAlias=fileTerm="";fileKind="all";
        }
        private bool PreviewAsset(string key,out Stream stream)
        {
            byte[] data;stream=null;
            if(!pictures.TryGetValue(key,out data))return false;
            stream=new MemoryStream(data,false);
            return true;
        }
        internal void RequestFiles(DocumentRequest request)
        {
            if(disposed || Failed || Plan==null || Plan.Kind!="files")return;
            documentRequest=request;
            if(Ready)StartFiles();
        }
        private IList<KeyValuePair<string,string>> FolderChoices()
        {
            return FolderGrants==null?new List<KeyValuePair<string,string>>():FolderGrants();
        }
        private void StartFiles()
        {
            if(documentRequest==null)return;
            var request=documentRequest;documentRequest=null;
            fileTerm=request.Term;fileKind=request.Kind;
            var grants=FolderChoices();
            string alias=request.Alias;
            if(alias=="" && grants.Count==1 && currentFolder==null && fileTerm!="")alias=grants[0].Key;
            if(alias!="")
            {
                string path=grants.Where(pair=>pair.Key==alias).Select(pair=>pair.Value).FirstOrDefault();
                if(path==null)
                {
                    ForgetFolder();fileTerm=request.Term;fileKind=request.Kind;
                    FileList("There is no approved folder with that name. Choose one here.");return;
                }
                UseFolder(path,alias);
            }
            else if(currentFolder!=null)SearchNames();
            else FileList("Choose one local folder to search. Only filenames are read until you ask for a preview.");
        }
        private bool StillAllowed()
        {
            return currentFolder!=null && (folderAlias=="" || FolderChoices().Any(p=>p.Key==folderAlias &&
                String.Equals(p.Value.TrimEnd('\\'),currentFolder.Root,StringComparison.OrdinalIgnoreCase)));
        }
        internal void RecheckFolder()
        {
            if(Ready && !disposed && Plan.Kind=="files" && folderAlias!="" && !StillAllowed())ClearFileView(true);
        }
        private bool RequireFolder()
        {
            if(StillAllowed())return true;
            ForgetFolder();
            FileList("Choose an approved search folder first.");return false;
        }
        private void FileList(string message)
        {
            var files=documents==null?new object[0]:documents.Items.Select((item,n)=>FilePage.Summary(item,n)).ToArray();
            var names=FolderChoices().Select(p=>p.Key).ToArray();
            ControlScene("fileList",new {files,term=fileTerm,kind=fileKind,scope=folderAlias!=""?folderAlias:
                currentFolder==null?"":Path.GetFileName(currentFolder.Root),aliases=names,alias=folderAlias,
                limited=documents!=null && documents.Limited,message,version=fileRevision});
        }
        private void FileFeedback(string text){ControlScene("fileFeedback",text);}
        private void ChooseFolder()
        {
            if(VoicePolicy.Isolated||picking||!Visible||WindowState==FormWindowState.Minimized)return;
            picking=true;
            var owner=Plan;
            try
            {
                using(var pick=new FolderBrowserDialog{ShowNewFolderButton=false,
                    Description="Search one local project folder and its subfolders. The choice expires when you leave this view."})
                    if(pick.ShowDialog(this)==DialogResult.OK && !disposed && owner==Plan && Ready)UseFolder(pick.SelectedPath,"");
            }
            finally{picking=false;}
        }
        internal void UseFolder(string path,string alias)
        {
            if(!Ready || disposed || Failed || Plan.Kind!="files")return;
            currentFolder=null;folderAlias=alias;
            SearchNames(path);
        }
        private void SearchNames(string path=null)
        {
            if(path==null && !RequireFolder())return;
            var scope=currentFolder;
            string query=fileTerm,kind=fileKind;
            selectedFile=-1;documents=null;
            FileJob("Searching filenames…",token=>{
                var folder=path==null?scope:new LocalPaths.FolderScope(path);
                return Tuple.Create(folder,folder.Read(query,kind,token));
            },result=>{
                currentFolder=result.Item1;
                if(!RequireFolder())return;
                documents=result.Item2;
                FileList(FileCount==0?"No matching files in this search. Try fewer words or another folder.":
                    "Select a file to preview it on this PC.");
            });
        }
        private void FileJob<T>(string label,Func<CancellationToken,T> work,Action<T> finish)
        {
            StopFileWork();
            var prior=SynchronizationContext.Current;
            if(!(prior is WindowsFormsSynchronizationContext))
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            try{RunFileJob(label,work,finish);}
            finally{SynchronizationContext.SetSynchronizationContext(prior);}
        }
        private async void RunFileJob<T>(string label,Func<CancellationToken,T> work,Action<T> finish)
        {
            using(var source=new CancellationTokenSource())
            {
                fileWork=source;
                source.CancelAfter(14000);
                int version=fileRevision;
                ControlScene("fileBusy",new {label,version});
                T result=default(T);
                string failure=null;
                try
                {
                    result=await Task.Run(()=>work(source.Token),source.Token);
                    source.Token.ThrowIfCancellationRequested();
                }
                catch(OperationCanceledException){failure="This took too long. Try a smaller search.";}
                catch(Exception e)
                {
                    if(!MediaProblem(e) && !(e is System.ComponentModel.Win32Exception || e is OutOfMemoryException))throw;
                    failure="This item is unavailable or has changed. Refresh or choose a different folder.";
                }
                finally{if(fileWork==source)fileWork=null;}
                if(disposed || !Ready || fileRevision!=version)return;
                if(failure!=null)
                {
                    if(currentFolder==null)folderAlias="";
                    FileList(failure);return;
                }
                finish(result);
            }
        }

        private void ShowFiles(int first,int second=-1,bool wide=false)
        {
            if(!RequireFolder())return;
            if(first<0 || first>=FileCount || second>=FileCount || first==second)
            {FileFeedback(second==first?"Choose two different files.":"That file isn’t in this list.");return;}
            var entries=second<0?new[]{documents.Items[first]}:new[]{documents.Items[first],documents.Items[second]};
            FileJob("Preparing a local preview…",token=>{
                var views=entries.Select(item=>FilePage.Read(item,token)).ToArray();
                return Tuple.Create(views,views.Length==1?"":FilePage.Difference(views[0],views[1],token));
            },result=>{
                if(!RequireFolder())return;
                selectedFile=first;
                var pages=result.Item1.Select((item,i)=>{
                    string key="preview-"+fileRevision+"-"+i;
                    if(item.Image!=null)pictures[key]=item.Image;
                    return item.Details(key);
                }).ToArray();
                ControlScene("fileRead",new {pages,first,second,wide,version=fileRevision,difference=result.Item2});
            });
        }
        private void ProposeFolder()
        {
            if(!RequireFolder())return;
            if(SearchingFiles || selectedFile<0 || selectedFile>=FileCount)
            {FileFeedback("Choose a file to locate first.");return;}
            pendingFolder=selectedFile;revealBy=clock.ElapsedMilliseconds+30000;
            ControlScene("fileConfirm",documents.Items[selectedFile].FullName);
        }
        private void RevealFile()
        {
            if(!RequireFolder())return;
            int item=pendingFolder;pendingFolder=-1;
            if(item<0 || item>=FileCount || selectedFile!=item || clock.ElapsedMilliseconds>=revealBy)
            {FileFeedback("Choose Show in folder to review this action again.");return;}
            try
            {
                documents.Items[item].ShowInExplorer();
                FileFeedback("Asked Windows to select this file.");
            }
            catch(Exception error)
            {
                if(!MediaProblem(error) && !(error is System.ComponentModel.Win32Exception))throw;
                FileFeedback("Windows didn’t open this location.");
            }
        }
        private void ExpireFolderReview()
        {
            if(pendingFolder>=0 && clock.ElapsedMilliseconds>=revealBy)
            {pendingFolder=-1;FileFeedback("The request to open Explorer expired.");}
        }
        private void ClearFileView(bool forget)
        {
            if(forget)ForgetFolder();else {StopFileWork();selectedFile=-1;}
            FileList(forget?"Folder and previews cleared.":"Preview closed.");
        }
        private void FileHighlight(string phrase)
        {
            if(!RequireFolder())return;
            if(!DocumentRequest.GoodTerm(phrase)){FileFeedback("Choose a short word or phrase.");return;}
            if(selectedFile<0 || SearchingFiles){FileFeedback("Preview a text document first.");return;}
            ControlScene("fileHighlight",phrase);
        }
        private void FileMessage(string action,string value)
        {
            if(action=="clear" || action=="full" || action=="escape"){Action(action);return;}
            if(action=="directory"){ChooseFolder();return;}
            if(action=="forget"){ClearFileView(true);return;}
            if(action=="back"){ClearFileView(false);return;}
            if(action=="approved")
            {
                var grant=FolderChoices().FirstOrDefault(p=>p.Key==value);
                if(grant.Value!=null)UseFolder(grant.Value,grant.Key);
                else ClearFileView(true);
                return;
            }
            if(action=="search")
            {
                int mark=value.IndexOf(':');
                if(mark<=0 || !DocumentRequest.Filter(value.Substring(0,mark)) ||
                    !DocumentRequest.GoodTerm(value.Substring(mark+1).Trim())){FileFeedback("Use a short name, without a path.");return;}
                fileKind=value.Substring(0,mark);fileTerm=value.Substring(mark+1).Trim();
                if(currentFolder!=null)SearchNames();else FileList("Choose a local folder to search.");
                return;
            }
            if(SearchingFiles)return;
            var parts=value.Split(':');int version,index;
            if(parts.Length!=2 || !int.TryParse(parts[0],out version) || version!=fileRevision ||
                !int.TryParse(parts[1],out index) || index<0 || index>=FileCount)return;
            switch(action)
            {
                case "read":ShowFiles(index);break;
                case "open":ShowFiles(index,-1,true);break;
                case "compare":ShowFiles(selectedFile,index);break;
                case "reveal":if(index==selectedFile)ProposeFolder();break;
                case "proceed":if(index==pendingFolder)RevealFile();break;
                case "refuse":pendingFolder=-1;FileFeedback("Explorer stayed closed.");break;
            }
        }
        internal bool DocumentAction(string q)
        {
            if(!Ready || disposed || Plan==null || Plan.Kind!="files")return false;
            switch(q)
            {
                case "stop":case "stop file search":case "close preview":case "back to results":
                case "go back to the list":case "back to files":case "reset view":ClearFileView(false);return true;
                case "clear files":case "clear the files":case "clear results":case "clear the results":
                case "clear folder":case "forget folder":ClearFileView(true);return true;
                case "close file browser":case "close the file browser":case "close local files":Close();return true;
                case "show in folder":case "locate this file":case "show in explorer":case "open its folder":
                case "open containing folder":case "open the containing folder":ProposeFolder();return true;
                case "open it":case "open this one":case "open that file":case "open the file":
                case "show details":case "read this file":ShowFiles(selectedFile<0?0:selectedFile,-1,true);return true;
                case "next file":case "next result":case "next document":case "next one":ShowFiles(selectedFile+1);return true;
                case "previous file":case "previous document":case "previous result":case "previous one":ShowFiles(selectedFile-1);return true;
                case "compare both":case "compare these files":case "compare the first two":
                case "compare these two files":case "compare them":ShowFiles(0,1);return true;
                case "clear highlight":case "clear highlights":FileHighlight("");return true;
                case "refresh files":case "refresh this search":SearchNames();return true;
            }
            if(q.StartsWith("highlight ",StringComparison.Ordinal)){FileHighlight(q.Substring(10));return true;}
            var choose=Regex.Match(q,@"^(?<cmd>preview|select|open|show|compare (?:it |this )?(?:with|to)) (?:the )?(?:(?:file|document|result) )?(?<n>one|two|three|four|five|first|second|third|fourth|fifth|last|\d{1,2})(?: (?:one|result|file|document))?$");
            if(!choose.Success)return false;
            int n;string ordinal=choose.Groups["n"].Value;
            if(ordinal=="last")n=FileCount;
            else if(!int.TryParse(ordinal,out n))
            {
                int k=Array.IndexOf(new[]{"one","two","three","four","five","first","second","third","fourth","fifth"},ordinal);
                n=k%5+1;
            }
            if(n<1||n>FileCount){FileFeedback("That item isn’t in this list.");return true;}
            if(choose.Groups["cmd"].Value.StartsWith("compare"))ShowFiles(selectedFile,n-1);
            else ShowFiles(n-1,-1,choose.Groups["cmd"].Value=="open");
            return true;
        }
    }
}
