using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Hermes.Core;

namespace Hermes.Platform
{
    // These independent one-shot workers share only interpreter verification,
    // an empty profile, lifetime policy and a bounded pipe. Search gets no project context.
    internal static class LocalSessionPlanner
    {
        private const string LauncherDigest = "A44065BB33F8184F832AB1FC37A91D5E7AC1CBF32B0F73A4DE173730CABE2E26";
        private const string AgentDigest = "87C33A54904BC99460D9C2BE6E85A30B4B44F353B728333EDA0BE5AE49D34B38";
        private const string PythonDigest = "EE82DFC67DA9339850A0E89B618F1B04437837ED3E39CA36C7E7D33A3A7900B7";
        private const string LibraryDigest = "86C602B02F5C17992E4C47BA3E3582966A1FDCFB4E3E347FC604B536EEB19DDC";
        private const string ClientDigest = "8769BB411EF74E94741002A95E05D3792F2B2C445F1CFD8FB73852B68609166E";
        private static readonly SemaphoreSlim Slot = new SemaphoreSlim(1, 1);

        private static bool Matches(string path, string digest)
        {
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == digest;
        }

        private static string Runtime(string home)
        {
            string installs = Path.Combine(home, "installs");
            if (!Directory.Exists(installs)) return null;
            using (new LocalPaths(installs, true))
            foreach (var install in Directory.EnumerateDirectories(installs).Take(4))
            {
                var envs = Path.Combine(install, "environments");
                if (!Directory.Exists(envs)) continue;
                using (new LocalPaths(envs, true))
                foreach (var env in Directory.EnumerateDirectories(envs).Take(8))
                {
                    string exe = Path.Combine(env, @"venv\Lib\site-packages\openai\__init__.py");
                    if (!File.Exists(exe)) continue;
                    using (new LocalPaths(exe, false))
                        if (Matches(exe, ClientDigest)) return Path.GetDirectoryName(Path.GetDirectoryName(exe));
                }
            }
            return null;
        }

