using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

// Windows Authenticode policy. The caller must keep the file open read-only
// with FileShare.Read across verification and process creation.
public static class Trust
{
    public static bool Valid(string file, string publisher)
    {
        if (String.IsNullOrWhiteSpace(publisher) || !File.Exists(file)) return false;
        try
        {
            using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var request = new FileRequest {
                    Size = Marshal.SizeOf(typeof(FileRequest)),
                    Handle = stream.SafeFileHandle.DangerousGetHandle(),
                    Path = Marshal.StringToCoTaskMemUni(stream.Name)
                };
                var data = new TrustRequest {
                    Size = Marshal.SizeOf(typeof(TrustRequest)),
                    UI = 2,           // WTD_UI_NONE
                    Choice = 1,       // WTD_CHOICE_FILE
                    Action = 1,       // WTD_STATEACTION_VERIFY
                    Flags = 0x80      // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
                };
                var policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
                try
                {
                    data.File = Marshal.AllocCoTaskMem(request.Size);
                    Marshal.StructureToPtr(request, data.File, false);
                    try
                    {
                        if (WinVerifyTrust(new IntPtr(-1), ref policy, ref data) != 0 ||
                            data.State == IntPtr.Zero) return false;
                        // Read the signer from the verified chain, never a separate
                        // arbitrary embedded signature or a timestamp countersigner.
                        IntPtr provider = WTHelperProvDataFromStateData(data.State);
                        if (provider == IntPtr.Zero) return false;
                        IntPtr signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
                        if (signer == IntPtr.Zero) return false;
                        IntPtr leaf = WTHelperGetProvCertFromChain(signer, 0);
                        // CRYPT_PROVIDER_CERT starts with cbStruct and an aligned pCert.
                        if (leaf == IntPtr.Zero || Marshal.ReadInt32(leaf) < 2 * IntPtr.Size) return false;
                        using (var certificate = new X509Certificate2(Marshal.ReadIntPtr(leaf, IntPtr.Size)))
                            return String.Equals(certificate.GetNameInfo(X509NameType.SimpleName, false),
                                publisher, StringComparison.Ordinal);
                    }
                    finally
                    {
                        data.Action = 2; // WTD_STATEACTION_CLOSE
                        WinVerifyTrust(new IntPtr(-1), ref policy, ref data);
                    }
                }
                finally
                {
                    Marshal.FreeCoTaskMem(data.File);
                    Marshal.FreeCoTaskMem(request.Path);
                }
            }
        }
        catch (Exception) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileRequest
    {
        internal int Size;
        internal IntPtr Path, Handle, Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustRequest
    {
        internal int Size;
        internal IntPtr Policy, Sip;
        internal int UI, Revocation, Choice;
        internal IntPtr File;
        internal int Action;
        internal IntPtr State, Url;
        internal int Flags, Context;
        internal IntPtr Signature;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid policy, ref TrustRequest data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, int index,
        [MarshalAs(UnmanagedType.Bool)] bool countersigner, int counterIndex);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, int index);
}
