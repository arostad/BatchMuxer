using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace BatchMuxer.Core;

/// <summary>
/// Authenticode signer checks for the update helper. WinVerifyTrust is the trust gate; the signer name is then
/// read from the signature embedded in the PE file.
/// </summary>
public static class AuthenticodeSignature
{
    public enum Kind { Unsigned, AndrewRostad, Other }

    public const string ExpectedSigner = "Andrew Rostad";

    /// <summary>True when WinVerifyTrust accepts the file's Authenticode signature.</summary>
    public static bool IsTrusted(string path) => WinVerifyTrustOk(path);

    public static Kind Classify(string path)
    {
        var trustOk = WinVerifyTrustOk(path);
        var embedded = TryReadEmbeddedSigner(path, out var signer);
        return Classify(trustOk, embedded, signer);
    }

    /// <summary>Parsing seam: combines the WinVerifyTrust result with the embedded signer name, if any.</summary>
    public static Kind Classify(bool trustOk, bool embeddedSignaturePresent, string? signerSimpleName)
    {
        if (!trustOk)
        {
            // A signed file that fails trust (tampered, untrusted chain) is not "unsigned".
            return embeddedSignaturePresent ? Kind.Other : Kind.Unsigned;
        }

        return string.Equals(signerSimpleName, ExpectedSigner, StringComparison.Ordinal) ? Kind.AndrewRostad : Kind.Other;
    }

    /// <summary>Reads the signer subject from the Authenticode signature embedded in an exe or dll.</summary>
    public static bool TryReadEmbeddedSigner(string path, out string? signerSimpleName)
    {
        signerSimpleName = null;
        try
        {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile is the API that reads a PE's embedded Authenticode signer; X509CertificateLoader only reads certificate files.
            var signer = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            using var cert = new X509Certificate2(signer);
            signerSimpleName = cert.GetNameInfo(X509NameType.SimpleName, false);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool WinVerifyTrustOk(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = path,
        };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        var pData = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0,
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                dwProvFlags = 0,
            };
            pData = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            Marshal.StructureToPtr(data, pData, false);
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var result = WinVerifyTrust(IntPtr.Zero, ref action, pData);
            data = Marshal.PtrToStructure<WINTRUST_DATA>(pData);
            data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            Marshal.StructureToPtr(data, pData, false);
            WinVerifyTrust(IntPtr.Zero, ref action, pData);
            return result == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(pFile);
            if (pData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pData);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, IntPtr data);
}
