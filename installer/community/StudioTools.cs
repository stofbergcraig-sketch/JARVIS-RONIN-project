using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

// Optional portable dependencies. Only these three upstream builds are
// recognised by EngineeringWorker and PortableNode. Never run a downloaded tool.
public static class StudioTools
{
    sealed class Package
    {
        public string Folder, Url, Digest, Executable, Publisher, BinaryDigest;
        public long Bytes, FreeSpace;
        public int Members;
    }

    static Package Select(string name)
    {
        switch (name)
        {
            case "freecad": return new Package {
                Folder="FreeCAD_26.3-Windows-x86_64", Members=31331, Bytes=361281290, FreeSpace=3L << 30,
                Url="https://github.com/FreeCAD/FreeCAD/releases/download/26.3/FreeCAD_26.3-Windows-x86_64.7z",
                Digest="097F7BB05E43770583599ED9F079AE3A70649BE23A776FA7C426CB33C3413A5A",
                Executable=@"bin\FreeCAD.exe", Publisher="The FreeCAD project association AISBL",
                BinaryDigest="63D734322B13CB24F96C2E3578F7E5ED9BF619D6CAA92B22A45000AD838B458D"
            };
            case "blender": return new Package {
                Folder="blender-5.3.1-windows-x64", Members=7623, Bytes=425321584, FreeSpace=2L << 30,
                Url="https://download.blender.org/release/Blender5.3/blender-5.3.1-windows-x64.zip",
                Digest="7545C1E6E505297E8BA63D2CD6939DAEBA6C90C91946A8F6B7EF741E334B8005",
                Executable="blender.exe", Publisher="Blender Foundation",
                BinaryDigest="EC3F3C8B219A91DE7BD6AFE48D2E5DD46CE2B4E39D057B9CE6A39BA6A2DF6820"
            };
            case "node": return new Package {
                Folder="node-v24.24.0", Bytes=91081032, FreeSpace=256L << 20,
                Url="https://nodejs.org/dist/v24.24.0/win-x64/node.exe",
                Executable="node.exe", Publisher="OpenJS Foundation",
                Digest="48D1892809AC34D21AED7B21B3FBF6D6A4273B34A6637215E02F2D8FCEFCB38E"
            };
            default: throw new ArgumentException("Unknown portable component.");
        }
    }

