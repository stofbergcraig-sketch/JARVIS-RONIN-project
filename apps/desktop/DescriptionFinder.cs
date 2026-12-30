using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Hermes.Core;
using Hermes.Platform;
using Item=Hermes.Platform.LocalPaths.LocalDocument;

namespace Hermes.Desktop
{
    internal sealed class DescriptionFinder
    {
        internal sealed class Hit
        {
            internal Item File;
            internal int Rank,Count,Total;
            internal bool InText;
            public override string ToString()
            {
                return File.Updated.ToLocalTime().ToString("dd MMM yy")+"    "+File.Relative;
            }
            internal string Detail
            {
                get
                {
                    return (Total==0?"Date or type match":Count+" of "+Total+" clues, "+(InText?"including document text":"in the name or folder"))+
                        "    ·    "+File.Type+"    ·    "+Math.Max(1,File.Size/1024)+" KB"+Environment.NewLine+File.Relative;
                }
            }
        }
        internal readonly List<Hit> Hits=new List<Hit>();
        internal readonly string Status;
        internal DescriptionFinder(LocalPaths.FolderScope folder,DescriptionQuery query,bool includeText,CancellationToken token)
        {
            var page=folder.Browse(false,token);
            int read=0;long left=8L*1024*1024;
            bool limited=page.Limited;
            var timer=Stopwatch.StartNew();
            foreach(var item in page.Items.OrderByDescending(x=>x.Updated))
            {
                token.ThrowIfCancellationRequested();
                if(!query.DateAndType(item.Updated.ToLocalTime(),item.Type))continue;
                string name=Path.GetFileNameWithoutExtension(item.Name),parent=Path.GetDirectoryName(item.Relative)??"";
                int count;
                int score=query.Score(name,parent,null,out count);
                int found=count;
                if(includeText && count<query.TermCount && new[]{"DOCX","MD","TXT","CSV","TSV"}.Contains(item.Type))
                {
                    if(read>=60 || item.Size>(item.Type=="DOCX"?750000:65536) || item.Size>left || timer.ElapsedMilliseconds>4500)limited=true;
                    else
                    {
                        read++;left-=item.Size;
                        try
                        {
                            using(item.Open())
                            using(var doc=OrbAttachment.Read(item.FullName,token))
                            {
                                if(String.IsNullOrWhiteSpace(doc.Body))limited=true;
                                else
                                {
                                    string body=doc.Body;
                                    if(body.Length>64000){limited=true;body=body.Substring(0,64000);}
                                    score=query.Score(name,parent,body,out count);
                                }
                            }
                        }
                        catch(Exception ex)
                        {
                            if(!Program.IsStorageError(ex) && !(ex is FormatException) && !(ex is System.Xml.XmlException))throw;
                            limited=true;
                        }
                    }
                }
                if(score>0)Hits.Add(new Hit{File=item,Rank=score,Count=count,Total=query.TermCount,InText=count>found});
            }
            Hits.Sort((a,b)=>b.Count!=a.Count?b.Count.CompareTo(a.Count):b.Rank!=a.Rank?b.Rank.CompareTo(a.Rank):
                b.File.Updated!=a.File.Updated?b.File.Updated.CompareTo(a.File.Updated):StringComparer.OrdinalIgnoreCase.Compare(a.File.Relative,b.File.Relative));
            Status=(Hits.Count==0?"No matches":Hits.Count>75?"Top 75 of "+Hits.Count+" matches":Hits.Count+" match"+(Hits.Count==1?"":"es"))+
                "  ·  "+page.Items.Count+" file names"+(includeText?"  ·  "+read+" texts":"")+
                (limited?"  ·  Some items skipped. Narrow the folder.":"");
        }
    }
}
