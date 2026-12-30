using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    // Deliberately local and deterministic. Names, folder names, dates and
    // optionally text hits are separate evidence, never instructions.
    internal sealed class DescriptionQuery
    {
        private static readonly Regex Words=new Regex(@"[\p{L}\p{Nd}]+");
        private static readonly string[] Fillers=("my the a an that those this these for which with of from by " +
            "in on during about i me we made saved changed edited wrote did called containing file files document documents " +
            "one last year please where is are was were find search look up locate named under around back sometime month week today yesterday modified description").Split(' ');
        private static readonly string[][] Types={
            new[]{"word","docx"},new[]{"pdf","pdf"},new[]{"spreadsheet","xlsx","csv","tsv"},
            new[]{"excel","xlsx","csv","tsv"},new[]{"presentation","pptx"},new[]{"slides","pptx"},
            new[]{"photo","jpg","jpeg","png","bmp"},new[]{"picture","jpg","jpeg","png","bmp"},
            new[]{"image","jpg","jpeg","png","bmp"},new[]{"cad","fcstd","stp","step"},new[]{"text","txt","md"},
            new[]{"powerpoint","pptx"},new[]{"blender","blend"},new[]{"freecad","fcstd"},new[]{"step","stp","step"} };
        private static readonly string[][] Groups={
            new[]{"welding","weld","welds","welded","welder"},new[]{"assignment","assignments","coursework","assessment","assessments","homework","hw"},
            new[]{"drawing","drawings","blueprint"},new[]{"engineering","engineer","eng"},
            new[]{"revision","revise","revising"},new[]{"report","reports"},new[]{"essay","essays"},
            new[]{"measurement","measurements","measuring"},new[]{"aluminium","aluminum"},
            new[]{"machining","machined","machine"},new[]{"calculation","calculations","calcs"} };
        private readonly List<string[]> terms=new List<string[]>();
        private readonly string[] types;
        private readonly int year,month;
        private readonly DateTime start,end;
        internal bool Useful { get { return terms.Count>0 || types!=null || month>0 || year>0 || start!=default(DateTime); } }
        internal string Description
        {
            get
            {
                string dates=start!=default(DateTime) ? start.ToString("d MMM yyyy")+" – "+end.AddDays(-1).ToString("d MMM yyyy") :
                    ((month>0?CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month):"")+(year>0?" "+year:"")).Trim();
                return (dates.Length==0?"":"Modified "+dates+"    ·    ")+(types==null?"All supported types":String.Join(", ",types.Skip(1)).ToUpperInvariant());
            }
        }
        internal static string ParseRequest(string prompt)
        {
            var m=Regex.Match(prompt,@"^(?:(?:(?:find|locate|look for|search for)(?: me)? |where(?:'s| is| are) |show me )(?:that |those |my |the )?|(?:that|those) (?=.+\b(?:from|saved|modified|yesterday|last)\b))(.{2,145})$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!m.Success || Regex.IsMatch(prompt,@"\b(?:web|internet|online|google|youtube|trains?|emails?|calendar|reminders?|videos?|brave|news|weather|on screen)\b|[/\\:]",RegexOptions.IgnoreCase))return null;
            if(!Regex.IsMatch(prompt,@"\b(?:assignments?|coursework|essays?|spreadsheets?|files?|documents?|pdfs?|presentations?|homework|drawings?|blueprints?|reports?|pictures?|photos?|images?|slides|docx|xlsx|pptx|csv|freecad|blender)\b",RegexOptions.IgnoreCase))return null;
            if(!Regex.IsMatch(prompt,@"\b(?:that|my|those|last|from|wrote|saved|modified|edited|containing|about|description|around)\b",RegexOptions.IgnoreCase))return null;
            // A software release query can contain both "about" and "Blender".
            // Keep personal files and descriptions local, including reports about Blender.
            if(Regex.IsMatch(prompt,@"^(?:find(?: me)?|show me) (?:the )?(?:latest|newest|current) (?:information|info|release|version|update) (?:about|on|of|for) blender[.!?]?$",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return null;
            return m.Groups[1].Value;
        }
        internal DescriptionQuery(string input,DateTime today)
        {
            string text=(input??"").Trim().ToLowerInvariant();
            today=today.Date;
            if(Regex.IsMatch(text,@"\b(?:yesterday|today)\b"))
            {
                start=today.AddDays(text.Contains("yesterday")?-1:0);end=start.AddDays(1);
            }
            else if(Regex.IsMatch(text,@"\b(?:this|last) week\b"))
            {
                start=today.AddDays(-(((int)today.DayOfWeek+6)%7)-(text.Contains("last week")?7:0));end=start.AddDays(7);
            }
            else if(Regex.IsMatch(text,@"\b(?:this|last) month\b"))
            {
                start=new DateTime(today.Year,today.Month,1).AddMonths(text.Contains("last month")?-1:0);end=start.AddMonths(1);
            }
            if(text.Contains("last year"))year=today.Year-1;
            if(text.Contains("this year"))year=today.Year;
            foreach(Match match in Words.Matches(text))
            {
                string word=match.Value;
                int y;
                if(word.Length==4 && int.TryParse(word,out y) && y>=1970 && y<=2100){year=y;continue;}
                int index=Array.FindIndex(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames,n=>n.Length>=3 &&
                    (n.Equals(word,StringComparison.OrdinalIgnoreCase) || n.Substring(0,3).Equals(word,StringComparison.OrdinalIgnoreCase)));
                if(index>=0){month=index+1;continue;}
                if(Fillers.Contains(word))continue;
                var kind=Types.FirstOrDefault(g=>g[0]==word || g[0]+"s"==word);
                if(kind==null && Types.Any(g=>g.Skip(1).Contains(word)))kind=new[]{word,word};
                if(kind!=null){types=kind;continue;}
                if(terms.Count<10)terms.Add(Groups.FirstOrDefault(g=>g.Contains(word))??new[]{word});
            }
            if(year==0 && month>0 && Regex.IsMatch(text,@"\blast \w+"))year=today.Year-(today.Month<=month?1:0);
        }
        internal bool DateAndType(DateTime modified,string extension)
        {
            return (month==0 || modified.Month==month) && (year==0 || modified.Year==year) &&
                (start==default(DateTime) || modified>=start && modified<end) &&
                (types==null || types.Skip(1).Contains(extension.ToLowerInvariant()));
        }
        private static HashSet<string> Split(string text)
        {
            // Keep verbatim words as well as CamelCase and numbered runs,
            // e.g. WeldingAssignment3 and Unit4.
            var terms=new HashSet<string>(StringComparer.Ordinal);
            foreach(Match match in Words.Matches(text))
            {
                string word=match.Value;
                terms.Add(word.ToLowerInvariant());
                if(word.Length<2)continue;
                int from=0;
                for(int i=1;i<word.Length;i++)
                {
                    if(char.IsDigit(word[i-1])==char.IsDigit(word[i]) && !(char.IsLower(word[i-1]) && char.IsUpper(word[i])))continue;
                    terms.Add(word.Substring(from,i-from).ToLowerInvariant());from=i;
                }
                if(from>0)terms.Add(word.Substring(from).ToLowerInvariant());
            }
            return terms;
        }
        internal int Score(string name,string parent,string body,out int matched)
        {
            var title=Split(name);var folder=Split(parent);var contents=body==null ? null : Split(body);
            int score=0;matched=0;
            foreach(string[] term in terms)
            {
                if(term.Any(title.Contains))score+=12;
                else if(term.Any(folder.Contains))score+=6;
                else if(contents!=null && term.Any(contents.Contains))score+=4;
                else continue;
                matched++;
            }
            return matched==terms.Count ? 100+score : score;
        }
        internal int TermCount {get{return terms.Count;}}
    }
}
