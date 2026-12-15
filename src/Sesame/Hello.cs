using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using Sesame.Core.Vault;
using Windows.Security.Credentials;
using Windows.Security.Credentials.UI;

namespace Sesame;

/// <summary>
/// Windows Hello unlock. A TPM-held key (never readable by any app) signs a fixed random challenge;
/// the signature, hashed, is the key that seals the vault key. No face, fingerprint or PIN → no signature → no key.
/// </summary>
internal static class Hello
{
    private const string Account = "Sesame vault";
    private const int ChallengeSize = 32;
    public static readonly TimeSpan PasswordEvery = TimeSpan.FromDays(7);

    public static string FileIn(string dir) => Path.Combine(dir, "hello.bin");

    public static async Task<bool> IsSupportedAsync()
    {
        try { return await KeyCredentialManager.IsSupportedAsync(); } catch { return false; }
    }

    public static async Task<bool> EnableAsync(Vault vault, string dir)
    {
        var created = await KeyCredentialManager.RequestCreateAsync(Account, KeyCredentialCreationOption.ReplaceExisting);
        if (created.Status != KeyCredentialStatus.Success) return false;
        byte[] challenge = RandomNumberGenerator.GetBytes(ChallengeSize);
        byte[]? kek = await SignAsync(created.Credential, challenge);
        if (kek is null) return false;
        try { File.WriteAllBytes(FileIn(dir), [.. challenge, .. vault.SealVaultKey(kek)]); }
        finally { CryptographicOperations.ZeroMemory(kek); }
        return true;
    }

    /// <summary>Null when the user cancelled or Hello is not usable now.</summary>
    public static async Task<Vault?> UnlockAsync(string vaultPath, string dir)
    {
        byte[] data = File.ReadAllBytes(FileIn(dir));
        var opened = await KeyCredentialManager.OpenAsync(Account);
        if (opened.Status != KeyCredentialStatus.Success) return null;
        byte[]? kek = await SignAsync(opened.Credential, data.AsSpan(0, ChallengeSize).ToArray());
        if (kek is null) return null;
        try { return Vault.OpenWithSealedKey(vaultPath, data.AsSpan(ChallengeSize), kek); }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    public static async Task DisableAsync(string dir)
    {
        File.Delete(FileIn(dir));
        try { await KeyCredentialManager.DeleteAsync(Account); } catch { /* already gone */ }
    }

    /// <summary>Asks for face, fingerprint or PIN over the given window.</summary>
    public static async Task<bool> ConfirmAsync(IntPtr hwnd, string message)
    {
        try
        {
            var r = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(hwnd, message);
            return r == UserConsentVerificationResult.Verified;
        }
        catch { return false; }
    }

    private static async Task<byte[]?> SignAsync(KeyCredential cred, byte[] challenge)
    {
        var signed = await cred.RequestSignAsync(challenge.AsBuffer());
        if (signed.Status != KeyCredentialStatus.Success) return null;
        byte[] sig = signed.Result.ToArray();
        try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, sig, 32, challenge, "sesame/hello/v1"u8.ToArray()); }
        finally { CryptographicOperations.ZeroMemory(sig); }
    }
}
