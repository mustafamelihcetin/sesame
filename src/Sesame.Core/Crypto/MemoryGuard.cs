using System.Runtime.InteropServices;

namespace Sesame.Core.Crypto;

/// <summary>
/// Keeps a key encrypted while it sits in memory (Windows CryptProtectMemory, same-process).
/// A memory dump or another program reading Sesame's memory finds only ciphertext;
/// the plain key exists for microseconds, in a pinned copy that is wiped right after use.
/// </summary>
internal static class MemoryGuard
{
    private const uint SameProcess = 0;
    public const int BlockSize = 16;

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptProtectMemory(byte[] data, uint size, uint flags);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectMemory(byte[] data, uint size, uint flags);

    public static void Protect(byte[] data)
    {
        if (data.Length % BlockSize != 0) throw new ArgumentException("Size must be a multiple of 16.");
        if (!CryptProtectMemory(data, (uint)data.Length, SameProcess)) throw new System.ComponentModel.Win32Exception();
    }

    /// <summary>A pinned plain copy of a protected buffer. Wipe it with ZeroMemory when done.</summary>
    public static byte[] Open(byte[] guarded)
    {
        byte[] copy = GC.AllocateUninitializedArray<byte>(guarded.Length, pinned: true);
        guarded.CopyTo(copy, 0);
        if (!CryptUnprotectMemory(copy, (uint)copy.Length, SameProcess)) throw new System.ComponentModel.Win32Exception();
        return copy;
    }
}
