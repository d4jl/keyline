using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace AutoClicker.Core.Persistence;

/// <summary>
/// Protects local Keyline configuration files at rest with Windows DPAPI (CurrentUser scope).
/// Protected files are stored as text with a stable header + base64 ciphertext; legacy plaintext JSON
/// files are still readable and are transparently migrated on load.
/// </summary>
public static class LocalDataProtection
{
    private const string Header = "KEYLINE-DPAPI-V1\n";
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Keyline.LocalConfig.v1");
    private static readonly object Gate = new();

    /// <summary>True when <paramref name="contents"/> is in the DPAPI-protected file format.</summary>
    public static bool IsProtected(string contents) =>
        contents is not null && contents.StartsWith(Header, StringComparison.Ordinal);

    /// <summary>Encrypts plaintext JSON for the current Windows user. Returns plaintext unchanged on non-Windows hosts.</summary>
    public static string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (!OperatingSystem.IsWindows())
        {
            return plaintext;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(plaintext);
            var encrypted = Transform(bytes, protect: true);
            return Header + Convert.ToBase64String(encrypted);
        }
        catch (Win32Exception ex)
        {
            throw new DataStoreException("Windows could not protect the local data file: " + ex.Message, innerException: ex);
        }
    }

    /// <summary>Decrypts a protected file; returns the input unchanged when it is legacy plaintext.</summary>
    public static string Unprotect(string contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        if (!IsProtected(contents))
        {
            return contents;
        }

        var payload = contents.Substring(Header.Length).Trim();
        byte[] encrypted;
        try
        {
            encrypted = Convert.FromBase64String(payload);
        }
        catch (FormatException ex)
        {
            throw new DataStoreException("The local data file is damaged and could not be decrypted.", innerException: ex);
        }

        try
        {
            var plain = Transform(encrypted, protect: false);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new DataStoreException(
                "The local data file could not be decrypted. It may be damaged or belong to a different Windows user.",
                innerException: ex);
        }
    }

    private static byte[] Transform(byte[] input, bool protect)
    {
        lock (Gate)
        {
            var inputBlob = new DataBlob();
            var entropyBlob = new DataBlob();
            var outputBlob = new DataBlob();
            IntPtr inputPtr = IntPtr.Zero;
            GCHandle entropyHandle = default;
            try
            {
                inputPtr = Marshal.AllocHGlobal(Math.Max(1, input.Length));
                Marshal.Copy(input, 0, inputPtr, input.Length);
                inputBlob.cbData = input.Length;
                inputBlob.pbData = inputPtr;

                entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
                entropyBlob.cbData = Entropy.Length;
                entropyBlob.pbData = entropyHandle.AddrOfPinnedObject();

                bool ok;
                if (protect)
                {
                    ok = CryptProtectData(
                        ref inputBlob,
                        null,
                        ref entropyBlob,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        CryptProtectUiForbidden,
                        out outputBlob);
                }
                else
                {
                    ok = CryptUnprotectData(
                        ref inputBlob,
                        IntPtr.Zero,
                        ref entropyBlob,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        CryptProtectUiForbidden,
                        out outputBlob);
                }

                if (!ok)
                {
                    var error = Marshal.GetLastWin32Error();
                    throw new Win32Exception(error, protect
                        ? "Windows could not protect the local data file."
                        : "Windows could not unprotect the local data file.");
                }

                var result = new byte[outputBlob.cbData];
                if (outputBlob.cbData > 0)
                {
                    Marshal.Copy(outputBlob.pbData, result, 0, outputBlob.cbData);
                }

                return result;
            }
            finally
            {
                if (outputBlob.pbData != IntPtr.Zero)
                {
                    LocalFree(outputBlob.pbData);
                }

                if (inputPtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(inputPtr);
                }

                if (entropyHandle.IsAllocated)
                {
                    entropyHandle.Free();
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
