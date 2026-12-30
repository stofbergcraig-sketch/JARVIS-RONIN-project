using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Hermes.Platform
{
    internal sealed partial class LocalPaths : IDisposable
    {
        private readonly List<SafeFileHandle> pins = new List<SafeFileHandle>();
        internal readonly string Pathname;

        internal LocalPaths(string target, bool directory)
        {
            if (target == null || target.Length < 4 || target[1] != ':' || target[2] != '\\' || target.IndexOf(':', 2) >= 0)
                throw new ArgumentException("Choose a local fixed-drive path.");
            Pathname = Path.GetFullPath(target).TrimEnd('\\');
            string root = Path.GetPathRoot(Pathname);
            if (root == null || root.Length != 3 || Pathname.Length <= root.Length || new DriveInfo(root).DriveType != DriveType.Fixed)
                throw new ArgumentException("Choose a specific path below a local fixed drive.");
            try
            {
                string current = root;
                string[] parts = Pathname.Substring(root.Length).Split('\\');
                for (int index = 0; index < parts.Length; index++)
                {
                    current = Path.Combine(current, parts[index]);
                    pins.Add(Pin(current, directory || index < parts.Length - 1));
                }
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            for (int index = pins.Count - 1; index >= 0; index--)
                pins[index].Dispose();
        }

        internal static SafeFileHandle Pin(string path, bool directory)
        {
            return OpenAttributes(path, directory, 1);
        }

        private static SafeFileHandle OpenAttributes(string path, bool directory, uint sharing)
        {
            const uint readAttributes = 0x80, openExisting = 3;
            const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
            var handle = CreateFile(path, readAttributes, sharing, IntPtr.Zero, openExisting,
                backupSemantics | openReparsePoint, IntPtr.Zero);
            try
            {
                FileAttributeTag attributes;
                if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, 9, out attributes, 8))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if ((attributes.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    ((attributes.Attributes & FileAttributes.Directory) != 0) != directory)
                    throw new IOException("Path is a link or has the wrong type.");
                return handle;
            }
            catch { handle.Dispose(); throw; }
        }

        // Observe only the file explicitly picked. Its open attribute handle allows
        // the browser to write and rename, and prevents reuse of the original file ID.
        internal static LocalPaths WaitForDownload(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var suffix = Path.GetExtension(path);
            if (!String.Equals(suffix, ".crdownload", StringComparison.OrdinalIgnoreCase) &&
                !String.Equals(suffix, ".part", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose an active .crdownload or .part file.");
            string final = path.Substring(0,path.Length - suffix.Length);
            if (String.IsNullOrWhiteSpace(Path.GetFileName(final)) ||
                path.IndexOf(':',2) >= 0 || Path.GetFileName(final).TrimEnd(' ','.') != Path.GetFileName(final))
                throw new InvalidDataException("Choose a download with a known final filename.");
            using (var folder = new LocalPaths(Path.GetDirectoryName(path),true))
            using (var origin = OpenAttributes(path,false,7))
            {
                var id = Identity(origin);
                if (File.Exists(final)) throw new InvalidDataException("That destination already exists. Attach the completed file yourself.");
                while (!token.WaitHandle.WaitOne(300))
                {
                    if (File.Exists(path)) continue;
                    if (!File.Exists(final)) throw new InvalidDataException("Download removed or renamed. Choose the finished file.");
                    LocalPaths ready;
                    try { ready = new LocalPaths(final,false); }
                    catch (Win32Exception error)
                    {
                        if (error.NativeErrorCode == 32) continue;
                        throw;
                    }
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        if (!id.Equals(Identity(ready.pins[ready.pins.Count-1])))
                            throw new InvalidDataException("A different file appeared. Nothing was attached.");
                        return ready;
                    }
                    catch { ready.Dispose(); throw; }
                }
                throw new OperationCanceledException(token);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdentity { public ulong Volume, Low, High; }

        private static FileIdentity Identity(SafeFileHandle handle)
        {
            FileIdentity id;
            if (!ReadIdentity(handle,18,out id,24) || (id.Low == 0 && id.High == 0))
                throw new IOException("File identity unavailable.");
            return id;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ReadIdentity(SafeFileHandle handle, int info, out FileIdentity identity, uint size);

        internal static string Find(string root, string query, CancellationToken cancellation)
        {
            using (var path = new LocalPaths(root, true))
            {
                var results = new List<string>();
                int visited = 0;
                int skipped = 0;
                Walk(path.Pathname, "", query, 0, results, ref visited, ref skipped, cancellation);
                string summary = results.Count == 0 ? "No matching filenames." : string.Join(Environment.NewLine, results);
                if (visited >= 4000 || results.Count >= 12 || skipped > 0)
                    summary += Environment.NewLine + "Search was limited by result, depth or access bounds.";
                return summary;
            }
        }

        private static void Walk(string directory, string relative, string query, int depth, List<string> results,
            ref int visited, ref int skipped, CancellationToken cancellation, SearchPage page=null)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                cancellation.ThrowIfCancellationRequested();
                if (visited >= 4000 || results.Count >= (page==null ? 12 : page.Limit))
                    return;
                visited++;
                try
                {
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped++;
                        continue;
                    }
                    string name = Path.GetFileName(entry);
                    string subpath = Path.Combine(relative, name);
                    bool folder = (attributes & FileAttributes.Directory) != 0;
                    if (folder && depth >= 8)
                    {
                        skipped++;
                        continue;
                    }
                    if (page!=null)
                    {
                        if(!page.Accept(name,attributes,folder))continue;
                    }
                    else if (!folder && name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    using (var handle=Pin(entry, folder))
                    {
                        if (folder)
                            Walk(entry, subpath, query, depth + 1, results, ref visited, ref skipped, cancellation, page);
                        else
                        {
                            if(page!=null)page.Items.Add(new LocalDocument(entry,subpath,handle,page.Source));
                            results.Add(subpath);
                        }
                    }
                }
                catch (IOException) { skipped++; }
                catch (UnauthorizedAccessException) { skipped++; }
                catch (Win32Exception) { skipped++; }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileAttributeTag { internal FileAttributes Attributes; internal uint Tag; }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint sharing, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int info, out FileAttributeTag attributes, uint size);
    }
}
