using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

// Optional per-user setup. Only the official desktop installer, a local
// catalogue and one fixed model pull are used. No prompts or user files.
public static class LocalAI
{
    const string Model = "qwen3.5:4b";
    const string Publisher = "Ollama Inc.";
    const string Host = "127.0.0.1:11434";
    // Match LocalChatHost's qualified CLI. Update both pins when qualifying an upgrade.
    const string Installer = "https://github.com/ollama/ollama/releases/download/v0.40.26/OllamaSetup.exe";
    const string SetupHash = "C9863BD8ABEBEE1EDC956B10513EE80E553E8A9E23C23B3B2BA342E9D4FFCD66";
    const string Registration = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{44E83376-CE68-45EB-8FC1-393500EB558C}_is1";
    const long GiB = 1L << 30;

    public static int Run(bool checkOnly)
    {
        try
        {
            string endpoint = Environment.GetEnvironmentVariable("OLLAMA_HOST");
            if (!String.IsNullOrWhiteSpace(endpoint) && !LocalHost(endpoint))
                throw new InvalidOperationException("RONIN requires Ollama on 127.0.0.1:11434. Your custom OLLAMA_HOST has been left unchanged.");

            if (!Listening())
            {
                if (checkOnly) { Console.WriteLine("Ollama is not listening locally."); return 2; }
                string cli = InstalledCli();
                if (cli == null)
                {
                    CheckSpace(true);
                    InstallOllama();
                    cli = InstalledCli();
                    if (cli == null) throw new IOException("Ollama setup completed but its application could not be located.");
                }
                // Let the official tray app manage its own server and lifecycle.
                if (!Listening() && !AppRunning())
                {
                    string app = Path.Combine(Path.GetDirectoryName(cli), "ollama app.exe");
                    if (!File.Exists(app))
                        throw new IOException("Start your existing Ollama service, then retry. Your installation was left unchanged.");
                    using (Start(app, "")) { }
                }
                Stopwatch startup = Stopwatch.StartNew();
                while (!Listening())
                {
                    if (startup.Elapsed.TotalSeconds > 45)
                        throw new TimeoutException("Open Ollama from Start, wait for it to finish starting, then retry.");
                    System.Threading.Thread.Sleep(750);
                }
            }

            if (!HasModel())
            {
                if (checkOnly) { Console.WriteLine("Qwen 3.5 4B is missing."); return 2; }
                CheckSpace(false);
                Pull();
                if (!HasModel()) throw new IOException("Qwen was not found in the local model catalogue after download.");
            }
            Console.WriteLine("Verified Ollama and " + Model + " in the local catalogue. No model was loaded.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Local AI setup stopped. " + ex.Message);
            Console.Error.WriteLine("You can retry local AI setup later. Offline commands remain available.");
            return 1;
        }
    }

