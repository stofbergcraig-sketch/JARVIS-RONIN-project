#if LEGACY_PROVIDER_TESTS
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Hermes.Core;

namespace Hermes.Platform
{
    internal sealed class ProviderCredential
    {
        private const int Generic = 1;
        private const int PersistLocalMachine = 2;
        private const int NotFound = 1168;
        private readonly string target;
        private readonly ProviderMode mode;

        internal ProviderCredential(string dataDirectory, ProviderMode mode)
        {
            if (!ProviderCatalog.IsCloud(mode))
                throw new ArgumentOutOfRangeException("mode");
            this.mode = mode;
            string kind = mode == ProviderMode.OpenRouterFree ? "OpenRouter.Free" :
                mode == ProviderMode.OpenAi ? "OpenAI" : "Gemini";
            var canonical = Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
            using (var hash = SHA256.Create())
                target = "Hermes." + kind + "/" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(canonical))).Replace("-", "");
        }

        internal string Read()
        {
            IntPtr buffer;
            if (!CredRead(target, Generic, 0, out buffer))
            {
                var error = Marshal.GetLastWin32Error();
                if (error == NotFound)
                    return null;
                throw new Win32Exception(error);
            }
            try
            {
                var credential = (Credential)Marshal.PtrToStructure(buffer, typeof(Credential));
                if (credential.Size <= 0 || credential.Size > 1024 || credential.Size % 2 != 0 || credential.Blob == IntPtr.Zero)
                    return null;
                var value = Marshal.PtrToStringUni(credential.Blob, credential.Size / 2);
                return ProviderCatalog.IsKey(mode, value) ? value : null;
            }
            finally
            {
                CredFree(buffer);
            }
        }

        internal void Save(string key)
        {
            key = key == null ? null : key.Trim();
            if (!ProviderCatalog.IsKey(mode, key))
                throw new ArgumentException("Enter a valid key for " + ProviderCatalog.Name(mode) + ".");
            IntPtr blob = Marshal.StringToCoTaskMemUni(key);
            try
            {
                var credential = new Credential
                {
                    Type = Generic,
                    Target = target,
                    Size = key.Length * sizeof(char),
                    Blob = blob,
                    Persist = PersistLocalMachine,
                    UserName = "HERMES"
                };
                if (!CredWrite(ref credential, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                Marshal.ZeroFreeCoTaskMemUnicode(blob);
            }
        }

        internal void Delete()
        {
            if (!CredDelete(target, Generic, 0))
            {
                var error = Marshal.GetLastWin32Error();
                if (error != NotFound)
                    throw new Win32Exception(error);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Credential
        {
            internal int Flags;
            internal int Type;
            internal string Target;
            internal string Comment;
            internal System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            internal int Size;
            internal IntPtr Blob;
            internal int Persist;
            internal int AttributeCount;
            internal IntPtr Attributes;
            internal string Alias;
            internal string UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredRead(string name, int type, int flags, out IntPtr buffer);

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredWrite(ref Credential credential, int flags);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredDelete(string name, int type, int flags);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern void CredFree(IntPtr buffer);
    }
}

#endif
