using System.Security.Cryptography;
using System.Text;

namespace LeaseCore.Platform.Contracts;

/// <summary>
/// The connection string of a cluster entered in the platform's registry (docs/operations.md, «Реестр кластеров»), sealed
/// with AES-GCM under the key both the platform and LeaseCore have (SHA-256 of <c>Clusters:Key</c>, a secret of 32
/// characters or more; the AppHost generates it): the
/// platform's database keeps only the sealed text, the platform and LeaseCore open it when they connect.
/// </summary>
public static class ClusterSecrets
{
    /// <summary>The key's setting.</summary>
    public const string KeySetting = "Clusters:Key";

    private const string Prefix = "v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>The key of <paramref name="setting"/>, or <see langword="null"/> when it is not set.</summary>
    public static byte[]? KeyOf(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return null;
        }

        return setting.Length >= 32
            ? SHA256.HashData(Encoding.UTF8.GetBytes(setting))
            : throw new InvalidOperationException($"{KeySetting} must be 32 characters or more, it is {setting.Length}.");
    }

    /// <summary>Seals <paramref name="connectionString"/>; every call takes a nonce of its own.</summary>
    public static string Seal(string connectionString, byte[] key)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionString);
        ArgumentNullException.ThrowIfNull(key);
        var plain = Encoding.UTF8.GetBytes(connectionString);
        var sealedBytes = new byte[NonceSize + TagSize + plain.Length];
        var nonce = sealedBytes.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, sealedBytes.AsSpan(NonceSize + TagSize), sealedBytes.AsSpan(NonceSize, TagSize));
        return Prefix + Convert.ToBase64String(sealedBytes);
    }

    /// <summary>The connection string; a text sealed under another key or changed throws.</summary>
    public static string Open(string sealedText, byte[] key)
    {
        ArgumentException.ThrowIfNullOrEmpty(sealedText);
        ArgumentNullException.ThrowIfNull(key);
        if (!sealedText.StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Not a sealed connection string of a cluster.");
        }

        var bytes = Convert.FromBase64String(sealedText[Prefix.Length..]);
        if (bytes.Length < NonceSize + TagSize)
        {
            throw new InvalidOperationException("Not a sealed connection string of a cluster.");
        }

        var plain = new byte[bytes.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(bytes.AsSpan(0, NonceSize), bytes.AsSpan(NonceSize + TagSize), bytes.AsSpan(NonceSize, TagSize), plain);
        return Encoding.UTF8.GetString(plain);
    }
}
