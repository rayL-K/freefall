using System.Runtime.InteropServices;
using System.Text;
using Freefall.Client.Win32;

namespace Freefall.Client;

/// <summary>
/// Stores API keys securely in Windows Credential Manager (generic credentials).
/// Keys are only read when starting the local brain child process and never written to config files.
/// </summary>
public static class CredentialStore
{
    private static string TargetName(string account) => $"Freefall:{account}";

    public static bool Save(string value, string account)
    {
        if (string.IsNullOrWhiteSpace(account))
        {
            return false;
        }
        var bytes = Encoding.UTF8.GetBytes(value);
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            var cred = new NativeMethods.CREDENTIAL
            {
                Type = NativeMethods.CRED_TYPE_GENERIC,
                TargetName = TargetName(account),
                UserName = account,
                CredentialBlob = ptr,
                CredentialBlobSize = (uint)bytes.Length,
                Persist = NativeMethods.CRED_PERSIST_LOCAL_MACHINE,
            };
            return NativeMethods.CredWriteW(ref cred, 0);
        }
        finally
        {
            if (bytes.Length > 0)
            {
                Array.Clear(bytes, 0, bytes.Length);
            }
            Marshal.FreeHGlobal(ptr);
        }
    }

    public static string? Read(string account)
    {
        if (!NativeMethods.CredReadW(TargetName(account), NativeMethods.CRED_TYPE_GENERIC, 0, out var credPtr))
        {
            return null;
        }
        try
        {
            var cred = Marshal.PtrToStructure<NativeMethods.CREDENTIAL>(credPtr);
            if (cred.CredentialBlob == 0 || cred.CredentialBlobSize == 0)
            {
                return "";
            }
            var bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            try
            {
                return Encoding.UTF8.GetString(bytes);
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
            }
        }
        finally
        {
            NativeMethods.CredFree(credPtr);
        }
    }

    public static bool Has(string account)
    {
        if (!NativeMethods.CredReadW(TargetName(account), NativeMethods.CRED_TYPE_GENERIC, 0, out var credPtr))
        {
            return false;
        }
        NativeMethods.CredFree(credPtr);
        return true;
    }

    public static bool Delete(string account) =>
        NativeMethods.CredDeleteW(TargetName(account), NativeMethods.CRED_TYPE_GENERIC, 0);
}
