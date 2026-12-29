using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Security;

public static class SecuritySetup
{
    public const string SuperAdminOnly = "super-admin";
    public const string PlatformTeam = "platform-team";
    public const string SignInLimit = "sign-in";

    private const string PermissionClaim = "permission";
    private const string PlatformRoleClaim = "platform_role";

    public static IServiceCollection AddSecurity(this IServiceCollection services, IConfiguration configuration, bool canGenerateKey)
    {
        var key = AccessTokenIssuer.ReadKey(configuration, canGenerateKey);

        services.AddSingleton(key);
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<IAccessTokenIssuer, AccessTokenIssuer>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = AccessTokenIssuer.Name,
                ValidAudience = AccessTokenIssuer.Name,
                IssuerSigningKey = key,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.FromSeconds(30),
            };
            options.Events = new JwtBearerEvents { OnTokenValidated = OpenAccessAsync };
        });

        var authorization = services.AddAuthorizationBuilder()
            // Anything without its own rule needs a sign-in, so a forgotten endpoint is closed, not open.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(SuperAdminOnly, policy => policy.RequireClaim(PlatformRoleClaim, nameof(PlatformRole.SuperAdmin)))
            .AddPolicy(PlatformTeam, policy => policy.RequireClaim(PlatformRoleClaim));
        foreach (var permission in Permissions.All)
        {
            authorization.AddPolicy(permission, policy => policy.RequireClaim(PermissionClaim, permission));
        }

        services.AddRateLimits(
            requestsPerMinute: configuration.GetValue("RequestsPerMinute", 600),
            signInAttemptsPerMinute: configuration.GetValue("Auth:SignInAttemptsPerMinute", 10));
        return services;
    }

    /// <summary>
    /// A request counts for its user, so people in one office do not use up each other's limit. Without a sign-in it counts for the
    /// address.
    /// </summary>
    private static void AddRateLimits(this IServiceCollection services, int requestsPerMinute, int signInAttemptsPerMinute) => services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context => PerMinute(
            context.User.Identity is { IsAuthenticated: true }
                ? context.RequestServices.GetRequiredService<ICurrentUser>().Id.ToString()
                : GetAddress(context),
            requestsPerMinute));
        options.AddPolicy(SignInLimit, context => PerMinute(GetAddress(context), signInAttemptsPerMinute));
        options.OnRejected = (rejected, _) =>
        {
            if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
            {
                rejected.HttpContext.Response.Headers.RetryAfter = Text($"{Math.Ceiling(wait.TotalSeconds)}");
            }

            return ValueTask.CompletedTask;
        };
    });

    private static RateLimitPartition<string> PerMinute(string who, int limit) => RateLimitPartition.GetFixedWindowLimiter(
        who, _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1) });

    private static string GetAddress(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static async Task OpenAccessAsync(TokenValidatedContext context)
    {
        var access = Guid.TryParse(context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sid), out var sessionId)
            ? await context.HttpContext.RequestServices.GetRequiredService<IAccessService>()
                .OpenAsync(sessionId, context.HttpContext.RequestAborted)
            : null;
        if (access is null)
        {
            context.Fail("The session has ended.");
            return;
        }

        var identity = new ClaimsIdentity(context.Scheme.Name);
        identity.AddClaims(access.Permissions.Select(permission => new Claim(PermissionClaim, permission)));
        if (access.PlatformRole is { } platformRole)
        {
            identity.AddClaim(new Claim(PlatformRoleClaim, platformRole.ToString()));
        }

        context.Principal = new ClaimsPrincipal(identity);
    }
}
