using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace PropertyManagement.Services;

/// <summary>
/// A token that is given out once and stored only as a hash. It is "record ID.secret", so the record can be
/// found without searching by the secret.
/// </summary>
internal static class SecretToken
{
    public static (string Token, string Hash) Create(Guid recordId)
    {
        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return ($"{Base64Url.EncodeToString(recordId.ToByteArray())}.{secret}", HashOf(secret));
    }

    public static (Guid RecordId, string Hash)? Read(string? token)
    {
        if (token?.Split('.') is not [var id, var secret])
        {
            return null;
        }

        Span<byte> bytes = stackalloc byte[16];
        return Base64Url.DecodeFromChars(id, bytes, out _, out var written) == OperationStatus.Done && written == bytes.Length
            ? (new Guid(bytes), HashOf(secret))
            : null;
    }

    public static bool Matches(string hash, string? storedHash) =>
        storedHash is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(hash), Encoding.UTF8.GetBytes(storedHash));

    private static string HashOf(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
