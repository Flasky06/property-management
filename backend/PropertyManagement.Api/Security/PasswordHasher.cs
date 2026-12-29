using Microsoft.AspNetCore.Identity;
using PropertyManagement.Services;

namespace PropertyManagement.Security;

/// <summary>Uses ASP.NET Core Identity's salted, deliberately slow hash.</summary>
public sealed class PasswordHasher : IPasswordHasher
{
    private static readonly object NoUser = new();

    private readonly PasswordHasher<object> _hasher = new();
    private readonly string _unusedHash;

    public PasswordHasher() => _unusedHash = _hasher.HashPassword(NoUser, Guid.NewGuid().ToString());

    public string Hash(string password) => _hasher.HashPassword(NoUser, password);

    public bool Verify(string? hash, string password) =>
        _hasher.VerifyHashedPassword(NoUser, hash ?? _unusedHash, password) != PasswordVerificationResult.Failed && hash is not null;
}
