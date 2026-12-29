using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PropertyManagement.Repositories;
using PropertyManagement.Repositories.InMemory;

namespace PropertyManagement.Tests;

/// <summary>Requests that arrive at the same moment, such as a double click or two people saving together.</summary>
public sealed class RaceTests(ApiHost host) : IClassFixture<ApiHost>
{
    /// <summary>Shared, because the test host cannot make clients on several threads at once.</summary>
    private readonly HttpClient _signedOut = host.CreateApiClient();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private string Month => $"{host.Clock.GetUtcNow():yyyy-MM}-01";

    [Fact]
    public async Task Double_clicks_on_a_bill_a_reading_and_an_invoice_charge_the_tenant_once()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var (lease, unit, _) = await BillingApiTests.AddLeaseAsync(client, "P1", "GARBAGE", "WATER");
        var charges = (await BillingApiTests.ListAsync(client, "/api/v1/charge-types")).ToDictionary(charge => charge.GetProperty("code").GetString()!, charge => charge.GetProperty("id").GetGuid());
        var bills = $"/api/v1/units/{unit}/utility-bills";

        var garbage = await TogetherAsync(8, _ => client.PostAsJsonAsync(bills, new { chargeTypeId = charges["GARBAGE"], month = Month }, Cancellation));
        Assert.Equal((1, 7), (Count(garbage, HttpStatusCode.Created), Count(garbage, HttpStatusCode.Conflict)));

        (await client.PostAsJsonAsync(bills, new { chargeTypeId = charges["WATER"], month = Month, previousReading = 0, reading = 10 }, Cancellation)).EnsureSuccessStatusCode();
        var water = await TogetherAsync(8, _ => client.PostAsJsonAsync(bills, new { chargeTypeId = charges["WATER"], month = Month, reading = 25 }, Cancellation));
        var used = await Task.WhenAll(water.Where(response => response.IsSuccessStatusCode).Select(async response => (await ApiHost.ReadAsync(response)).GetProperty("used").GetDecimal()));
        Assert.Equal(15, used.Sum());

