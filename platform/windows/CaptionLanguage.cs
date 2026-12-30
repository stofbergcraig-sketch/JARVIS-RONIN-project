using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Hermes.Core;

namespace Hermes.Platform
{
    // The file stays with the existing caption reader. Only cue text crosses
    // this private pipe. The worker has no picker, history, shell or provider.
    internal static class CaptionLanguage
    {
        private const string Package="bergamot-0.6.0";
        private const string SystemNodeHash="B7D912484D42E7A0D0CB5B26A86410EC973A79ECE7D61AD535E2D1A97A9026E1";
        private static readonly string SystemNode=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs","node.exe");
        private static readonly Dictionary<string,string> Pins=new Dictionary<string,string>{
            {"bergamot.cjs","46A00B1FAA1A3B05668D277AE6BF52E03B4AE562DBB249DFA480CF3B650021EE"},
            {"bergamot-translator.wasm","A3A89D9AD0A4ED8F27BF3E403701B23F5709816F6376438503F2FA5B0182C2DC"},
            {"model.esen.intgemm.alphas.bin","4AED7734152AE0045D1A69AE49C86CFDA18F53C61F90E95E1D1DE1C7C7C3B033"},
            {"lex.50.50.esen.s2t.bin","E2610211D3B9577D012638FE7E7E74ED7B4B708CE96B9E792E67C282A6492DAA"},
            {"vocab.spm","5AE254FA9B15AA182E70FD2A6186B1333C63A29A48043A9224C6AA4FCAC058AD"},
            {"model.enes.intgemm.alphas.bin","3B1C399511C01C84C36FAE5C0524DF44096288EFDC8236E182B5C97D7AD2244C"},
            {"lex.50.50.enes.s2t.bin","7D51237C0A07027DCD61643CFBBB0F8C48597D19907EF53D2CAE9D6BEC2CF25C"}
        };
        private static string DirectoryName()
        {
            if(Environment.GetEnvironmentVariable("HERMES_DISABLE_ADAPTERS")=="1" ||
                (PortableNode.Find()==null && !File.Exists(SystemNode)))return null;
            return EngineeringWorker.ToolRoots().Select(root=>Path.Combine(root,Package)).FirstOrDefault(folder=>
                File.Exists(Path.Combine(folder,"ronin-caption.cjs")) && Pins.Keys.All(name=>File.Exists(Path.Combine(folder,name))));
        }
        internal static bool Installed {get{return DirectoryName()!=null;}}
        private static void Verify(IList<LocalPaths> locks,string file,string hash)
        {
            locks.Add(new LocalPaths(file,false));
            if(EngineeringWorker.Digest(EngineeringWorker.CheckFile(file,192L<<20))!=hash)
                throw new NotSupportedException("The translation runtime has changed.");
        }
        // Keep mismatched readings out of the automatic lane. Don't guess at
        // a unit conversion, or replace a drawing dimension with invented text.
        private static readonly Regex Figure=new Regex(@"[−-]?\d+(?:[.,]\d+)*",RegexOptions.CultureInvariant);
        private static IEnumerable<string> Figures(string value)
        {
            return Figure.Matches(value).Cast<Match>().Select(m=>m.Value.Replace('−','-').Replace(',','.'));
        }

        private const RegexOptions IgnoreCase=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        private static readonly Regex Train=new Regex(@"\b(?:railway|railroad|station platform|rail service|metro station|(?:the|a|your|next|local|last|first|morning|evening|express|commuter) train|train (?:station|arriv\w*|depart\w*|leav\w*))\b",IgnoreCase);
        private static readonly Regex NumberedPlatform=new Regex(@"\Aplatform (?<n>[0-9]{1,3}[a-z]?|[a-z]+(?:[ -][a-z]+)?)(?<end>[.!?…]?)\z",IgnoreCase);
        private static readonly string[] PlatformNumbers=("cero uno dos tres cuatro cinco seis siete ocho nueve diez once doce trece catorce quince dieciséis diecisiete dieciocho diecinueve veinte").Split(' ');
        internal static CaptionCue RenderCue(CaptionTrack input,int i,string pair,string words)
        {
            var cue=input.Lines[i];
            if(Figure.IsMatch(cue.Words) && !Figures(cue.Words).SequenceEqual(Figures(words)))
                return new CaptionCue(cue.Start,cue.End,cue.Words,true);

            // A stand-alone numbered platform is ambiguous. Use only the
            // immediately preceding, non-overlapping cue in this same track.
            if(pair=="enes" && i>0 && Regex.IsMatch(words,@"\A(?:la )?plataforma ",IgnoreCase))
            {
                var previous=input.Lines[i-1];
                var subject=NumberedPlatform.Match(cue.Words);
                if(subject.Success && previous.End<=cue.Start && cue.Start-previous.End<=4000 && Train.IsMatch(previous.Words))
                {
                    // Use the source number. Preserve suffixes such as 12B and
                    // don't let a translated word silently change the platform.
                    string label=subject.Groups["n"].Value;
                    int number;
                    if(LocalIntents.TrySpokenNumber(label.ToLowerInvariant().Replace('-',' '),out number)
                        && !Char.IsDigit(label[0]) && number>=0 && number<PlatformNumbers.Length)
                        label=PlatformNumbers[number];
                    else if(!Char.IsDigit(label[0]))
                        label=null;
                    if(label!=null)words="Andén "+label+subject.Groups["end"].Value;
                }
            }
            return new CaptionCue(cue.Start,cue.End,words);
        }

