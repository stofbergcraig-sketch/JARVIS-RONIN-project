using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // A local document request is not a public search, path, shell command or
    // a request to execute the selected document. No free text is a file path.
    internal sealed class DocumentRequest
    {
        internal readonly string Term,Alias,Kind;
        internal readonly bool Valid;
        private static readonly Regex Extension=new Regex(@"\.(?:docx|pdf|xlsx|pptx|png|jpe?g|bmp|txt|md|csv|tsv|cs|py|js|json|srt|vtt|log|step|stp|fcstd|blend)$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static readonly Regex SensitiveName=new Regex(
            @"(?:^\.|^~|[\u0000-\u001F\u007F\u200B-\u200F\u202A-\u202E\u2066-\u2069]|(?<![\p{L}\p{N}])(?:appdata|onedrive|windows|node_modules|programdata|cookies|login data|wallet|keychain|recovery|private|sensitive|confidential|vault|payment|passwords?|passphrase|accounts?|banking|credentials?|secrets?|tokens?|keyrings?|passcodes?|auth|oauth|session|passwd|seeds?)(?![\p{L}\p{N}])|(?:api|private|ssh)[ _-]?keys?|id_rsa|id_ed25519|(?:secret|password|cookie|credential|token)[-_ .])",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private const string Noun=@"(?:files?|documents?|pdfs?|images?|photos?|pictures?|spreadsheets?|slides?|text files?|word documents?)";
        private DocumentRequest(string term,string alias,string kind)
        {
            Term=term.Trim();Alias=alias;Kind=kind;
            Valid=GoodTerm(Term)&&!SensitiveName.IsMatch(alias);
        }
        internal static bool GoodTerm(string term)
        {
            return term!=null && term.Length<=86 && !term.Contains("..") && !SensitiveName.IsMatch(term) &&
                Regex.IsMatch(term,@"\A[\p{L}\p{M}\p{N} +_#'’().,&-]*\z");
        }
        internal static string TypeOf(string name)
        {
            if(!Extension.IsMatch(name))return "";
            switch(Path.GetExtension(name).ToLowerInvariant())
            {
                case ".png":case ".jpg":case ".jpeg":case ".bmp":return "images";
                case ".xlsx":case ".csv":case ".tsv":return "sheets";
                case ".pdf":return "pdf";
                case ".pptx":return "slides";
                case ".docx":return "word";
                case ".step":case ".stp":case ".fcstd":case ".blend":return "models";
                default:return "text";
            }
        }
        private static string FilterOf(string noun)
        {
            if(noun.StartsWith("pdf"))return "pdf";
            if(noun.StartsWith("spreadsheet"))return "sheets";
            if(noun.StartsWith("slide"))return "slides";
            if(noun.StartsWith("word "))return "word";
            if(noun.StartsWith("text "))return "text";
            if(Regex.IsMatch(noun,"^(photo|image|picture)"))return "images";
            if(noun.StartsWith("document"))return "documents";
            return "all";
        }
        internal static bool Filter(string kind)
        {
            return Regex.IsMatch(kind??"",@"\A(?:all|documents|word|slides|images|sheets|text|pdf|models)\z");
        }
        internal static bool Matches(string name,string term,string kind)
        {
            string type=TypeOf(name);
            if(type=="" || (kind!=type && kind!="all" && !(kind=="documents" && type!="images" && type!="models")))return false;
            if(term=="")return true;
            string key=Regex.Replace(name,@"[_\-\s]+"," ");
            foreach(string token in Regex.Split(term,@"[_\-\s]+"))
                if(key.IndexOf(token,StringComparison.OrdinalIgnoreCase)<0)return false;
            return true;
        }
        internal static DocumentRequest Parse(string q)
        {
            if(String.IsNullOrEmpty(q)||q.Length>260)return null;
            if(Regex.IsMatch(q,@"^(?:(?:open|show|browse|bring up) (?:my |the )?)?(?:local files|file browser|document browser|file viewer|local file search)$"))
                return new DocumentRequest("","","all");
            var prefix=Regex.Match(q,@"^(?:please )?(?:(?:can|could|would) you )?(?:bring up|pull up|look up|retrieve|open|find|preview|locate|show(?: me)?|search for) (?:(?:my|a|an|the|local) )*(?<rest>.+)$");
            if(!prefix.Success)return null;
            string text=prefix.Groups["rest"].Value.Trim();
            if(Regex.IsMatch(text,@"^(?:windows )?file explorer\b|^(?:attached|this|that|these|both|those|current|your) (?:files?|documents?|photos?|images?|attachments?)\b"))return null;
            var where=Regex.Match(text,@" (?:in|under|from) (?:the |my )?(?<alias>[a-z0-9](?:[a-z0-9 -]{0,38}[a-z0-9])?)(?: folder)?$");
            string alias=where.Success?Regex.Replace(where.Groups["alias"].Value,@" folder$",""):"";
            if(where.Success)text=text.Substring(0,where.Index).Trim();
            var front=Regex.Match(text,@"^(?:(?:local|project) )?(?<noun>"+Noun+@")(?: (?:(?:called|named|matching|for|of|about|containing) )?(?<term>.+))?$");
            var back=Regex.Match(text,@"^(?<term>.+?) (?<noun>"+Noun+@")$");
            if(front.Success||back.Success)
            {
                var chosen=front.Success?front:back;
                string noun=chosen.Groups["noun"].Value,term=chosen.Groups["term"].Value;
                if(Regex.IsMatch(noun,@"^(?:images?|pictures?|photos?)$") && term!="" && alias=="" &&
                    !Regex.IsMatch(q,@"\b(?:my|local|called|named|matching)\b"))return null;
                return new DocumentRequest(term,alias,FilterOf(noun));
            }
            return Extension.IsMatch(text)?new DocumentRequest(text,alias,"all"):null;
        }
    }
}