        var invoices = await TogetherAsync(8, _ => client.PostAsJsonAsync($"/api/v1/leases/{lease}/invoices", new { month = Month }, Cancellation));
        Assert.Equal((1, 7), (Count(invoices, HttpStatusCode.Created), Count(invoices, HttpStatusCode.Conflict)));
    }

    [Fact]
    public async Task Write_offs_at_the_same_moment_never_add_up_to_more_than_is_owed()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var (lease, _, _) = await BillingApiTests.AddLeaseAsync(client, "P1");
        (await client.PostAsJsonAsync($"/api/v1/leases/{lease}/invoices", new { month = Month }, Cancellation)).EnsureSuccessStatusCode();

        await TogetherAsync(8, number => client.PostAsJsonAsync($"/api/v1/leases/{lease}/write-offs", new { amount = 6000 + number, reason = "Agreed" }, Cancellation));

        var made = (await client.GetFromJsonAsync<JsonElement>("/api/v1/write-offs", Cancellation)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, made.Count);
        Assert.InRange(made.Sum(writeOff => writeOff.GetProperty("amount").GetDecimal()), 12000, 15000);
    }

    [Fact]
    public async Task A_tenant_leaving_while_the_month_is_invoiced_is_never_charged_the_wrong_amount()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        for (var round = 0; round < 10; round++)
        {
            var (lease, _, _) = await BillingApiTests.AddLeaseAsync(client, $"P{round}");
            var lastDay = $"{host.Clock.GetUtcNow():yyyy-MM}-15";

            var results = await TogetherAsync(2, number => number == 0
                ? client.PostAsJsonAsync($"/api/v1/leases/{lease}/invoices", new { month = Month }, Cancellation)
                : client.PostAsJsonAsync($"/api/v1/leases/{lease}/end", new { lastDay }, Cancellation));

            var total = (await ApiHost.ReadAsync(results[0])).GetProperty("total").GetDecimal();
            Assert.Equal(results[1].IsSuccessStatusCode, total < 15000);
        }
    }

    [Fact]
    public async Task Two_administrators_removing_each_other_leave_one()
    {
        for (var round = 0; round < 5; round++)
        {
            var first = (await host.AddOrganizationAsync()).Administrator;
            var second = await host.AddUserAsync(first, "Administrator");
            var firstId = (await first.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation)).GetProperty("userId").GetGuid();

            var results = await TogetherAsync(2, number => number == 0
                ? first.PostAsync($"/api/v1/users/{second.Id}/deactivate", null, Cancellation)
                : second.Client.PostAsync($"/api/v1/users/{firstId}/deactivate", null, Cancellation));

            Assert.Equal(1, results.Count(result => result.IsSuccessStatusCode));
        }
    }

    [Fact]
    public async Task An_email_and_an_invitation_can_be_used_once()
    {
        var clients = new[] { (await host.AddOrganizationAsync()).Administrator, (await host.AddOrganizationAsync()).Administrator };
        var roles = new[] { await ApiHost.GetRoleIdAsync(clients[0], "Viewer"), await ApiHost.GetRoleIdAsync(clients[1], "Viewer") };
        var (email, mobile) = (ApiHost.NewEmail(), ApiHost.NewMobile());
        var added = await TogetherAsync(8, number => clients[number % 2].PostAsJsonAsync(
            "/api/v1/users", new { email, firstName = "Test", lastName = "User", mobileNumber = mobile, initialPassword = ApiHost.Password, roleIds = new[] { roles[number % 2] } }, Cancellation));
        Assert.Equal(1, added.Count(result => result.IsSuccessStatusCode));

        var token = await host.InviteAsync(clients[0], "users", ApiHost.NewEmail(), roles[0]);
        var accepted = await TogetherAsync(8, _ => _signedOut.PostAsJsonAsync(
            "/api/v1/invitations/accept", new { token, firstName = "Test", lastName = "User", mobileNumber = ApiHost.NewMobile(), password = ApiHost.Password }, Cancellation));
        Assert.Equal(1, accepted.Count(result => result.IsSuccessStatusCode));
    }

    [Fact]
    public async Task Guessing_many_passwords_at_once_still_locks_the_account()
    {
        var organization = await host.AddOrganizationAsync();

        await TogetherAsync(5, number => _signedOut.PostAsJsonAsync(
            "/api/v1/auth/sign-in", new { emailOrMobile = organization.AdministratorEmail, password = "wrong password " + number }, Cancellation));

        var right = await host.PostSignInAsync(organization.AdministratorEmail, ApiHost.Changed(ApiHost.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, right.StatusCode);
    }

    [Fact]
    public async Task Signing_out_is_not_undone_by_a_refresh_at_the_same_moment()
    {
        var organization = await host.AddOrganizationAsync();
        for (var round = 0; round < 10; round++)
        {
            var cookie = ReadCookie(await host.PostSignInAsync(organization.AdministratorEmail, ApiHost.Changed(ApiHost.Password)))!;

            var results = await TogetherAsync(2, number => SendAsync(number == 0 ? "refresh" : "sign-out", cookie));

            var newest = ReadCookie(results[0]) ?? cookie;
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync("refresh", newest)).StatusCode);
        }
    }

    [Fact]
    public async Task Only_changes_about_the_same_thing_wait_for_each_other()
    {
        var turns = new InMemoryTurns();
        var first = await turns.WaitAsync(TurnFor.Client(1), Cancellation);

        using var other = await turns.WaitAsync(TurnFor.Client(2), Cancellation);
        var second = turns.WaitAsync(TurnFor.Client(1), Cancellation);
        Assert.False(second.IsCompleted);

        first.Dispose();
        (await second).Dispose();
    }

    /// <summary>Starts every request before waiting for any of them.</summary>
    private static async Task<HttpResponseMessage[]> TogetherAsync(int count, Func<int, Task<HttpResponseMessage>> send)
    {
        using var start = new Barrier(count);
        return await Task.WhenAll(Enumerable.Range(0, count).Select(number => Task.Factory.StartNew(
            () =>
            {
                start.SignalAndWait(Cancellation);
                return send(number);
            },
            Cancellation, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap()));
    }

    private static int Count(HttpResponseMessage[] responses, HttpStatusCode status) => responses.Count(response => response.StatusCode == status);

    private static string? ReadCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.Select(cookie => cookie.Split(';')[0].Split('=', 2)).Where(cookie => cookie is ["refresh_token", not ""]).Select(cookie => cookie[1]).FirstOrDefault()
            : null;

    private async Task<HttpResponseMessage> SendAsync(string action, string cookie)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/{action}");
        request.Headers.Add("Cookie", $"refresh_token={cookie}");
        return await _signedOut.SendAsync(request, Cancellation);
    }
}
