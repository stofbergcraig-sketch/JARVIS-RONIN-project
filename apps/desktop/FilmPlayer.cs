using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Hermes.Desktop
{
    // One owner-selected local file, pinned against replacement until the
    // player is closed. A title, a path or a subtitle never becomes script.
    internal sealed class FilmPlayer : Form
    {
        private readonly WebView2 viewer;
        private readonly LocalPaths pin;
        private readonly Timer sample=new Timer{Interval=1000};
        private readonly Label status;
        private readonly Action<int> save;
        private const string Host="https://player.ronin.invalid/";
        private const string Player=@"<!doctype html><meta charset=utf-8>
<meta http-equiv=""Content-Security-Policy"" content=""default-src 'none'; style-src 'unsafe-inline'; media-src 'self'; base-uri 'none'; form-action 'none'"">
<style>body{margin:0;background:black}video{display:block;width:100vw;height:100vh;object-fit:contain}</style>
<video controls playsinline preload=auto muted disablepictureinpicture controlslist=nodownload src=/movie></video>";
        private bool running,sampling,started,playWhenReady=true;
        private int last=-1;
        internal int Seconds {get;private set;}
        internal bool Ready {get;private set;}
        internal bool Playing {get;private set;}
        internal string State {get{return status.Text;}}
        internal bool Muted {get{return viewer.CoreWebView2==null || viewer.CoreWebView2.IsMuted;}}
        internal static string Position(int seconds)
        {
            var t=TimeSpan.FromSeconds(seconds);
            return ((int)t.TotalHours).ToString("00")+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00");
        }
        internal FilmPlayer(string profile,LocalPaths.LocalDocument item,int start,Action<int> saveProgress)
        {
            save=saveProgress;
            Text=RoninIdentity.Display+" · "+Path.GetFileNameWithoutExtension(item.Name);
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterParent;MinimumSize=new Size(500,330);Size=new Size(920,600);
            Font=new Font("Segoe UI",10);BackColor=Paper.Card;ForeColor=Paper.Ink;
            HandleCreated+=delegate { MainWindow.ApplyDarkFrame(Handle); };
            Load+=delegate { WindowEntrance.FitOwnedDialog(this); };
            var bar=new FlowLayoutPanel { Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(8) };
            var play=PlannerStyle.Button("Play",delegate { ControlFilm(true); });
            var pause=PlannerStyle.Button("Pause",delegate { ControlFilm(false); });
            var sound=new CheckBox {Text="Film sound",AutoSize=true,Enabled=false,Margin=new Padding(10,9,12,0)};
            status=new Label {Text="Opening at "+Position(start), AutoSize=true,ForeColor=PersonalDesk.Accent, Margin=new Padding(5,9,0,0),UseMnemonic=false};
            bar.Controls.AddRange(new Control[]{play,pause,sound,status});
            viewer=new WebView2 { Dock=DockStyle.Fill,DefaultBackgroundColor=Color.Black,CreationProperties=new CoreWebView2CreationProperties{
                UserDataFolder=Program.ValidateDataDirectory(Path.Combine(profile,"FilmPlayer")), IsInPrivateModeEnabled=true } };
            Controls.Add(viewer);Controls.Add(bar);
            pin=item.Open();
            Disposed+=delegate {sample.Dispose();pin.Dispose();};
            FormClosing+=delegate {sample.Stop();if(Ready && last!=Seconds)Persist();};
            sample.Tick+=async delegate {await Poll();};
            Shown+=async delegate {
                try
                {
                    await viewer.EnsureCoreWebView2Async(null);
                    if(IsDisposed)return;
                    var engine=viewer.CoreWebView2;
                    engine.IsMuted=true;
                    sound.Enabled=!VoicePolicy.PrivateReview;
                    sound.CheckedChanged+=async delegate {
                        if(viewer.IsDisposed)return;
                        try
                        {
                            engine.IsMuted=VoicePolicy.PrivateReview || !sound.Checked;
                            await viewer.ExecuteScriptAsync(engine.IsMuted?"document.querySelector('video').muted=true":"document.querySelector('video').muted=false");
                        }
                        catch(Exception){if(!IsDisposed)status.Text="Couldn’t switch the film audio.";}
                    };
                    viewer.AllowExternalDrop=false;
                    engine.Settings.AreHostObjectsAllowed=engine.Settings.IsWebMessageEnabled=false;
                    engine.Settings.AreDevToolsEnabled=engine.Settings.AreDefaultContextMenusEnabled=false;
                    engine.Settings.IsScriptEnabled=false;
                    engine.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
                    engine.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
                    engine.FrameNavigationStarting+=(s,e)=>e.Cancel=true;
                    engine.DownloadStarting+=(s,e)=>e.Cancel=true;
                    engine.NewWindowRequested+=(s,e)=>e.Handled=true;
                    engine.NavigationStarting+=(s,e)=>e.Cancel=e.Uri!=Host;
                    engine.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
                    engine.WebResourceRequested+=ServeFilm;
                    engine.NavigationCompleted+=(s,e)=>{
                        if(IsDisposed)return;
                        if(!e.IsSuccess){status.Text="Unable to open this local video ("+e.WebErrorStatus+").";return;}
                        Seconds=start;sample.Start();
                    };
                    engine.Navigate(Host);
                }
                catch(Exception){if(!IsDisposed)status.Text="Couldn’t start the local video player.";}
            };
        }
        internal static bool Range(string value,long length,out long start,out int count)
        {
            start=0;count=0;
            if(length<1)return false;
            long end=length-1;
            if(!String.IsNullOrEmpty(value))
            {
                var m=Regex.Match(value,@"\Abytes=(\d{1,19})-(\d{0,19})\z",RegexOptions.CultureInvariant);
                if(!m.Success || !Int64.TryParse(m.Groups[1].Value,out start) || start>=length ||
                    (m.Groups[2].Length>0 && (!Int64.TryParse(m.Groups[2].Value,out end) || end<start)))return false;
            }
            count=(int)Math.Min(1048576,Math.Min(end,length-1)-start+1);
            return true;
        }
        private static byte[] ReadRange(FileStream stream,long start,int count)
        {
            var b=new byte[count];
            stream.Position=start;int n=0;
            while(n<count)
            {
                int got=stream.Read(b,n,count-n);
                if(got==0)throw new EndOfStreamException();
                n+=got;
            }
            return b;
        }
        // Both routes are served from this process. No port, network fallback,
        // script bridge, folder mapping or arbitrary local URL is available.
        private async void ServeFilm(object sender,CoreWebView2WebResourceRequestedEventArgs e)
        {
            var env=viewer.CoreWebView2.Environment;
            e.Response=env.CreateWebResourceResponse(null,403,"Local only","Content-Type: text/plain");
            if(e.Request.Method!="GET")return;
            if(e.Request.Uri==Host)
            {
                e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(Player)),200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                return;
            }
            if(e.Request.Uri!=Host+"movie")return;
            using(var deferred=e.GetDeferral())
            {
                try
                {
                    string path=pin.Pathname;long size=new FileInfo(path).Length;
                    string range=e.Request.Headers.Contains("Range")?e.Request.Headers.GetHeader("Range"):"";
                    long start;int n;
                    if(!Range(range,size,out start,out n))
                    { e.Response=env.CreateWebResourceResponse(null,416,"Invalid range","Content-Range: bytes */"+size);return; }
                    // Open the handle while the player still owns the original
                    // file pin. Closing the window cannot retarget an async read.
                    byte[] data;
                    using(var input=File.OpenRead(path))
                        data=await Task.Run(()=>ReadRange(input,start,n));
                    if(IsDisposed || viewer.IsDisposed)return;
                    var kind=path.EndsWith(".webm",StringComparison.OrdinalIgnoreCase)?"webm":"mp4";
                    var headers="Content-Type: video/"+kind+"\r\nAccept-Ranges: bytes\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Length: "+n;
                    bool part=range!="" || n<size;
                    if(part)headers+="\r\nContent-Range: bytes "+start+"-"+(start+n-1)+"/"+size;
                    e.Response=env.CreateWebResourceResponse(new MemoryStream(data),part?206:200,part?"Partial Content":"OK",headers);
                }
                catch(Exception){if(!IsDisposed)status.Text="Unable to read that part of the film.";}
            }
        }
        private void Persist()
        {
            try {save(Seconds);last=Seconds;}
            catch(Exception ex)
            {
                if(!Program.IsStorageError(ex))throw;
                status.Text="Position could not be saved.";
            }
        }
        private int tries;
        private async Task Poll()
        {
            if(IsDisposed || sampling)return;
            sampling=true;
            try
            {
                string state=await viewer.ExecuteScriptAsync(@"(()=>{const v=document.querySelector('video');
                    if(!v||v.readyState<1||!Number.isFinite(v.duration))return -1;
                    return v.ended?0:(Math.floor(v.currentTime)+1)*(v.paused?-2:2);})()");
                if(IsDisposed)return;
                int sampleValue;
                if(!Int32.TryParse(state,out sampleValue) || sampleValue==-1)
                {
                    if(++tries>=12){sample.Stop();status.Text="The video or its codec isn’t supported.";}
                    return;
                }
                if(!started)
                {
                    started=true;
                    await viewer.ExecuteScriptAsync(@"(()=>{const v=document.querySelector('video');v.pause();v.currentTime=Math.min("+
                        Seconds.ToString(CultureInfo.InvariantCulture)+@",Math.max(0,v.duration-.25));})()");
                    if(IsDisposed)return;
                    Ready=true;status.Text=(playWhenReady?"Resuming at ":"Paused at ")+Position(Seconds);
                    if(playWhenReady)await viewer.ExecuteScriptAsync("document.querySelector('video').play().catch(()=>{})");
                    return;
                }
                Seconds=sampleValue==0?0:Math.Max(0,Math.Abs(sampleValue)/2-1);
                Playing=sampleValue>0;
                status.Text=(sampleValue==0?"Finished":Playing?"Playing":"Paused")+"    "+Position(Seconds);
                if(last<0 || Math.Abs(Seconds-last)>=3 || (!Playing && last!=Seconds)) Persist();
            }
            catch(Exception){if(!IsDisposed){sample.Stop();status.Text="Playback unavailable. Reopen the film.";}}
            finally{sampling=false;}
        }
        internal async void ControlFilm(bool play)
        {
            if(IsDisposed)return;
            if(!Ready){playWhenReady=play;return;}
            if(running)return;
            running=true;
            try
            {
                await viewer.ExecuteScriptAsync(play?"document.querySelector('video').play().catch(()=>{})":"document.querySelector('video').pause()");
                if(!IsDisposed)await Poll();
            }
            catch(Exception){if(!IsDisposed)status.Text="Use the film’s playback controls.";}
            finally{running=false;}
        }
    }
}
