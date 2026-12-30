using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

// https://learn.microsoft.com/microsoft-edge/webview2/concepts/distribution
public static class WebRuntime
{
    const string Client = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    const string Bootstrapper = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    const string Help = "Install the Evergreen WebView2 Runtime from https://developer.microsoft.com/microsoft-edge/webview2/ and retry.";

    static Version Installed()
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            // EdgeUpdate registers under WOW6432Node on 64-bit Windows for machine installs.
            var view = hive == RegistryHive.LocalMachine ? RegistryView.Registry32 : RegistryView.Default;
            using (var root = RegistryKey.OpenBaseKey(hive, view))
            using (var key = root.OpenSubKey(Client, false))
            {
                Version version;
                if (key != null && Version.TryParse(key.GetValue("pv") as string, out version) &&
                    version > new Version(0, 0, 0, 0)) return version;
            }
        }
        return null;
    }

    static void Download(Stream file)
    {
        // Preserve OS defaults. Legacy .NET hosts without an app.config
        // otherwise request TLS 1.0 and cannot use the SystemDefault flag.
        if (ServicePointManager.SecurityProtocol != SecurityProtocolType.SystemDefault)
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var url = new Uri(Bootstrapper);
        var elapsed = Stopwatch.StartNew();
        const int limit = 8 * 1024 * 1024;
        for (int i = 0; i < 5; i++)
        {
            if (url.Scheme != "https" || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
                (url.Host != "go.microsoft.com" &&
                 !url.Host.EndsWith(".dl.delivery.mp.microsoft.com", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Unexpected WebView2 download location.");
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.AllowAutoRedirect = false;
            request.Timeout = Math.Max(1, 45000 - (int)elapsed.ElapsedMilliseconds);
            request.ReadWriteTimeout = 10000;
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (elapsed.ElapsedMilliseconds >= 45000) throw new TimeoutException();
                if (response.StatusCode == HttpStatusCode.MovedPermanently ||
                    response.StatusCode == HttpStatusCode.Found || (int)response.StatusCode == 307 ||
                    (int)response.StatusCode == 308)
                {
                    url = new Uri(url, response.Headers["Location"]);
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
                    throw new InvalidDataException("Unexpected WebView2 download response.");
                using (var input = response.GetResponseStream())
                {
                    var buffer = new byte[65536];
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (elapsed.ElapsedMilliseconds >= 45000) throw new TimeoutException();
                        if (file.Length + count > limit) throw new InvalidDataException("WebView2 download too large.");
                        file.Write(buffer, 0, count);
                    }
                }
                if (file.Length == 0 || (response.ContentLength >= 0 && file.Length != response.ContentLength))
                    throw new InvalidDataException("Incomplete WebView2 download.");
                return;
            }
        }
        throw new InvalidDataException("Too many redirects for WebView2.");
    }

    static void Install()
    {
        using (var user = WindowsIdentity.GetCurrent())
            if (new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                throw new InvalidOperationException("Restart RONIN setup without administrator privileges.");

        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Ronin-WebView-" + Guid.NewGuid().ToString("N"));
        string exe = Path.Combine(dir, "MicrosoftEdgeWebview2Setup.exe");
        Directory.CreateDirectory(dir);
        bool created = false;
        try
        {
            using (var output = File.Open(exe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                Download(output);
            }
            using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (!Trust.Valid(exe, "Microsoft Corporation") ||
                    FileVersionInfo.GetVersionInfo(exe).OriginalFilename != "MicrosoftEdgeUpdateSetup.exe")
                    throw new InvalidDataException("WebView2 bootstrapper identity could not be verified.");
                using (var process = Process.Start(new ProcessStartInfo(exe, "/silent /install") {
                    UseShellExecute = false, WorkingDirectory = dir, CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                }))
                {
                    if (process == null || !process.WaitForExit(180000))
                        throw new TimeoutException("WebView2 installation timed out. Check whether Microsoft setup is still running.");
                    if (process.ExitCode != 0)
                        throw new InvalidOperationException("Microsoft WebView2 setup returned " + process.ExitCode + ".");
                }
            }
        }
        finally
        {
            try
            {
                if (created) File.Delete(exe);
                Directory.Delete(dir, false);
            }
            catch (IOException) { Console.Error.WriteLine("Microsoft setup is still using its temporary folder."); }
            catch (UnauthorizedAccessException) { Console.Error.WriteLine("Could not remove the WebView2 setup folder."); }
        }
    }

    // The installer requests consent before calling Run(false).
    public static int Run(bool checkOnly)
    {
        try
        {
            var installed = Installed();
            if (installed == null)
            {
                if (checkOnly)
                {
                    Console.Error.WriteLine("WebView2 Runtime is missing. " + Help);
                    return 2;
                }
                Console.WriteLine("Getting the Microsoft WebView2 Runtime...");
                Install();
                for (int i = 0; i < 20 && (installed = Installed()) == null; i++) Thread.Sleep(500);
                if (installed == null) throw new InvalidOperationException("WebView2 did not register after setup.");
            }
            Console.WriteLine("WebView2 Runtime " + installed + " is registered.");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("WebView2 verification failed. " + e.Message + " " + Help);
            return 1;
        }
    }
}
