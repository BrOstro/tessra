using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Tessra.Api.Security;

/// <summary>Bearer capabilities (share links, deletion links): 256 random bits, stored only as hashes.</summary>
public static class SecretTokens
{
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Unsalted SHA-256 is appropriate for high-entropy random tokens (not for passwords).</summary>
    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Hash(a), Hash(b));
}

/// <summary>The single administrator of a 0.1 installation; resolved at startup.</summary>
public sealed class AdminAccount
{
    public Guid Id { get; set; }
}

public static class TessraClaims
{
    public const string Scope = "scope";
    public const string UploadCreate = "upload:create";
    public const string FilesRead = "files:read";
    public const string FilesWrite = "files:write";
}