    static void Plain(string path)
    {
        for (string p=path; p!=null; p=Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Linked tool paths are unsupported.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    static void Verify(string path, string expected, string publisher=null)
    {
        Plain(path);
        using (var file=File.OpenRead(path))
        using (var sha=SHA256.Create())
        {
            if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=expected)
                throw new InvalidDataException("Unexpected contents of " + Path.GetFileName(path));
            if (publisher!=null && !Trust.Valid(path,publisher))
                throw new InvalidDataException("Could not confirm the signature of " + publisher);
        }
    }

    static void Check(Package item, string folder)
    {
        Verify(Path.Combine(folder,item.Executable),item.BinaryDigest ?? item.Digest,item.Publisher);
        if (item.Folder.StartsWith("FreeCAD",StringComparison.Ordinal))
        {
            Verify(Path.Combine(folder,@"bin\FreeCAD.pyd"),"C6DE1529580F5377149E189999CDDC1283C0DDAE0F84008C53791B6A944F3DF1");
            Verify(Path.Combine(folder,@"bin\FreeCADApp.dll"),"D3AEB38C481292372F1DCF2534A79EF8BBDD7A2D83061448258304D2FE1D5427");
            Verify(Path.Combine(folder,@"bin\python.exe"),"53D23BCD8BF93F6AAF6AAC2590D2D601FB7AB41541D786271FFE022B6D669AE5");
            Verify(Path.Combine(folder,@"lib\Part.pyd"),"9EFE27BEE26D592A501A4B372EEF17A8FDBFB4D40A96A7F929C8026E9A494C09");
        }
    }

    static void Fetch(Package item, string path)
    {
        Console.WriteLine("Downloading {0} ({1} MB).",item.Folder,item.Bytes/1000000);
        using (var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false }))
        using (var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(15)))
        {
            var uri=new Uri(item.Url);
            for (int i=0;i<=5;i++)
            {
                if (uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length!=0)
                    throw new InvalidDataException("Unexpected redirect.");
                using (var response=http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timeout.Token).GetAwaiter().GetResult())
                {
                    if ((int)response.StatusCode>=300 && (int)response.StatusCode<400 && response.Headers.Location!=null)
                    {
                        uri=new Uri(uri,response.Headers.Location);
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    if ((response.Content.Headers.ContentLength ?? item.Bytes)!=item.Bytes)
                        throw new InvalidDataException("Unexpected download size.");
                    using (var stream=response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (var watchdog=timeout.Token.Register(stream.Dispose))
                    using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        byte[] data=new byte[81920];
                        int n;
                        while ((n=stream.ReadAsync(data,0,data.Length,timeout.Token).GetAwaiter().GetResult())>0)
                        {
                            if (file.Length+n>item.Bytes) throw new InvalidDataException("Download exceeded expected size.");
                            file.Write(data,0,n);
                        }
                        if (file.Length!=item.Bytes) throw new InvalidDataException("Incomplete download.");
                    }
                    return;
                }
            }
            throw new InvalidDataException("Too many redirects.");
        }
    }

    // The working directory is passed separately. No shell, user path or
    // archive member is interpolated into the command line.
    static string Tar(string scratch, string options)
    {
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"tar.exe"),options+" \"package.bin\"")
        {
            UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=scratch,
            RedirectStandardOutput=true, RedirectStandardError=true
        };
        using (var process=Process.Start(info))
        {
            var output=process.StandardOutput.ReadToEndAsync();
            var errors=process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(600000))
            {
                process.Kill();
                process.WaitForExit(10000);
                throw new TimeoutException("Portable tool extraction timed out.");
            }
            if (process.ExitCode!=0 || errors.Result.Trim().Length>0)
                throw new IOException("Windows tar could not unpack this tool. Check your Windows version and available disk space.");
            return output.Result;
        }
    }

    static void Extract(Package item,string scratch)
    {
        string archive=Path.Combine(scratch,"package.bin");
        using (File.OpenRead(archive))
        {
            Verify(archive,item.Digest);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reserved=new Regex(@"^(?:con|nul|prn|aux|com[0-9]|lpt[0-9])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            foreach (string member in Tar(scratch,"-tf").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))
            {
                if (!member.StartsWith(item.Folder+"/",StringComparison.Ordinal) || member.Contains("\\") ||
                    !names.Add(member.TrimEnd('/')))
                    throw new InvalidDataException("Invalid tool archive path.");
                foreach (string part in member.TrimEnd('/').Split('/'))
                    if (part.Length==0 || part.TrimEnd('.',' ')!=part || part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                        reserved.IsMatch(part))
                        throw new InvalidDataException("Invalid tool archive name.");
            }
            string[] entries=Tar(scratch,"-tvf").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if (names.Count!=item.Members || entries.Length!=item.Members) throw new InvalidDataException("Archive inventory changed.");
            foreach (string entry in entries)
                if (entry[0]!='-' && entry[0]!='d') throw new InvalidDataException("Tool archive contains links.");
            Console.WriteLine("Unpacking {0} files and folders.",entries.Length);
            Tar(scratch,"-xf");
        }
    }

    public static int Run(string tool,bool checkOnly)
    {
        var item=Select(tool);
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (String.IsNullOrEmpty(local) || !Path.IsPathRooted(local) || local.StartsWith(@"\\"))
            throw new IOException("A local user profile is required.");
        string root=Path.Combine(local,"RONIN","Tools");
        string target=Path.Combine(root,item.Folder);
        Plain(target);
        if (Directory.Exists(target)) { Check(item,target); return 0; }
        if (File.Exists(target)) throw new IOException("An existing file blocks the tool folder.");
        if (checkOnly) return 2;
        if (new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<item.FreeSpace)
            throw new IOException("Insufficient disk space for "+item.Folder+".");
        string scratch=Path.Combine(root,"stage-"+Guid.NewGuid().ToString("N"));
        string folder=Path.Combine(scratch,item.Folder);
        Directory.CreateDirectory(scratch);
        try
        {
            Plain(scratch);
            if (item.Members==0)
            {
                Directory.CreateDirectory(folder);
                Fetch(item,Path.Combine(folder,item.Executable));
            }
            else
            {
                Fetch(item,Path.Combine(scratch,"package.bin"));
                Extract(item,scratch);
            }
            Check(item,folder);
            Plain(target);
            Directory.Move(folder,target);
            return 0;
        }
        finally
        {
            try
            {
                Plain(scratch);
                if (Path.GetDirectoryName(scratch)==root) Directory.Delete(scratch,true);
            }
            catch (IOException) { Console.Error.WriteLine("Could not clear the temporary folder "+scratch); }
            catch (UnauthorizedAccessException) { Console.Error.WriteLine("Could not clear the temporary folder "+scratch); }
        }
    }
}
