using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace GameApp.Core;

/// <summary>Encrypts data so that only this Windows account can read it (Windows DPAPI).</summary>
public static unsafe class UserSecret
{
    private const int NoPrompts = 1;

    public static byte[] Protect(byte[] data) => Run(data, protect: true);

    /// <exception cref="CryptographicException">The data is damaged, or belongs to another account.</exception>
    public static byte[] Unprotect(byte[] data) => Run(data, protect: false);

    private static byte[] Run(byte[] data, bool protect)
    {
        Blob result;
        int worked;
        fixed (byte* p = data)
        {
            var input = new Blob { Length = data.Length, Data = p };
            worked = protect
                ? CryptProtectData(&input, 0, 0, 0, 0, NoPrompts, &result)
                : CryptUnprotectData(&input, 0, 0, 0, 0, NoPrompts, &result);
        }
        if (worked == 0) throw new CryptographicException("Windows couldn't read or write the protected data.");
        try { return new ReadOnlySpan<byte>(result.Data, result.Length).ToArray(); }
        finally { LocalFree((nint)result.Data); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Length;
        public byte* Data;
    }

    [DllImport("crypt32.dll")]
    private static extern int CryptProtectData(Blob* input, nint name, nint entropy, nint reserved, nint prompt, int flags, Blob* output);
    [DllImport("crypt32.dll")]
    private static extern int CryptUnprotectData(Blob* input, nint name, nint entropy, nint reserved, nint prompt, int flags, Blob* output);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
