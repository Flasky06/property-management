using System.Buffers.Binary;
using System.Security.Cryptography;

namespace PropertyManagement.Entities;

/// <summary>
/// Creates IDs that SQL Server stores in the order they were made. SQL Server compares the last six
/// bytes of a uniqueidentifier first, so the timestamp goes there. Guid.CreateVersion7 puts it at the front.
/// </summary>
public static class EntityId
{
    public static Guid New() => New(DateTimeOffset.UtcNow);

    public static Guid New(DateTimeOffset createdAt)
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);

        Span<byte> milliseconds = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(milliseconds, createdAt.ToUnixTimeMilliseconds());
        milliseconds[2..].CopyTo(bytes[10..]);

        return new Guid(bytes);
    }
}
