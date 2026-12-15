using System.Security.Cryptography;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Stores per-account OTP secrets in Windows Credential Manager.
/// No OTP secret is written to the Enhancer settings file or XIVLauncher's files.
/// </summary>
public sealed class OtpSecretStore
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
#if BETA_BUILD
    private const string TargetPrefix = "SIFShifts.FFXIVLauncherEnhancer.Beta.OTP.";
#else
    private const string TargetPrefix = "SIFShifts.FFXIVLauncherEnhancer.OTP.";
#endif

    public bool HasSecret(string accountId)
    {
        var target = GetTarget(accountId);
        var found = CredRead(target, CredTypeGeneric, 0, out var credential);
        if (!found)
            return false;

        CredFree(credential);
        return true;
    }

    public void SaveSecret(string accountId, string secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
            throw new ArgumentException("The OTP secret cannot be empty.", nameof(secret));

        var normalized = secret.Trim().Replace(" ", string.Empty).ToUpperInvariant();
        if (!normalized.All(c => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".Contains(c)))
            throw new ArgumentException("The OTP secret must contain valid Base32 characters.", nameof(secret));

        var bytes = System.Text.Encoding.UTF8.GetBytes(normalized);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new NativeCredential
            {
                Type = CredTypeGeneric,
                TargetName = GetTarget(accountId),
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = "FFXIV Launcher Enhancer"
            };

            if (!CredWrite(ref credential, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to save the OTP secret to Windows Credential Manager.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Marshal.FreeHGlobal(blob);
        }
    }

    public string? ReadSecret(string accountId)
    {
        if (!CredRead(GetTarget(accountId), CredTypeGeneric, 0, out var credentialPointer))
            return null;

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0)
                return null;

            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            try
            {
                return System.Text.Encoding.UTF8.GetString(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        finally
        {
            CredFree(credentialPointer);
        }
    }

    public void DeleteSecret(string accountId)
    {
        if (!CredDelete(GetTarget(accountId), CredTypeGeneric, 0))
        {
            var error = Marshal.GetLastWin32Error();
            // ERROR_NOT_FOUND: secret was already absent.
            if (error != 1168)
                throw new Win32Exception(error, "Unable to delete the OTP secret.");
        }
    }

    private static string GetTarget(string accountId)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(accountId));
        return TargetPrefix + Convert.ToHexString(hash);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string? TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("Advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("Advapi32.dll", SetLastError = false)]
    private static extern void CredFree(IntPtr buffer);
}