        internal static CaptionTrack Translate(CaptionTrack input,string pair,Action<int> progress,CancellationToken cancel)
        {
            if(pair!="esen" && pair!="enes")throw new NotSupportedException("No local pack for this language pair.");
            var folder=DirectoryName();
            if(folder==null)throw new NotSupportedException("The subtitle translator is unavailable.");
            cancel.ThrowIfCancellationRequested();
            var guards=new List<LocalPaths>();
            byte[] packet=null;
            try
            {
                string portable=PortableNode.Find();
                string node=portable ?? SystemNode;
                Verify(guards,node,portable==null?SystemNodeHash:PortableNode.TrustedHash);
                using(var resource=typeof(CaptionLanguage).Assembly.GetManifestResourceStream("Ronin.Translate.cjs"))
                using(var sha=SHA256.Create())
                {
                    if(resource==null)throw new NotSupportedException("The translation adapter is unavailable.");
                    Verify(guards,Path.Combine(folder,"ronin-caption.cjs"),BitConverter.ToString(sha.ComputeHash(resource)).Replace("-",""));
                }
                foreach(var pin in Pins)
                {
                    cancel.ThrowIfCancellationRequested();
                    Verify(guards,Path.Combine(folder,pin.Key),pin.Value);
                }
                var info=new ProcessStartInfo(node,"--no-addons --no-warnings --permission --allow-fs-read=. --max-old-space-size=96 ronin-caption.cjs"){
                    WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardError=true,RedirectStandardInput=true,RedirectStandardOutput=true
                };
                var env=info.EnvironmentVariables;env.Clear();
                env["SYSTEMROOT"]=env["WINDIR"]=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                env["PATH"]=Environment.SystemDirectory;
                var json=new JavaScriptSerializer{MaxJsonLength=2*1024*1024,RecursionLimit=5};
                packet=Encoding.UTF8.GetBytes(json.Serialize(new {pair,lines=input.Lines.Select(line=>line.Words).ToArray()}));
                if(packet.Length>2*1024*1024)throw new InvalidDataException("Too many captions.");
                var translated=new List<CaptionCue>();
                using(var timer=CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    timer.CancelAfter(180000);
                    try
                    {
                        using(var child=new OwnedWorker(info,packet,timer.Token))
                        {
                            int percent=0;
                            for(int i=0;i<input.Lines.Length;i++)
                            {
                                timer.Token.ThrowIfCancellationRequested();
                                var response=child.Output.ReadLine();
                                timer.Token.ThrowIfCancellationRequested();
                                if(String.IsNullOrEmpty(response)||response.Length>6000)throw new InvalidDataException("Missing translation.");
                                var words=json.Deserialize<string>(response);
                                if(String.IsNullOrWhiteSpace(words))throw new InvalidDataException("Empty translation.");
                                translated.Add(RenderCue(input,i,pair,words));
                                int current=100*translated.Count/input.Lines.Length;
                                if(current>percent){percent=current;progress(current);}
                            }
                            if(child.Output.ReadLine()!=null || !child.Succeeded(2000))throw new InvalidDataException("Incomplete translation.");
                        }
                    }
                    catch(Exception ex)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if(timer.IsCancellationRequested)throw new IOException("The local translation timed out.",ex);
                        throw;
                    }
                }
                cancel.ThrowIfCancellationRequested();
                return new CaptionTrack(translated,(pair=="esen"?"English":"Spanish")+" translation · automatic",input.Duration,input);
            }
            finally
            {
                foreach(var file in guards)file.Dispose();
                if(packet!=null)Array.Clear(packet,0,packet.Length);
            }
        }
    }
}