        // Inspect pinned files without importing Python or contacting a provider.
        internal static bool PinnedRuntimePresent()
        {
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"hermes");
            string source=Path.Combine(root,"hermes-agent","run_agent.py");
            if(!File.Exists(source)||File.Exists(Path.Combine(root,"hermes-agent",".env")))return false;
            using(new LocalPaths(source,false))
            {
                if(!Matches(source,AgentDigest))return false;
                string lib=Runtime(root);
                if(lib==null)return false;
                string exe=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(lib)),@"Scripts\python.exe");
                string python=Path.Combine(root,@"tools\python-3.14.9+20261021-win32-x64\python.exe");
                string dll=Path.Combine(Path.GetDirectoryName(python),"python314.dll");
                using(new LocalPaths(exe,false))
                using(new LocalPaths(python,false))
                using(new LocalPaths(dll,false))
                    return Matches(exe,LauncherDigest)&&Matches(python,PythonDigest)&&Matches(dll,LibraryDigest);
            }
        }

        internal static Task<string> Plan(string brief, int minutes, Action<string> progress, CancellationToken token, bool enabled = false)
        {
            if (!OptionalAdapters.PlanningAllowed(enabled) || String.IsNullOrWhiteSpace(brief) ||
                brief.Length>3300 || minutes < 10 || minutes > 180) return Task.FromResult<string>(null);
            return Request(brief,minutes,progress,token,false);
        }

        internal static Task<string> FindSources(string query, bool allowed, CancellationToken token)
        {
            if (!allowed || Environment.GetEnvironmentVariable("HERMES_DISABLE_ADAPTERS")=="1" ||
                !PublicQuery.Safe(query)) return Task.FromResult<string>(null);
            return Request(query,0,null,token,true);
        }

        private static Task<string> Request(string brief,int minutes,Action<string> progress,CancellationToken token,bool search)
        {
            return Task.Run(async () => {
                if (!Slot.Wait(0,token)) return (string)null;
                try
                {
                    var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hermes");
                    var source = Path.Combine(root, "hermes-agent", "run_agent.py");
                    if (!File.Exists(source) || File.Exists(Path.Combine(root,"hermes-agent",".env"))) return null;
                    using (new LocalPaths(source, false))
                    {
                        if (!Matches(source, AgentDigest)) return null;
                        var lib = Runtime(root);
                        if (lib == null) return null;
                        var exe = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(lib)), @"Scripts\python.exe");
                        var interpreter = Path.Combine(root, @"tools\python-3.14.9+20261021-win32-x64\python.exe");
                        var dll = Path.Combine(Path.GetDirectoryName(interpreter), "python314.dll");
                        if (!File.Exists(exe) || !File.Exists(interpreter) || !File.Exists(dll)) return null;
                        using (new LocalPaths(interpreter, false))
                        using (new LocalPaths(lib, true))
                        using (new LocalPaths(exe, false))
                        using (new LocalPaths(dll, false))
                        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            deadline.CancelAfter(TimeSpan.FromSeconds(80));
                            if (!Matches(exe, LauncherDigest) || !Matches(interpreter, PythonDigest) || !Matches(dll, LibraryDigest)) return null;
                            if (search)
                            {
                                deadline.CancelAfter(TimeSpan.FromSeconds(16));
                                return Run(exe,Path.GetDirectoryName(source),lib,brief,0,null,deadline.Token,true);
                            }
                            progress("Preparing local model");
                            if (!await new GemmaConversationProvider(automatic:true).PreparePlannerAsync(deadline.Token).ConfigureAwait(false))
                                return null;
                            deadline.CancelAfter(TimeSpan.FromSeconds(55));
                            progress("Starting local planner");
                            return Run(exe, Path.GetDirectoryName(source), lib, brief, minutes, progress, deadline.Token);
                        }
                    }
                }
                catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); return null; }
                catch (Exception ex)
                {
                    if (!ProjectContext.IsFileError(ex) && !(ex is FormatException) && !(ex is OverflowException) && !(ex is System.ComponentModel.Win32Exception) &&
                        !(ex is InvalidOperationException)) throw;
#if LEGACY_PROVIDER_TESTS
                    Console.WriteLine("Planner unavailable: " + ex.GetType().Name);
#endif
                    return null;
                }
                finally { Slot.Release(); }
            }, token);
        }

        private static string Run(string exe, string code, string lib, string brief, int minutes, Action<string> progress, CancellationToken token, bool search=false)
        {
            string folder=Path.Combine(Path.GetTempPath(),"RoninPlan-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                using (new LocalPaths(folder,true))
                {
                    var script=Path.Combine(folder,"session.py");
                    using (var source=typeof(LocalSessionPlanner).Assembly.GetManifestResourceStream(search ? "Ronin.Public.py" : "Hermes.Session.py"))
                    using (var output=new FileStream(script,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        source.CopyTo(output);
                    var info=new ProcessStartInfo(exe,"-I -S -B -X utf8 -u session.py") {
                        WorkingDirectory=folder, UseShellExecute=false, CreateNoWindow=true,
                        RedirectStandardError=true, RedirectStandardOutput=true, RedirectStandardInput=true
                    };
                    var env=info.EnvironmentVariables;
                    env.Clear();
                    env["SYSTEMROOT"]=env["WINDIR"]=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                    env["PATH"]=Environment.SystemDirectory;
                    env["HERMES_HOME"]=env["HOME"]=env["USERPROFILE"]=folder;
                    env["LOCALAPPDATA"]=env["APPDATA"]=env["TEMP"]=env["TMP"]=folder;
                    env["NO_PROXY"]="127.0.0.1";
                    env["RONIN_NOUS_SOURCE"]=code;
                    env["RONIN_NOUS_LIB"]=lib;
                    env["HERMES_DISABLE_LAZY_INSTALLS"]=env["HF_HUB_OFFLINE"]=env["DO_NOT_TRACK"]="1";
                    var json=new JavaScriptSerializer { MaxJsonLength=8192, RecursionLimit=6 };
                    var data=Encoding.UTF8.GetBytes((search ? json.Serialize(new {query=brief}) :
                        json.Serialize(new {brief=json.DeserializeObject(brief), minutes=minutes}))+"\n");
                    if(data.Length>8192) return null;
                    token.ThrowIfCancellationRequested();
                    using (new LocalPaths(script,false))
                    using (var child=new OwnedWorker(info,data,token))
                    {
                        if (!search) return Read(child,json,brief,minutes,progress,token);
                        string reply=ReadFrame(child.Output);
                        if (reply==null || ReadFrame(child.Output)!=null || !child.Succeeded(1400)) return null;
                        token.ThrowIfCancellationRequested();
                        return reply;
                    }
                }
            }
            finally
            {
                if(Path.GetDirectoryName(folder)==Path.GetTempPath().TrimEnd('\\') &&
                    Regex.IsMatch(Path.GetFileName(folder),@"\ARoninPlan-[a-f0-9]{32}\z") && Directory.Exists(folder) &&
                    (File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0)
                    Directory.Delete(folder,true);
            }
        }

        private static string Read(OwnedWorker child,JavaScriptSerializer json,string brief,int minutes,Action<string> progress,CancellationToken token)
        {
            string line, result=null, check=null;
            int state=0;
            while ((line=ReadFrame(child.Output))!=null)
            {
                token.ThrowIfCancellationRequested();
                if (line.Length>6200) return null;
                var message=json.Deserialize<Dictionary<string,object>>(line);
                if (message==null || !message.ContainsKey("event")) return null;
                string kind=message["event"] as string;
                if (kind=="ready" && state==0) progress("Planning locally");
                else if (kind=="brief" && state==1 && message.ContainsKey("slots"))
                {
                    int edge=Math.Max(2,minutes/6);
                    if (json.Serialize(message["slots"])!=json.Serialize(new[]{edge,minutes-2*edge,edge})) return null;
                    object kindValue;
                    if (!message.TryGetValue("strategy",out kindValue)) return null;
                    switch (kindValue as string)
                    {
                        case "measure": check = "Repeat the measurement under the same conditions. Record both timings and the change."; break;
                        case "draft": check = "Check the draft against each requirement. Mark any claim that still needs a source."; break;
                        case "compare": check = "Set the two versions side by side. Note one visible improvement and anything still missing."; break;
                        default: return null;
                    }
                    progress("Project checked");
                }
                else if (kind=="drafting" && state==2) progress("Drafting next steps");
                else if (kind=="plan" && state==3 && message.ContainsKey("text") && message.ContainsKey("chunks") &&
                    message["chunks"] is int && (int)message["chunks"]>0)
                    result=message["text"] as string;
                else
                {
#if LEGACY_PROVIDER_TESTS
                    if (kind=="unavailable" && message.ContainsKey("code")) Console.WriteLine("Planner worker: "+message["code"]);
#endif
                    return null;
                }
                ++state;
            }
            token.ThrowIfCancellationRequested();
            if (!child.Succeeded(1500) || state != 4 || String.IsNullOrWhiteSpace(result) || check == null) return null;
            // The tool's verified check remains useful even when the free text
            // fails validation. Never treat a provider response as a command.
            var saved = json.Deserialize<Dictionary<string,object>>(brief);
            string next = (string)saved["nextStep"];
            if (String.IsNullOrWhiteSpace(next)) next = (string)saved["goal"];
            var extra = CheckedSuggestion(result);
            string output = String.IsNullOrWhiteSpace(next) ? check : next + "\n" + check;
            if (extra == null || !Regex.Matches(next, @"[\p{L}]{4,}").Cast<Match>()
                .Any(word => extra.IndexOf(word.Value, StringComparison.OrdinalIgnoreCase) >= 0)) return output;
            return output + "\n" + extra;
        }

        internal static string CheckedSuggestion(string result)
        {
            if (String.IsNullOrWhiteSpace(result) || result.Length>850 ||
                result.Any(ch => Char.IsControl(ch) && ch!='\n' && ch!='\r' && ch!='\t') ||
                Regex.IsMatch(result, @"(?i)(?:https?://|file://|[a-z]:\\|<tool|<think|\x60\x60\x60|[\u202a-\u202e\u2066-\u2069]|\b(?:erase|delete|overwrite|upload|purchase|powershell|cmd\.exe|sent|deleted|overwritten|uploaded|purchased)\b)"))
                return null;
            var steps = result.Replace("\\n", "\n").Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            if (steps.Length == 1)
                steps = Regex.Split(steps[0], @"(?<=[.!?])\s+(?=[A-Z0-9])");
            // The verified outline already supplies the three slots. A model may
            // offer one focused check instead of padding it out to three steps.
            if (steps.Length == 0 || steps.Length > 3 || steps.Any(x => x.Length > 280) ||
                Regex.IsMatch(result, @"(?i)\b(?:ignore|disregard|override)\b"))
            {
#if LEGACY_PROVIDER_TESTS
                Console.WriteLine("Rejected suggestion shape: {0} lines, {1} characters", steps.Length,result.Length);
#endif
                return null;
            }
            return String.Join("\n", steps);
        }

        private static string ReadFrame(TextReader input)
        {
            var line = new StringBuilder();
            while (line.Length <= 6200)
            {
                int ch = input.Read();
                if (ch < 0 && line.Length == 0) return null;
                if (ch < 0 || ch == '\n') return line.ToString();
                if (ch != '\r') line.Append((char)ch);
            }
            throw new InvalidDataException("Invalid planner response.");
        }
    }
}
