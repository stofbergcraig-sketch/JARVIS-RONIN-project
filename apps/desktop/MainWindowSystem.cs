using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hermes.Core;
using Hermes.Platform;
using Microsoft.Web.WebView2.Core;

namespace Hermes.Desktop
{
    internal sealed class StartReport
    {
        internal string Network,Renderer,Agent,Chat,Models;
        internal long Elapsed;

        private static string Observe(Func<string> check,string unavailable)
        {
            try {return check();}
            catch(OperationCanceledException){throw;}
            catch(Exception error){if(error is OutOfMemoryException)throw;return unavailable;}
        }
        internal static StartReport Inspect(IProviderTransport provider,bool plan,bool research,CancellationToken token)
        {
            var clock=Stopwatch.StartNew();
            var result=new StartReport();
            result.Network=Observe(()=>NetworkInterface.GetIsNetworkAvailable()?"Adapter connected · Internet not tested":"No active network link","Link status unavailable");
            result.Renderer=Observe(()=>{
                string version=CoreWebView2Environment.GetAvailableBrowserVersionString();
                return string.IsNullOrEmpty(version)?"Studio runtime missing":"WebView2 "+version;
            },"Studio runtime unavailable");
            token.ThrowIfCancellationRequested();
            result.Agent=Observe(()=>LocalSessionPlanner.PinnedRuntimePresent()?
                (plan||research?"Files verified · "+(plan&&research?"planner and search":plan?"planner enabled":"search enabled"):"Files verified · optional tools off"):
                "Unavailable · timed outline only","Unavailable · timed outline only");
            token.ThrowIfCancellationRequested();
            result.Chat=Observe(()=>{
                // Never bring a server online, submit a prompt or load weights to fill a status label.
                var seen=new LocalCatalogue(provider).Inspect(token,false);
                result.Models=string.Join(", ",seen.Select(x=>x.Name+(x.Warm?" (loaded)":"")));
                return seen.Count==0?"No supported local model":seen.Count+" local model"+(seen.Count==1?"":"s");
            },"Not responding · commands available");
            result.Elapsed=clock.ElapsedMilliseconds;
            return result;
        }
    }

    internal sealed partial class MainWindow
    {
        private CancellationTokenSource starting;
        internal void SkipIntro() {core.EndIntro();}
        internal bool IncludeRam {get{return allowed;}}
        internal StartReport Computer {get;private set;}
        internal bool CheckingServices {get{return starting!=null;}}
        internal void InspectServices()
        {
            if(closing||starting!=null||assistant==null)return;
            var work=starting=new CancellationTokenSource();
            bool planner=OptionalAdapters.PlanningAllowed(assistant.Preferences.LocalPlanning);
            bool research=assistant.Preferences.PublicSources && Environment.GetEnvironmentVariable("HERMES_DISABLE_ADAPTERS")!="1";
            Task.Run(()=>{
                StartReport snapshot=null;
                try{snapshot=StartReport.Inspect(new ProviderHttpTransport(),planner,research,work.Token);}
                catch(OperationCanceledException){}
                finally
                {
                    if(!closing && !IsDisposed && IsHandleCreated)
                    {
                        try {BeginInvoke(new Action(()=>{
                            if(!closing&&starting==work)
                            {
                                starting=null;Computer=snapshot;
                                if(snapshot!=null)core.UpdateIntro(BootLines());
                            }
                            work.Dispose();
                        }));}
                        catch(InvalidOperationException){work.Dispose();}
                    }
                    else work.Dispose();
                }
            });
        }
        private void CancelStartup()
        {
            var work=starting;starting=null;
            if(work!=null)try{work.Cancel();}catch(ObjectDisposedException){}
        }
        private string VoiceHealth()
        {
            if(assistant==null)return "Unavailable";
            string name=WindowsVoice.LockedProfile(assistant.Preferences.Voice);
            if(!LocalSpeech.Available(name))return "HERMES · unavailable";
            if(RvcSpeech.Warming)return "HERMES · warming up";
            return string.IsNullOrEmpty(RvcSpeech.Device)?"HERMES · files present":"HERMES · "+RvcSpeech.Device;
        }
        private string[] BootLines()
        {
            var r=Computer;
            return new[]{"Voice   ·   "+VoiceHealth(),MicrophoneBlocked?"Microphone   ·   muted":"Microphone   ·   enabled",
                r==null?"Checking local services…":"Ollama   ·   "+r.Chat,r==null?"Local tools   ·   checking":"Studio   ·   "+r.Renderer,
                r==null?"Checking link…":r.Network,r==null?"Planner   ·   checking":"Agent   ·   "+r.Agent};
        }
        internal string ServiceSummary()
        {
            var r=Computer;
            var report=new List<string>{
                "Voice    /    "+VoiceHealth(),
                "Microphone    /    "+(MicrophoneBlocked?"Muted":"Enabled"),
                "VoiceOS    /    Not connected. Built-in dictation retained."
            };
            if(r!=null)
            {
                report.Add("Ollama    /    "+r.Chat);
                if(!string.IsNullOrEmpty(r.Models))report.Add("Models    /    "+r.Models);
                report.Add("Nous    /    "+r.Agent);
                report.Add("Studio    /    "+r.Renderer);
                report.Add("Network    /    "+r.Network);
                report.Add("Last check took "+r.Elapsed+" ms. No model was started for this check.");
            }
            if(starting!=null)report.Add("Checking installed services…");
            return string.Join("\r\n\r\n",report);
        }
        private bool SystemRequest(string q)
        {
            switch(q)
            {
                case "show me my system":case "show my system":case "show me the system":case "show system metrics":
                case "system metrics":case "system monitor":case "computer diagnostics":case "show system status":
                case "open system monitor":case "show pc stats":case "show me my pc stats":
                    ShowMissions();if(missionWindow!=null)missionWindow.OpenSystem(false);return true;
                case "show startup checks":case "show startup status":case "check local services":
                    ShowMissions();if(missionWindow!=null)missionWindow.OpenSystem(true);return true;
                case "hide system monitor":case "close system monitor":case "close mission control":
                    if(missionWindow!=null&&!missionWindow.IsDisposed)missionWindow.Close();
                    return true;
                case "skip the intro":case "skip intro":case "skip startup animation":
                    core.EndIntro();return true;
                default:return false;
            }
        }
    }
}
