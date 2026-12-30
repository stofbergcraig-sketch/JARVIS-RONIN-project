using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace Hermes.Storage
{
    internal sealed class ReviewChecks : PersonalRecord
    {
        internal sealed class Grade
        {
            public string Image {get;set;}
            public int[] Marks {get;set;}
            public string[] Notes {get;set;}
            public int[] TrialMarks {get;set;}
            public string[] TrialNotes {get;set;}
            public Grade()
            {
                Marks=new int[7];Notes=Enumerable.Repeat("",7).ToArray();
                TrialMarks=new int[19];TrialNotes=Enumerable.Repeat("",19).ToArray();
            }
        }
        public List<Grade> Images {get;set;}
        public ReviewChecks(){Images=new List<Grade>();}
        internal static string Image()
        {
            using(var sha=SHA256.Create())
            using(var source=File.OpenRead(typeof(ReviewChecks).Assembly.Location))
                return BitConverter.ToString(sha.ComputeHash(source)).Replace("-","");
        }
        internal static string[][] Prompts(bool trials=false)
        {
            string resource=trials?"Ronin.PersonalTrials":"Ronin.PersonalChecks";
            using(var reader=new StreamReader(typeof(ReviewChecks).Assembly.GetManifestResourceStream(resource)))
            {
                var rows=reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Skip(1)
                    .Select(x=>x.Split('\t')).ToArray();
                if(rows.Length!=(trials?19:7) || rows.Any(x=>x.Length!=4))throw new InvalidDataException("Invalid question set.");
                return rows;
            }
        }
        internal static string Label(int index) {return index==1?"Pass":index==2?"Fail":"Untested";}
        internal Grade For(string image)
        {
            var grade=Images.SingleOrDefault(x=>x.Image==image);
            if(grade!=null)return grade;
            grade=new Grade {Image=image};
            Images.Insert(0,grade);
            if(Images.Count>12)Images.RemoveAt(12);
            return grade;
        }
        internal override void Check()
        {
            Ensure(Images!=null && Images.Count<=12 && Images.All(g=>g!=null && ValidText(g.Image,64) &&
                g.Image.Length==64 && g.Image.All(Uri.IsHexDigit) && g.Marks!=null && g.Marks.Length==7 &&
                g.Marks.All(x=>x>=0 && x<=2) && g.Notes!=null && g.Notes.Length==7 && g.Notes.All(x=>ValidText(x,240)) &&
                g.TrialMarks!=null && g.TrialMarks.Length==19 && g.TrialMarks.All(x=>x>=0 && x<=2) &&
                g.TrialNotes!=null && g.TrialNotes.Length==19 && g.TrialNotes.All(x=>ValidText(x,240))) &&
                Images.Select(x=>x.Image).Distinct().Count()==Images.Count);
        }
    }

    internal sealed class CaptionChoice : PersonalRecord
    {
        internal static readonly int[] Times={5,9,15};
        public bool Enabled {get;set;}
        public int Seconds {get;set;}
        public CaptionChoice(){Seconds=9;}
        internal override void Check(){Ensure(Times.Contains(Seconds));}
    }
}
