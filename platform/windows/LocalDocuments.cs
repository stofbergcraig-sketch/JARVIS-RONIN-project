using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Hermes.Core;
using Microsoft.Win32.SafeHandles;

namespace Hermes.Platform
{
    internal sealed partial class LocalPaths
    {
        private const FileAttributes SkipAttributes=FileAttributes.Offline|FileAttributes.System|
            FileAttributes.Hidden|FileAttributes.ReparsePoint|FileAttributes.Encrypted|
            FileAttributes.Temporary|(FileAttributes)(0x00400000|0x00040000); // Recall on data access / open.

        private static bool AllowedEntry(string name,FileAttributes attributes)
        {
            return (attributes&SkipAttributes)==0 && name.Length<=160 &&
                name==name.TrimEnd(' ','.') && !DocumentRequest.SensitiveName.IsMatch(name);
        }
        private static void CheckFolderName(string root)
        {
            var path=Path.GetFullPath(root).TrimEnd('\\');
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
            foreach(var blocked in new[]{Environment.SpecialFolder.Windows,Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolder.ApplicationData})
            {
                string folder=Environment.GetFolderPath(blocked);
                if(folder!=""&&(path+"\\").StartsWith(folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose a personal project folder.");
            }
            int index=path.IndexOf('\\',3);
            if(path.Length<4 || index<0 && path.EndsWith(@":\Users",StringComparison.OrdinalIgnoreCase) ||
                path.Equals(home,StringComparison.OrdinalIgnoreCase) ||
                (index>=0 && path.Substring(1,index-1).Equals(@":\Users",StringComparison.OrdinalIgnoreCase) &&
                 !(path+"\\").StartsWith(home+"\\",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Choose one project folder.");
            for(var dir=new DirectoryInfo(path);dir.Parent!=null && !dir.FullName.Equals(home,StringComparison.OrdinalIgnoreCase);dir=dir.Parent)
                if(!AllowedEntry(dir.Name,dir.Attributes))throw new InvalidDataException("That location is outside local search.");
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct FileStandardInfo
        {
            internal long Allocated,Length;
            internal uint Links;
            internal byte Deleting,Directory;
        }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", EntryPoint="GetFileInformationByHandleEx", ExactSpelling=true, SetLastError=true)]
        [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool StandardInfo(SafeFileHandle f,int kind,out FileStandardInfo info,uint size);

        internal sealed class LocalDocument
        {
            internal readonly string FullName,Relative,Name,Type;
            internal readonly long Size;
            internal readonly DateTime Updated;
            private readonly FileIdentity origin;
            private readonly FolderScope source;
            internal LocalDocument(string full,string relative,SafeFileHandle pin,FolderScope folder)
            {
                source=folder;
                FullName=full;Relative=relative;Name=Path.GetFileName(full);
                Type=Path.GetExtension(Name).Substring(1).ToUpperInvariant();
                origin=Identity(pin);Size=FileSize(pin);Updated=File.GetLastWriteTimeUtc(full);
            }
            private static long FileSize(SafeFileHandle pin)
            {
                FileStandardInfo info;
                if(!StandardInfo(pin,1,out info,(uint)Marshal.SizeOf(typeof(FileStandardInfo)))||
                    info.Links!=1 || info.Deleting!=0 || info.Directory!=0)throw new IOException("Local single-link files only.");
                return info.Length;
            }
            internal LocalPaths Open()
            {
                var scope=new LocalPaths(FullName,false);
                try
                {
                    var handle=scope.pins[scope.pins.Count-1];
                    source.CheckIdentity(scope);
                    CheckFolderName(Path.GetDirectoryName(FullName));
                    if(!AllowedEntry(Name,File.GetAttributes(FullName)) || !origin.Equals(Identity(handle)) ||
                        FileSize(handle)!=Size || File.GetLastWriteTimeUtc(FullName)!=Updated)
                        throw new IOException("File changed. Refresh this search.");
                    return scope;
                }
                catch{scope.Dispose();throw;}
            }
            internal void ShowInExplorer()
            {
                if(VoicePolicy.Isolated)throw new InvalidOperationException("Explorer is disabled in isolation.");
                using(Open())
                {
                    IntPtr pidl;
                    uint attributes;
                    Marshal.ThrowExceptionForHR(SHParseDisplayName(FullName,IntPtr.Zero,out pidl,0,out attributes));
                    try
                    {
                        if(pidl==IntPtr.Zero)throw new IOException("No Windows item.");
                        Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(pidl,0,IntPtr.Zero,0));
                    }
                    finally{Marshal.FreeCoTaskMem(pidl);}
                }
            }
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("shell32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
        private static extern int SHParseDisplayName(string name,IntPtr bind,out IntPtr item,uint mask,out uint attributes);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("shell32.dll",ExactSpelling=true)]
        private static extern int SHOpenFolderAndSelectItems(IntPtr item,uint children,IntPtr ids,uint flags);

        internal sealed class SearchPage
        {
            private static readonly Regex Films = new Regex(@"\.(mp4|webm)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            private static readonly Regex Reading = new Regex(@"\.(docx|pdf|xlsx|pptx|txt|md|csv|tsv|png|jpe?g|bmp|step|stp|fcstd|blend)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            private readonly Regex shelf;
            internal readonly FolderScope Source;
            internal readonly int Limit;
            internal readonly List<LocalDocument> Items=new List<LocalDocument>();
            internal readonly string Term,Kind;
            internal bool Limited;
            internal SearchPage(FolderScope source,string term,string kind){Source=source;Term=term;Kind=kind;Limit=12;}
            internal SearchPage(FolderScope source,bool films){Source=source;Term=Kind="";shelf=films ? Films : Reading; Limit=films ? 600 : 1600;}
            internal bool Accept(string name,FileAttributes attributes,bool folder)
            {
                return AllowedEntry(name,attributes) && (folder || (shelf==null ? DocumentRequest.Matches(name,Term,Kind) : shelf.IsMatch(name)));
            }
        }

        internal sealed class FolderScope
        {
            private readonly FileIdentity origin;
            private readonly int directoryIndex;
            internal readonly string Root;
            // Persist only with an explicitly remembered collection, inside
            // its protected settings. Reopening the same *path* is not enough.
            internal string DirectoryId
            {
                get{return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0:X16}{1:X16}{2:X16}",origin.Volume,origin.High,origin.Low);}
            }
            internal FolderScope(string root)
            {
                using(var pin=new LocalPaths(root,true))
                {
                    CheckFolderName(pin.Pathname);
                    Root=pin.Pathname;
                    directoryIndex=pin.pins.Count-1;
                    origin=Identity(pin.pins[directoryIndex]);
                }
            }
            // A rename can preserve the file's identity while replacing the
            // directory the user approved. Recheck both with the handles that
            // already pin the entire path, including all intermediate folders.
            internal void CheckIdentity(LocalPaths path)
            {
                if(path.pins.Count<=directoryIndex || !origin.Equals(Identity(path.pins[directoryIndex])))
                    throw new IOException("Folder changed. Choose it again.");
            }
            internal SearchPage Read(string term,string kind,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if(!DocumentRequest.GoodTerm(term) || !DocumentRequest.Filter(kind))
                    throw new InvalidDataException("Choose a simple file name.");
                return Scan(new SearchPage(this,term,kind),token);
            }
            internal SearchPage Browse(bool films,CancellationToken token)
            {
                return Scan(new SearchPage(this,films),token);
            }
            private SearchPage Scan(SearchPage page,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                using(var pin=new LocalPaths(Root,true))
                {
                    CheckIdentity(pin);
                    CheckFolderName(Root);
                    int visited=0,skipped=0;
                    var names=new List<string>();
                    Walk(Root,"","",0,names,ref visited,ref skipped,token,page);
                    page.Limited=visited>=4000 || names.Count>=page.Limit || skipped>0;
                    page.Items.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.Relative,b.Relative));
                    return page;
                }
            }
        }
    }
}
