using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;

internal static class CommunitySetup
{
    // No component can be selected via a URL, custom command or arbitrary path.
    public static int Main(string[] args)
    {
        if (args.Length < 1 || args.Length > 2 ||
            (args.Length == 2 && args[1] != "--check")) return 64;
        bool check = args.Length == 2;
        try
        {
            Console.WriteLine("RONIN Community | " + (check ? "Checking " : "Setting up ") + args[0]);
            if (ServicePointManager.SecurityProtocol != SecurityProtocolType.SystemDefault)
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            int result;
            switch (args[0])
            {
                case "webview": result = WebRuntime.Run(check); break;
                case "vc": result = VisualCpp(check); break;
                case "chat": result = LocalAI.Run(check); break;
                case "blender": case "freecad": case "node":
                    result = StudioTools.Run(args[0],check);
                    break;
                default: return 64;
            }
            Console.WriteLine(result == 0 ? "Ready." : result == 3010 ?
                "Restart Windows to complete setup." : "Component not ready. Code " + result + ".");
            return result;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("Setup did not finish. " + error.GetBaseException().Message);
            return 1;
        }
    }

    static bool HasVisualCpp()
    {
        foreach (var name in new[] { "msvcp140.dll", "msvcp140_1.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
        {
            string path = Path.Combine(Environment.SystemDirectory, name);
            if (!File.Exists(path)) return false;
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.FileMajorPart < 14 || (info.FileMajorPart == 14 && info.FileMinorPart < 40)) return false;
        }
        return true;
    }

    static bool VisualCppLocation(Uri address)
    {
        return address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort &&
            String.IsNullOrEmpty(address.UserInfo) &&
            (address.Host == "aka.ms" || address.Host == "download.visualstudio.microsoft.com") &&
            address.AbsolutePath.EndsWith("/vc_redist.x64.exe", StringComparison.OrdinalIgnoreCase);
    }

    static int VisualCppResult(int code)
    {
        if (code == 3010) return 3010;
        if (code != 0)
        {
            Console.Error.WriteLine("Microsoft Visual C++ setup returned " + code + ".");
            return 1;
        }
        return HasVisualCpp() ? 0 : 1;
    }

    static int VisualCpp(bool checkOnly)
    {
        if (HasVisualCpp()) return 0;
        if (checkOnly) return 2;
        const string url = "https://aka.ms/vc14/vc_redist.x64.exe";
        const long limit = 64 * 1024 * 1024;
        string dir = Path.Combine(Path.GetTempPath(), "RoninVC-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string installer = Path.Combine(dir,"vc_redist.x64.exe");
        bool running = false;
        try
        {
            Console.WriteLine("Downloading Microsoft's Visual C++ runtime. Windows may request permission.");
            using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect=false }))
            using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4)))
            {
                Uri next = new Uri(url);
                for (int redirects=0; ; redirects++)
                {
                    if (redirects > 5 || !VisualCppLocation(next))
                        throw new InvalidDataException("Unexpected Visual C++ download location.");
                    using (var res = client.GetAsync(next,HttpCompletionOption.ResponseHeadersRead,timeout.Token).GetAwaiter().GetResult())
                    {
                        if ((int)res.StatusCode >= 300 && (int)res.StatusCode < 400 && res.Headers.Location != null)
                        {
                            next = new Uri(next,res.Headers.Location);
                            continue;
                        }
                        res.EnsureSuccessStatusCode();
                        if (res.Content.Headers.ContentLength > limit) throw new InvalidDataException("Too large.");
                        using(var source=res.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                        using(var file = new FileStream(installer, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            var buffer=new byte[81920];
                            int read;
                            while((read=source.ReadAsync(buffer,0,buffer.Length,timeout.Token).GetAwaiter().GetResult())>0)
                            {
                                if (file.Length+read>limit) throw new InvalidDataException("Too large.");
                                file.Write(buffer,0,read);
                            }
                        }
                        break;
                    }
                }
            }
            using (File.Open(installer,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if (!Trust.Valid(installer, "Microsoft Corporation") ||
                    !String.Equals(FileVersionInfo.GetVersionInfo(installer).OriginalFilename,
                        "VC_redist.x64.exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Could not verify the Microsoft Visual C++ x64 installer.");
                using(var proc=Process.Start(new ProcessStartInfo(installer,"/install /norestart") {
                    WorkingDirectory=dir, UseShellExecute=true
                }))
                {
                    if (proc == null) throw new InvalidOperationException("Visual C++ setup did not start.");
                    running = true;
                    if (!proc.WaitForExit(600000))
                        throw new TimeoutException("Visual C++ setup timed out. Check whether it is still running.");
                    running = false;
                    return VisualCppResult(proc.ExitCode);
                }
            }
        }
        finally
        {
            if (!running)
            {
                try { File.Delete(installer); Directory.Delete(dir,false); }
                catch (IOException) {} catch(UnauthorizedAccessException) {}
            }
        }
    }
}
