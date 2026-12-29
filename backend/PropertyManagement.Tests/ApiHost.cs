using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PropertyManagement.Repositories.InMemory;

namespace PropertyManagement.Tests;

/// <summary>The real API with in-memory storage, and a clock that tests can move.</summary>
public sealed class ApiHost : WebApplicationFactory<Program>
{
    public const string Password = "a long enough password";

    private static int _lastMobile = 10_000_000;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public TestClock Clock { get; } = new();

    public IConfiguration Configuration => Services.GetRequiredService<IConfiguration>();

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("Auth:SignInAttemptsPerMinute", "100000")
        .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));

    /// <summary>A client that keeps no cookies, so tests can see and send them.</summary>
    public HttpClient CreateApiClient(string? accessToken = null)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        client.DefaultRequestHeaders.Authorization = accessToken is null ? null : new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public Task<HttpClient> SignInAsSuperAdminAsync() => SignInAsAsync(
        Configuration["DevelopmentAccounts:SuperAdmin:Email"]!, Configuration["DevelopmentAccounts:SuperAdmin:Password"]!);

    public Task<HttpClient> SignInAsAdministratorAsync() => SignInAsAsync(
        Configuration["DevelopmentAccounts:Administrator:Email"]!, Configuration["DevelopmentAccounts:Administrator:Password"]!);

    public async Task<HttpClient> SignInAsAsync(string email, string password)
    {
        var response = await PostSignInAsync(email, password);
        response.EnsureSuccessStatusCode();
        return CreateApiClient((await ReadAsync(response)).GetProperty("accessToken").GetString());
    }

    public Task<HttpResponseMessage> PostSignInAsync(string emailOrMobile, string password) =>
        CreateApiClient().PostAsJsonAsync("/api/v1/auth/sign-in", new { emailOrMobile, password }, Cancellation);

    /// <summary>A new organization, with its administrator signed in and past the forced password change.</summary>
    public async Task<TestOrg> AddOrganizationAsync(HttpClient? onboardedBy = null, string type = "Landlord")
    {
        var (email, mobile) = (NewEmail(), NewMobile());
        var response = await (onboardedBy ?? await SignInAsSuperAdminAsync()).PostAsJsonAsync(
            "/api/v1/organizations",
            new
            {
                name = "Org " + email,
                type,
                timeZone = "Africa/Nairobi",
                administratorEmail = email,
                administratorFirstName = "Test",
                administratorLastName = "Administrator",
                administratorMobileNumber = mobile,
                administratorInitialPassword = Password,
            },
            Cancellation);
        response.EnsureSuccessStatusCode();
        var id = (await ReadAsync(response)).GetProperty("id").GetInt32();
        return new TestOrg(id, email, mobile, await SetOwnPasswordAsync(email, Password));
    }

    /// <summary>Adds a user with the named role and signs in as them.</summary>
    public async Task<TestUser> AddUserAsync(HttpClient administrator, string roleName)
    {
        var (email, mobile) = (NewEmail(), NewMobile());
        var response = await administrator.PostAsJsonAsync(
            "/api/v1/users",
            new { email, firstName = "Test", middleName = "Middle", lastName = "User", mobileNumber = mobile, initialPassword = Password, roleIds = new[] { await GetRoleIdAsync(administrator, roleName) } },
            Cancellation);
        response.EnsureSuccessStatusCode();
        var id = (await ReadAsync(response)).GetProperty("user").GetProperty("id").GetGuid();
        return new TestUser(id, email, mobile, await SetOwnPasswordAsync(email, Password));
    }

    /// <summary>Adds someone to the platform team and signs in as them.</summary>
    public async Task<TestUser> AddTeamMemberAsync()
    {
        var (email, mobile) = (NewEmail(), NewMobile());
        var response = await (await SignInAsSuperAdminAsync()).PostAsJsonAsync(
            "/api/v1/platform-team",
            new { firstName = "Team", lastName = "Member", email, mobileNumber = mobile, initialPassword = Password },
            Cancellation);
        response.EnsureSuccessStatusCode();
        return new TestUser((await ReadAsync(response)).GetProperty("id").GetGuid(), email, mobile, await SetOwnPasswordAsync(email, Password));
    }

    /// <summary>The token in the newest message sent to this address or number.</summary>
    public string GetInvitationToken(string sentTo) =>
        Services.GetRequiredService<RecordedMessages>().All.First(message => message.To == sentTo).Text.Split("#token=")[1].Split('\n')[0].Trim();

    public async Task<string> InviteAsync(HttpClient client, string kind, string emailOrMobile, params Guid[] roleIds)
    {
        (await client.PostAsJsonAsync($"/api/v1/{kind}/invitations", new { emailOrMobile, roleIds }, Cancellation)).EnsureSuccessStatusCode();
        return GetInvitationToken(emailOrMobile);
    }

    public Task<HttpResponseMessage> AcceptAsync(object request) =>
        CreateApiClient().PostAsJsonAsync("/api/v1/invitations/accept", request, Cancellation);

    /// <summary>Someone who set up their own account from an emailed invitation, so it is confirmed.</summary>
    public async Task<TestUser> AddInvitedUserAsync(HttpClient administrator, string roleName)
    {
        var (email, mobile) = (NewEmail(), NewMobile());
        var token = await InviteAsync(administrator, "users", email, await GetRoleIdAsync(administrator, roleName));
        (await AcceptAsync(new { token, firstName = "Test", middleName = "Middle", lastName = "User", mobileNumber = mobile, password = Password })).EnsureSuccessStatusCode();
        var client = await SignInAsAsync(email, Password);
        return new TestUser((await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation)).GetProperty("userId").GetGuid(), email, mobile, client);
    }

    public static async Task<Guid> GetRoleIdAsync(HttpClient administrator, string roleName) =>
        (await administrator.GetFromJsonAsync<JsonElement>("/api/v1/roles", Cancellation))
            .EnumerateArray().Single(role => role.GetProperty("name").GetString() == roleName).GetProperty("id").GetGuid();

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);

    public static string NewEmail() => $"{Guid.NewGuid():N}@example.test";

    public static string NewMobile() => $"+2547{Interlocked.Increment(ref _lastMobile)}";

    /// <summary>The password after the forced change.</summary>
    public static string Changed(string password) => password + " changed";

    private async Task<HttpClient> SetOwnPasswordAsync(string email, string initialPassword)
    {
        var client = await SignInAsAsync(email, initialPassword);
        (await client.PostAsJsonAsync(
            "/api/v1/auth/change-password",
            new { currentPassword = initialPassword, newPassword = Changed(initialPassword) },
            Cancellation)).EnsureSuccessStatusCode();
        return client;
    }
}

public sealed record TestOrg(int Id, string AdministratorEmail, string AdministratorMobile, HttpClient Administrator);

public sealed record TestUser(Guid Id, string Email, string Mobile, HttpClient Client);

public sealed class TestClock : TimeProvider
{
    public TimeSpan Offset { get; set; }

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Offset;
}
