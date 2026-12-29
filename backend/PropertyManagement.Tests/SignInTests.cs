using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace PropertyManagement.Tests;

public sealed class SignInTests(ApiHost host) : IClassFixture<ApiHost>, IDisposable
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => host.Clock.Offset = TimeSpan.Zero;

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_get_the_same_answer()
    {
        var organization = await host.AddOrganizationAsync();

        var wrongPassword = await ProblemAsync(await host.PostSignInAsync(organization.AdministratorEmail, "wrong"), HttpStatusCode.Unauthorized);
        var unknownEmail = await ProblemAsync(await host.PostSignInAsync(ApiHost.NewEmail(), "wrong"), HttpStatusCode.Unauthorized);

        Assert.Equal(wrongPassword, unknownEmail);
    }

    [Fact]
    public async Task Signing_in_works_with_the_email_or_the_mobile_number()
    {
        var organization = await host.AddOrganizationAsync();
        var password = ApiHost.Changed(ApiHost.Password);
        var local = "0" + organization.AdministratorMobile["+254".Length..];

        foreach (var typed in new[] { organization.AdministratorEmail.ToUpperInvariant(), organization.AdministratorMobile, local, local.Insert(4, " ") })
        {
            var response = await host.PostSignInAsync(typed, password);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var profile = (await ApiHost.ReadAsync(response)).GetProperty("profile");
            Assert.Equal(organization.AdministratorEmail, profile.GetProperty("email").GetString());
            Assert.Equal("Test Administrator", profile.GetProperty("fullName").GetString());
        }

        var wrong = await ProblemAsync(await host.PostSignInAsync(local, "wrong"), HttpStatusCode.Unauthorized);
        Assert.Equal(wrong, await ProblemAsync(await host.PostSignInAsync(ApiHost.NewMobile(), "wrong"), HttpStatusCode.Unauthorized));
        Assert.Equal(wrong, await ProblemAsync(await host.PostSignInAsync("", ""), HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task The_access_token_holds_no_personal_details()
    {
        var token = (await ApiHost.ReadAsync(await SignInAsync())).GetProperty("accessToken").GetString()!;

        var claims = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Base64Url.DecodeFromChars(token.Split('.')[1]))!;

        Assert.Equal(["aud", "exp", "iat", "iss", "nbf", "sid"], claims.Keys.Order());
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_for_fifteen_minutes()
    {
        var organization = await host.AddOrganizationAsync();
        var email = organization.AdministratorEmail;
        var password = ApiHost.Changed(ApiHost.Password);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            // Switching between email and mobile number does not give extra attempts.
            await host.PostSignInAsync(attempt % 2 == 0 ? email : organization.AdministratorMobile, "wrong");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.PostSignInAsync(email, password)).StatusCode);
        host.Clock.Offset = TimeSpan.FromMinutes(14);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.PostSignInAsync(email, password)).StatusCode);
        host.Clock.Offset = TimeSpan.FromMinutes(16);
        Assert.Equal(HttpStatusCode.OK, (await host.PostSignInAsync(email.ToUpperInvariant(), password)).StatusCode);
    }

    [Fact]
    public async Task The_refresh_token_is_only_in_a_protected_cookie()
    {
        var response = await SignInAsync();

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.All(["httponly", "secure", "samesite=strict", "path=/api/v1/auth"], flag => Assert.Contains(flag, cookie));
        Assert.DoesNotContain(CookieValue(response).Split('.')[1], await response.Content.ReadAsStringAsync(Cancellation));
    }

    [Fact]
    public async Task A_refresh_token_works_once_and_reusing_it_later_ends_the_session()
    {
        var first = CookieValue(await SignInAsync());
        var second = CookieValue(await RefreshAsync(first));

        host.Clock.Offset = TimeSpan.FromSeconds(31);
        await ProblemAsync(await RefreshAsync(first), HttpStatusCode.Unauthorized);
        await ProblemAsync(await RefreshAsync(second), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Two_tabs_refreshing_together_do_not_sign_the_user_out()
    {
        var first = CookieValue(await SignInAsync());
        var second = CookieValue(await RefreshAsync(first));

        await ProblemAsync(await RefreshAsync(first), HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(second)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("00000000000000000000000000000001.ABC")]
    public async Task A_made_up_refresh_token_is_refused(string token)
    {
        await ProblemAsync(await RefreshAsync(token), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Signing_out_stops_the_access_token_at_once()
    {
        var response = await SignInAsync();
        var client = host.CreateApiClient((await ApiHost.ReadAsync(response)).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me", Cancellation)).StatusCode);

        await SendWithCookieAsync("/api/v1/auth/sign-out", CookieValue(response));

        await ProblemAsync(await client.GetAsync("/api/v1/auth/me", Cancellation), HttpStatusCode.Unauthorized);
        await ProblemAsync(await RefreshAsync(CookieValue(response)), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_expired_or_altered_access_token_is_refused()
    {
        host.Clock.Offset = TimeSpan.FromMinutes(-16);
        var expired = await host.SignInAsAdministratorAsync();
        host.Clock.Offset = TimeSpan.Zero;
        await ProblemAsync(await expired.GetAsync("/api/v1/auth/me", Cancellation), HttpStatusCode.Unauthorized);

        var parts = (await ApiHost.ReadAsync(await SignInAsync())).GetProperty("accessToken").GetString()!.Split('.');
        var unsignedHeader = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT"}""")).TrimEnd('=');
        foreach (var token in new[] { $"{parts[0]}.{parts[1]}.{new string('A', parts[2].Length)}", $"{unsignedHeader}.{parts[1]}." })
        {
            await ProblemAsync(await host.CreateApiClient(token).GetAsync("/api/v1/auth/me", Cancellation), HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task A_temporary_password_must_be_changed_before_anything_else()
    {
        var organization = await host.AddOrganizationAsync();
        var email = ApiHost.NewEmail();
        await organization.Administrator.PostAsJsonAsync(
            "/api/v1/users",
            new { email, firstName = "Test", lastName = "User", mobileNumber = ApiHost.NewMobile(), initialPassword = ApiHost.Password, roleIds = new[] { await ApiHost.GetRoleIdAsync(organization.Administrator, "Administrator") } },
            Cancellation);

        var client = await host.SignInAsAsync(email, ApiHost.Password);
        await ProblemAsync(await client.GetAsync("/api/v1/properties", Cancellation), HttpStatusCode.Forbidden);

        var otherDevice = await host.SignInAsAsync(email, ApiHost.Password);
        await client.PostAsJsonAsync(
            "/api/v1/auth/change-password", new { currentPassword = ApiHost.Password, newPassword = "another long password" }, Cancellation);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/properties", Cancellation)).StatusCode);
        await ProblemAsync(await otherDevice.GetAsync("/api/v1/auth/me", Cancellation), HttpStatusCode.Unauthorized);
        await ProblemAsync(await host.PostSignInAsync(email, ApiHost.Password), HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("wrong", "another long password", "currentPassword")]
    [InlineData(null, "too short", "currentPassword", "newPassword")]
    public async Task Changing_a_password_needs_the_old_one_and_a_long_enough_new_one(string? current, string next, params string[] fields)
    {
        var organization = await host.AddOrganizationAsync();

        var problem = await ApiTests.ReadProblemAsync(
            await organization.Administrator.PostAsJsonAsync(
                "/api/v1/auth/change-password", new { currentPassword = current, newPassword = next }, Cancellation),
            HttpStatusCode.BadRequest);

        Assert.Equal(fields, problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order());
    }

    [Fact]
    public async Task Repeated_sign_in_attempts_from_one_address_are_slowed_down()
    {
        await using var limited = host.WithWebHostBuilder(builder => builder.UseSetting("Auth:SignInAttemptsPerMinute", "3"));
        var client = limited.CreateClient();
        List<HttpStatusCode> answers = [];
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/sign-in", new { emailOrMobile = ApiHost.NewEmail(), password = "x" }, Cancellation);
            answers.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], answers);
    }

    private Task<HttpResponseMessage> SignInAsync() => host.PostSignInAsync(
        host.Configuration["DevelopmentAccounts:Administrator:Email"]!, host.Configuration["DevelopmentAccounts:Administrator:Password"]!);

    private Task<HttpResponseMessage> RefreshAsync(string token) => SendWithCookieAsync("/api/v1/auth/refresh", token);

    private Task<HttpResponseMessage> SendWithCookieAsync(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add("Cookie", $"refresh_token={token}");
        return host.CreateApiClient().SendAsync(request, Cancellation);
    }

    private static string CookieValue(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Single().Split(';')[0].Split('=', 2)[1];

    private static async Task<string?> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var problem = await ApiTests.ReadProblemAsync(response, expected);
        return problem.TryGetProperty("code", out var code) ? code.GetString() + problem.GetProperty("title").GetString() : null;
    }
}
