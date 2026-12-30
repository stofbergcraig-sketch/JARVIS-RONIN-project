using System;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using Hermes.Platform;

namespace Hermes.Desktop
{
    // Metadata is the default. Selection authorises only a local rendering of
    // the chosen entry. Re-use the existing decoders without attaching a file
    // to a conversation or falling through to a vision/chat provider.
    internal sealed class FilePage
    {
        private static readonly Regex Sensitive=new Regex(
            @"(?:(?<![\p{L}\p{N}])(?:pass(?:words?|phrase|code)|private[ _-]?key|bearer|api[ _-]?key|authorization|access[ _-]?token|secret|recovery phrase|security code|card number|cvv|secrets?|credentials?|tokens?)(?![\p{L}\p{N}])|-----BEGIN [A-Z ]*PRIVATE|(?:ghp_|github_pat_|sk[-_])[A-Za-z0-9_-]{12}|[A-Za-z0-9+/_=-]{68,})",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        internal readonly LocalPaths.LocalDocument File;
        internal readonly string Body,Coverage;
        internal readonly byte[] Image;
        private FilePage(LocalPaths.LocalDocument file,string body,string note,byte[] image=null)
        {File=file;Body=body;Coverage=note;Image=image;}
        internal static FilePage Read(LocalPaths.LocalDocument row,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using(row.Open())
            using(var item=OrbAttachment.Read(row.FullName,token))
            {
                token.ThrowIfCancellationRequested();
                if(item.Photo!=null)
                {
                    using(var buffer=new MemoryStream())
                    {
                        item.Photo.Save(buffer,ImageFormat.Png);
                        token.ThrowIfCancellationRequested();
                        return new FilePage(row,null,"Local preview · "+item.Photo.Width+" × "+item.Photo.Height,buffer.ToArray());
                    }
                }
                if(item.Body!=null && Sensitive.IsMatch(item.Body))
                    return new FilePage(row,null,"This may contain sensitive information. The preview is hidden.");
                return new FilePage(row,item.Body,item.Coverage??"Read only");
            }
        }
        internal static object Summary(LocalPaths.LocalDocument file,int id)
        {
            return new {id,name=file.Name,type=file.Type,bytes=file.Size,
                updated=file.Updated.ToLocalTime().ToString("d MMM yyyy · HH:mm",CultureInfo.GetCultureInfo("en-GB"))};
        }
        internal object Details(string key)
        {
            return new {name=File.Name,path=File.FullName,note=Coverage,text=Body,image=Image==null?null:key};
        }
        internal static string Difference(FilePage left,FilePage right,CancellationToken token)
        {
            if(left.Body!=null && right.Body!=null)
            {
                var a=new AttachedFile(left.File.Name,null,left.Body,null,null);
                var b=new AttachedFile(right.File.Name,null,right.Body,null,null);
                return OrbFileComparison.CompareText(a,b,token);
            }
            if(left.Image!=null && right.Image!=null)
            {
                bool match=left.Image.Length==right.Image.Length;
                for(int i=0;match && i<left.Image.Length;i++)match=left.Image[i]==right.Image[i];
                return match?"The two rendered previews match. Original files can still differ.":"The two rendered previews differ.";
            }
            return "These formats can be viewed side by side. There is no comparable text.";
        }
    }
}
