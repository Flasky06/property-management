using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Security;

/// <summary>
/// Signs access tokens. A token only says which session it belongs to. What that session may do is looked
/// up on every request, so a token never carries out-of-date permissions.
/// </summary>
public sealed class AccessTokenIssuer(SymmetricSecurityKey key, TimeProvider clock) : IAccessTokenIssuer
{
    public const string Name = "property-management";

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public AccessToken Issue(UserSession session)
    {
        var now = clock.GetUtcNow();
        var expiresAt = now + Lifetime;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Name,
            Audience = Name,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sid, session.Id.ToString())]),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });
        return new AccessToken(token, expiresAt);
    }

    /// <summary>Reads Auth:SigningKey (base64, 32 bytes or more). Without a database a new key is made at each start.</summary>
    public static SymmetricSecurityKey ReadKey(IConfiguration configuration, bool canGenerate)
    {
        var setting = configuration["Auth:SigningKey"];
        if (string.IsNullOrEmpty(setting))
        {
            return canGenerate
                ? new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32))
                : throw new InvalidOperationException("Set Auth:SigningKey to a base64 value of at least 32 random bytes.");
        }

        var bytes = Convert.FromBase64String(setting);
        return bytes.Length >= 32
            ? new SymmetricSecurityKey(bytes)
            : throw new InvalidOperationException("Auth:SigningKey must be at least 32 bytes.");
    }
}