    static bool LocalHost(string value)
    {
        value = value.Trim().TrimEnd('/');
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) value = value.Substring(7);
        return value == Host || value.Equals("localhost:11434", StringComparison.OrdinalIgnoreCase);
    }

    static bool AppRunning()
    {
        bool running = false;
        foreach (string name in new[] { "ollama app", "ollama" })
            foreach (Process process in Process.GetProcessesByName(name))
                using (process) running = true;
        return running;
    }

    // Never call an arbitrary service using the default port. Check again
    // before each request, including after the installer or model download.
    static bool Listening()
    {
        bool ready = false;
        using (var query = new ManagementObjectSearcher(@"root\StandardCimv2",
            "SELECT LocalAddress, OwningProcess FROM MSFT_NetTCPConnection WHERE State=2 AND LocalPort=11434"))
        {
            query.Options.Timeout = TimeSpan.FromSeconds(5);
            using (var rows = query.Get())
            foreach (ManagementBaseObject row in rows)
            using (row)
            {
                string address = (string)row["LocalAddress"];
                using (Process owner = Process.GetProcessById(Convert.ToInt32(row["OwningProcess"])))
                {
                    string image = owner.MainModule.FileName;
                    if ((address != "127.0.0.1" && address != "::1") ||
                        !Path.GetFileName(image).Equals("ollama.exe", StringComparison.OrdinalIgnoreCase) ||
                        !Trust.Valid(image, Publisher))
                        throw new IOException("Port 11434 is not reserved for a verified loopback-only Ollama service.");
                    if (address == "127.0.0.1") ready = true;
                }
            }
        }
        return ready;
    }

    static string InstalledCli()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Registration))
        {
            if (key != null)
            {
                string folder = key.GetValue("InstallLocation") as string;
                if (LocalPath(folder) && File.Exists(Path.Combine(folder, "ollama.exe")))
                    return Path.Combine(folder, "ollama.exe");
                throw new IOException("Ollama is registered but incomplete. Repair it from ollama.com/download/windows first.");
            }
        }
        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama");
        if (File.Exists(Path.Combine(local, "ollama.exe"))) return Path.Combine(local, "ollama.exe");
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            string path = folder.Trim().Trim('"');
            if (LocalPath(path) && File.Exists(Path.Combine(path, "ollama.exe")))
                throw new IOException("Start your existing portable Ollama service before retrying.");
        }
        if (AppRunning() || Directory.Exists(local))
            throw new IOException("An existing Ollama installation was detected. Open it or repair it before retrying.");
        return null;
    }

    static bool LocalPath(string path)
    {
        return path != null && path.Length >= 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/') &&
            new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Fixed;
    }

    static void CheckSpace(bool install)
    {
        string models = Environment.GetEnvironmentVariable("OLLAMA_MODELS");
        if (String.IsNullOrWhiteSpace(models)) models = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!LocalPath(models))
            throw new IOException("Set OLLAMA_MODELS to a local drive or use Ollama's default folder.");
        string modelDrive = Path.GetPathRoot(models);
        if (new DriveInfo(modelDrive).AvailableFreeSpace < 5 * GiB)
            throw new IOException("Leave at least 5 GiB free on the model drive.");
        if (!install) return;
        string appDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        string tempDrive = Path.GetPathRoot(Path.GetTempPath());
        long needed = 5 + (appDrive.Equals(modelDrive, StringComparison.OrdinalIgnoreCase) ? 5 : 0);
        if (appDrive.Equals(tempDrive, StringComparison.OrdinalIgnoreCase)) needed = Math.Max(needed, 8);
        if (new DriveInfo(appDrive).AvailableFreeSpace < needed * GiB || new DriveInfo(tempDrive).AvailableFreeSpace < 3 * GiB)
            throw new IOException("Free space for Ollama and Qwen before continuing. Allow 12 GiB on a single drive.");
    }

    static Process Start(string image, string arguments)
    {
        // Hold a non-writable, non-replaceable handle from verification through CreateProcess.
        using (var file = File.OpenRead(image))
        {
            if (arguments.Length > 0)
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != SetupHash)
                        throw new IOException("Ollama installer checksum mismatch. Nothing was launched.");
            if (!Trust.Valid(image, Publisher)) throw new IOException("Expected a valid Ollama Inc. signature. Nothing was launched.");
            var info = new ProcessStartInfo(image, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(image) };
            info.EnvironmentVariables["OLLAMA_HOST"] = Host;
            info.EnvironmentVariables["OLLAMA_NO_CLOUD"] = "1";
            info.EnvironmentVariables["OLLAMA_NOPRUNE"] = "1";
            return Process.Start(info);
        }
    }

    static void InstallOllama()
    {
        Console.WriteLine("Downloading the official Ollama installer. This can take several minutes.");
        string temp = Path.Combine(Path.GetTempPath(), "RONIN-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string file = Path.Combine(temp, "OllamaSetup.exe");
        try
        {
            Download(file);
            if (Listening() || InstalledCli() != null) return;
            using (Process setup = Start(file, "/SP- /SILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS"))
            {
                if (!setup.WaitForExit(20 * 60000)) throw new TimeoutException("Ollama setup is still running. Let it finish before retrying.");
                if (setup.ExitCode != 0) throw new IOException("Ollama setup exited with code " + setup.ExitCode + ".");
            }
        }
        finally
        {
            try { File.Delete(file); Directory.Delete(temp); }
            catch (IOException) { Console.WriteLine("Temporary installer is in use. Windows may retain it."); }
            catch (UnauthorizedAccessException) { Console.WriteLine("Windows retained the temporary installer."); }
        }
    }

    static void Download(string file)
    {
        // Prefer the system TLS policy even with the bare Framework compiler.
        if (ServicePointManager.SecurityProtocol != SecurityProtocolType.SystemDefault)
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        Uri url = new Uri(Installer);
        var timer = Stopwatch.StartNew();
        for (int hop = 0; hop < 6; hop++)
        {
            if (!AllowedDownload(url))
                throw new IOException("Unexpected Ollama download destination.");
            var get = (HttpWebRequest)WebRequest.Create(url);
            get.UserAgent = "RONIN-Community-Setup/1.0";
            get.AllowAutoRedirect = false;
            get.Timeout = get.ReadWriteTimeout = 60000;
            using (var response = (HttpWebResponse)get.GetResponse())
            {
                if ((int)response.StatusCode >= 300 && response.Headers["Location"] != null)
                {
                    url = new Uri(url, response.Headers["Location"]);
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > 4 * GiB)
                    throw new IOException("Unexpected Ollama download response.");
                using (var input = response.GetResponseStream())
                using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = new byte[131072];
                    int count;
                    long tick = 0;
                    while ((count = input.Read(bytes, 0, bytes.Length)) > 0)
                    {
                        if (timer.Elapsed.TotalMinutes > 45 || output.Position + count > 4 * GiB)
                            throw new IOException("Ollama download exceeded the time or size limit.");
                        output.Write(bytes, 0, count);
                        if (output.Position >= tick)
                        {
                            Console.WriteLine("Ollama  {0} MiB", output.Position >> 20);
                            tick += 256L << 20;
                        }
                    }
                    if (response.ContentLength >= 0 && output.Length != response.ContentLength)
                        throw new IOException("Ollama installer download was incomplete.");
                }
                return;
            }
        }
        throw new IOException("Too many Ollama download redirects.");
    }

    static bool AllowedDownload(Uri url)
    {
        return url.Scheme == "https" && url.IsDefaultPort && url.UserInfo == "" &&
            (url.AbsoluteUri == Installer || (url.Host == "release-assets.githubusercontent.com" &&
             url.AbsolutePath.StartsWith("/github-production-release-asset/658928958/", StringComparison.Ordinal)));
    }

    static HttpWebResponse LocalRequest(bool pull)
    {
        if (!Listening()) throw new IOException("Ollama stopped before the local check completed.");
        var req = (HttpWebRequest)WebRequest.Create("http://" + Host + (pull ? "/api/pull" : "/api/tags"));
        req.AllowAutoRedirect = false;
        req.Proxy = null;
        req.Timeout = req.ReadWriteTimeout = pull ? 120000 : 10000;
        if (pull)
        {
            req.Method = "POST";
            req.ContentType = "application/json";
            byte[] body = Encoding.UTF8.GetBytes("{\"model\":\"" + Model + "\",\"stream\":true}");
            req.ContentLength = body.Length;
            using (var stream = req.GetRequestStream()) stream.Write(body, 0, body.Length);
        }
        var response = (HttpWebResponse)req.GetResponse();
        if (response.StatusCode == HttpStatusCode.OK) return response;
        response.Dispose();
        throw new IOException("Unexpected local Ollama response.");
    }

    sealed class Entry { public string name {get; set;} public string digest {get; set;} public long size {get; set;} public string remote_host {get;set;} }
    sealed class Catalogue { public Entry[] models {get; set;} }
    sealed class Progress { public string status {get; set;} public string error {get; set;} public long completed {get; set;} public long total {get; set;} }

    static bool HasModel()
    {
        using (var response = LocalRequest(false))
        using (var input = new StreamReader(response.GetResponseStream()))
            return HasModel(input.ReadToEnd());
    }

    static bool HasModel(string json)
    {
        var data = new JavaScriptSerializer().Deserialize<Catalogue>(json);
        if (data == null || data.models == null) throw new IOException("Ollama returned no model catalogue.");
        foreach (Entry model in data.models)
            if (model != null && model.name == Model)
            {
                if (!String.IsNullOrEmpty(model.remote_host) || model.size <= 0 || String.IsNullOrEmpty(model.digest))
                    throw new IOException("The existing Qwen entry is not a local model. It was left unchanged.");
                return true;
            }
        return false;
    }

    static void Pull()
    {
        Console.WriteLine("Downloading Qwen 3.5 4B via local Ollama. Keep this window open.");
        using (var response = LocalRequest(true))
        using (var reader = new StreamReader(response.GetResponseStream()))
            ReadPull(reader);
    }

    static void ReadPull(TextReader reader)
    {
        var timer = Stopwatch.StartNew();
        var parser = new JavaScriptSerializer();
        int last = -10;
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (timer.Elapsed.TotalMinutes > 90) throw new TimeoutException("Qwen download timed out.");
            var update = parser.Deserialize<Progress>(line);
            if (update == null || !String.IsNullOrEmpty(update.error))
                throw new IOException("Ollama could not download Qwen. Check internet access, disk space and Ollama version.");
            if (update.status == "success") return;
            if (update.total > 50 * 1024 * 1024)
            {
                int percent = (int)(100.0 * update.completed / update.total);
                if (percent >= last + 10) { Console.WriteLine("Qwen layer  {0}%", percent); last = percent; }
            }
        }
        throw new IOException("Qwen download ended before Ollama reported success.");
    }
}
