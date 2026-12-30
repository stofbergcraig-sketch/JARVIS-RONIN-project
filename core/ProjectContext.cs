using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Hermes.Core
{
    // These are owner notes. Folder names are labels, never an authority to read files.
    internal sealed class ProjectContext
    {
        internal const string FileName = "project-context.json";
        internal const string BookmarkName = "session-bookmark.txt";
        internal string Goal = "";
        internal string Next = "";
        internal string[] Folders = new string[0];
        internal string[] Constraints = new string[0];
        private const int MaxBytes = 16384;

        private static string Location(string directory, bool bookmark)
        {
            // The caller supplies only the app profile, never a path from dictation or JSON.
            if (string.IsNullOrWhiteSpace(directory) || !Regex.IsMatch(directory, @"^[a-zA-Z]:[\\/]"))
                throw new InvalidDataException("A local " + RoninIdentity.Display + " profile is required.");
            var root = new DirectoryInfo(directory);
            if (root.Parent == null || new DriveInfo(root.Root.FullName).DriveType != DriveType.Fixed)
                throw new InvalidDataException("A local " + RoninIdentity.Display + " profile is required.");
            var chain = new Stack<DirectoryInfo>();
            for (var current=root; current.Parent!=null; current=current.Parent) chain.Push(current);
            foreach (var part in chain)
                if ((part.Attributes & FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Linked project files are unavailable.");
            var file = Path.Combine(root.FullName,bookmark ? BookmarkName : FileName);
            try
            {
                if ((File.GetAttributes(file) & (FileAttributes.ReparsePoint | FileAttributes.Directory))!=0)
                    throw new InvalidDataException("Linked project files are unavailable.");
            }
            catch (FileNotFoundException) { }
            return file;
        }

        internal static bool IsFileError(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is System.Security.SecurityException || error is NotSupportedException;
        }

        private static string Read(string directory, bool bookmark)
        {
            var path=Location(directory,bookmark);
            try
            {
                using (var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    if (input.Length>MaxBytes) throw new InvalidDataException("Project file too large.");
                    using (var reader=new StreamReader(input,new UTF8Encoding(false,true))) return reader.ReadToEnd();
                }
            }
            catch (FileNotFoundException) { return null; }
        }

        private static void Write(string directory, bool bookmark, string text)
        {
            var path=Location(directory,bookmark);
            var pending=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            var bytes=new UTF8Encoding(false,true).GetBytes(text);
            if (bytes.Length>MaxBytes) throw new InvalidDataException("Project file too large.");
            bool created=false;
            try
            {
                using (var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    output.Write(bytes,0,bytes.Length);
                    output.Flush(true);
                }
                if (File.Exists(path)) File.Replace(pending,path,null);
                else File.Move(pending,path);
                created=false;
            }
            finally { if (created) File.Delete(pending); }
        }

        internal static string ReadBookmark(string directory) { return Read(directory,true); }
        internal static void SaveBookmark(string directory,string text) { Write(directory,true,text); }
        internal static void ForgetBookmark(string directory) { File.Delete(Location(directory,true)); }

        internal static ProjectContext Load(string directory)
        {
            try { return ReadChecked(directory); }
            catch (Exception error)
            {
                if (!IsFileError(error)) throw;
                return new ProjectContext();
            }
        }

        private static string Single(object raw)
        {
            var value=raw as string;
            if (value==null || value.Length>240 || value.Any(char.IsControl))
                throw new InvalidDataException("Use a single line of up to 240 characters.");
            return value.Trim();
        }

        private static string[] Lines(object raw)
        {
            var values=raw as object[];
            if (values==null || values.Length>8) throw new InvalidDataException("Use up to eight items.");
            return values.Select(Single).Where(s=>s.Length>0).ToArray();
        }

        internal static ProjectContext ReadChecked(string directory)
        {
            var text=Read(directory,false);
            var project=new ProjectContext();
            if (text==null) return project;
            var json=new JavaScriptSerializer { RecursionLimit=5,MaxJsonLength=MaxBytes };
            Dictionary<string,object> fields;
            try { fields=json.DeserializeObject(text) as Dictionary<string,object>; }
            catch (InvalidOperationException ex) { throw new InvalidDataException("Invalid project context.",ex); }
            if (fields==null) throw new InvalidDataException("Expected a project object.");
            foreach (var field in fields)
                switch (field.Key)
                {
                    case "goal": project.Goal=Single(field.Value); break;
                    case "nextStep": project.Next=Single(field.Value); break;
                    case "folders": project.Folders=Lines(field.Value); break;
                    case "constraints": project.Constraints=Lines(field.Value); break;
                    default: throw new InvalidDataException("Unknown project field.");
                }
            return project;
        }

        internal void Save(string directory)
        {
            var json=new JavaScriptSerializer();
            Write(directory,false,"{\r\n  \"goal\": "+json.Serialize(Single(Goal))+
                ",\r\n  \"nextStep\": "+json.Serialize(Single(Next))+
                ",\r\n  \"constraints\": "+json.Serialize(Lines(Constraints))+
                ",\r\n  \"folders\": "+json.Serialize(Lines(Folders))+"\r\n}\r\n");
        }

        internal string Description()
        {
            var lines=new List<string>();
            if (Goal.Length>0) lines.Add("Goal · "+Goal);
            if (Next.Length>0) lines.Add("Next · "+Next);
            if (Constraints.Length>0) lines.Add("Constraints · "+string.Join(" · ",Constraints));
            if (Folders.Length>0) lines.Add("Folders · "+string.Join(" · ",Folders));
            return lines.Count==0 ? "No project details yet. Say “Edit project context” to add them." : string.Join("\n",lines);
        }

        internal static string ForChat(string directory,string question)
        {
            if (string.IsNullOrEmpty(directory) || !Regex.IsMatch(question,
                @"\b(?:project|our work|my work|what (?:should|could|do) (?:we|i) (?:do|try) next|next steps?|constraints?|current goal|working on|current plan|this plan|my plan|our plan|this approach|my approach|our approach|this design|our design)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return null;
            var p=Load(directory);
            // Never pass a path pasted into a free-text field on to a model either.
            Func<string,bool> safe=value=>!Regex.IsMatch(value,@"(?:[A-Za-z]:[\\/]|\\\\|file://|(?:^|\s)[~/]/?\w)",RegexOptions.IgnoreCase);
            if (!safe(p.Goal)) p.Goal="";
            if (!safe(p.Next)) p.Next="";
            p.Constraints=p.Constraints.Where(safe).ToArray();
            if (p.Goal.Length==0 && p.Next.Length==0 && p.Constraints.Length==0) return null;
            // File paths stay in the editor. The local model gets only the relevant planning facts.
            return new JavaScriptSerializer().Serialize(new { goal=p.Goal, nextStep=p.Next, constraints=p.Constraints.Take(5) });
        }
    }
}
