using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace PropertyManagement.Tests;

/// <summary>Limits on how fast anyone can send requests, and encrypted connections only.</summary>
public sealed class SecurityStandardTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Too_many_requests_are_refused_for_that_user_only_and_say_when_to_try_again()
    {
        await using var host = new ApiHost();
        await using var limited = host.WithWebHostBuilder(builder => builder.UseSetting("RequestsPerMinute", "5"));
        var (busy, other) = (await SignInAsync("Administrator"), await SignInAsync("SuperAdmin"));

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
        {
            answers.Add((await busy.GetAsync("/api/v1/auth/me", Cancellation)).StatusCode);
        }

        var refused = await busy.GetAsync("/api/v1/auth/me", Cancellation);
        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.OK, 5), HttpStatusCode.TooManyRequests], answers);
        Assert.Equal("too_many_requests", (await ApiTests.ReadProblemAsync(refused, HttpStatusCode.TooManyRequests)).GetProperty("code").GetString());
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/v1/auth/me", Cancellation)).StatusCode);

        async Task<HttpClient> SignInAsync(string account)
        {
            var client = limited.CreateClient();
            var response = await client.PostAsJsonAsync(
                "/api/v1/auth/sign-in",
                new { emailOrMobile = host.Configuration[$"DevelopmentAccounts:{account}:Email"], password = host.Configuration[$"DevelopmentAccounts:{account}:Password"] },
                Cancellation);
            client.DefaultRequestHeaders.Authorization = new("Bearer", (await ApiHost.ReadAsync(response)).GetProperty("accessToken").GetString());
            return client;
        }
    }

    [Fact]
    public async Task Outside_development_only_encrypted_connections_are_used()
    {
        await using var host = new ApiHost();
        await using var live = host.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("https_port", "443")
            .UseSetting("UseInMemoryStorage", "true")
            .UseSetting("WebAppUrl", "https://app.test")
            .ConfigureAppConfiguration(settings => settings.AddJsonFile("appsettings.Development.json")));

        var plain = await live.CreateClient(new() { BaseAddress = new Uri("http://api.test"), AllowAutoRedirect = false }).GetAsync("/health", Cancellation);
        var encrypted = await live.CreateClient(new() { BaseAddress = new Uri("https://api.test") }).GetAsync("/health", Cancellation);

        Assert.Equal((HttpStatusCode.TemporaryRedirect, "https://api.test/health"), (plain.StatusCode, plain.Headers.Location?.ToString()));
        Assert.True(encrypted.Headers.Contains("Strict-Transport-Security"));
    }
}
