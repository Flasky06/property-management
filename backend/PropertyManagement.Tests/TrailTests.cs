using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PropertyManagement.Tests;

public sealed class TrailTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Adding_changing_and_voiding_a_record_shows_who_did_it_with_old_and_new_values()
    {
        var organization = await host.AddOrganizationAsync();
        var manager = await host.AddUserAsync(organization.Administrator, "Property Manager");
        var party = await CreateAsync(manager.Client, "/api/v1/parties/individuals", Person("Before"));
        await manager.Client.PutAsJsonAsync($"/api/v1/parties/individuals/{party}", Person("After"), Cancellation);
        await manager.Client.PutAsJsonAsync($"/api/v1/parties/individuals/{party}", Person("After"), Cancellation);

        // Saving the same details again is not a change.
        var entries = await SearchAsync(organization.Administrator, $"recordId={party}");
        Assert.Equal(["Changed", "Added"], entries.Select(entry => Text(entry, "action")));
        Assert.All(entries, entry => Assert.Equal((manager.Id, "Test Middle User", "Individual"), (entry.GetProperty("userId").GetGuid(), Text(entry, "userName"), Text(entry, "recordType"))));
        var change = Assert.Single(entries[0].GetProperty("changes").EnumerateArray());
        Assert.Equal(("lastName", "Before", "After"), (Text(change, "field"), Text(change, "before"), Text(change, "after")));

        var price = await AddFuturePriceAsync(organization.Administrator);
        await organization.Administrator.PostAsJsonAsync($"/api/v1/list-prices/{price}/void", new { reason = "Typed wrongly" }, Cancellation);
        var voided = (await SearchAsync(organization.Administrator, $"recordId={price}"))[0];
        Assert.Equal("Voided", Text(voided, "action"));
        Assert.Contains("Typed wrongly", Text(Assert.Single(voided.GetProperty("changes").EnumerateArray()), "after"));
    }

    [Fact]
    public async Task Identity_numbers_birth_dates_tax_numbers_and_passwords_are_hidden()
    {
        var organization = await host.AddOrganizationAsync();
        var party = await CreateAsync(organization.Administrator, "/api/v1/parties/individuals", Person("Tenant"));
        var user = await host.AddUserAsync(organization.Administrator, "Viewer");

        var text = await organization.Administrator.GetStringAsync("/api/v1/trail?pageSize=100", Cancellation);
        Assert.All(["SECRET-ID-1", "SECRETID1", "1990-05-17", "SECRET-TAX", ApiHost.Password, "PasswordHash", "passwordHash"], secret => Assert.DoesNotContain(secret, text));

        var added = Assert.Single(await SearchAsync(organization.Administrator, $"recordId={party}"));
        foreach (var field in new[] { "idDocumentNumber", "dateOfBirth", "taxNumber" })
        {
            Assert.Equal("(hidden)", Text(added.GetProperty("changes").EnumerateArray().Single(change => Text(change, "field") == field), "after"));
        }

        Assert.Contains(await SearchAsync(organization.Administrator, $"recordId={user.Id}&action=Changed"), entry =>
            entry.GetProperty("changes").EnumerateArray().Any(change => Text(change, "field") == "password"));
    }

    [Fact]
    public async Task Signing_in_failing_to_and_signing_out_are_recorded()
    {
        var organization = await host.AddOrganizationAsync();
        var user = await host.AddInvitedUserAsync(organization.Administrator, "Viewer");
        await host.PostSignInAsync(user.Email, "the wrong password");
        var browser = host.CreateApiClient();
        var signedIn = await browser.PostAsJsonAsync("/api/v1/auth/sign-in", new { emailOrMobile = user.Email, password = ApiHost.Password }, Cancellation);
        using var signOut = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/sign-out");
        signOut.Headers.Add("Cookie", signedIn.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        await browser.SendAsync(signOut, Cancellation);

        var entries = (await SearchAsync(organization.Administrator, $"recordId={user.Id}")).Take(3).ToList();

        Assert.Equal(["SignedOut", "SignedIn", "SignInFailed"], entries.Select(entry => Text(entry, "action")));
        Assert.Equal([user.Id.ToString(), user.Id.ToString(), null], entries.Select(entry => Text(entry, "userId")));
    }

    [Fact]
    public async Task Each_organization_sees_only_its_own_trail_and_only_with_permission()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        var party = await CreateAsync(first.Administrator, "/api/v1/parties/individuals", Person("Private"));
        var manager = await host.AddUserAsync(first.Administrator, "Property Manager");

        Assert.Single(await SearchAsync(first.Administrator, $"recordId={party}"));
        Assert.Empty(await SearchAsync(second.Administrator, $"recordId={party}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Client.GetAsync("/api/v1/trail", Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.Administrator.GetAsync("/api/v1/platform-trail", Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await host.AddTeamMemberAsync()).Client.GetAsync("/api/v1/platform-trail", Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await host.SignInAsSuperAdminAsync()).GetAsync("/api/v1/trail", Cancellation)).StatusCode);
    }

    [Fact]
    public async Task The_platform_trail_shows_onboarding_suspending_and_invoicing_but_nothing_from_inside_a_client()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var member = await host.AddTeamMemberAsync();
        var client = await host.AddOrganizationAsync(onboardedBy: member.Client);
        var party = await CreateAsync(client.Administrator, "/api/v1/parties/individuals", Person("Private"));
        var staff = await host.AddInvitedUserAsync(client.Administrator, "Viewer");
        await host.PostSignInAsync(staff.Email, "the wrong password");
        var invoice = await CreateAsync(superAdmin, "/api/v1/platform-invoices", new { organizationId = client.Id, lines = new[] { new { description = "Fee", unitPrice = 100 } } });
        await superAdmin.PostAsync($"/api/v1/organizations/{client.Id}/suspend", null, Cancellation);

        var ofClient = await SearchAsync(superAdmin, $"recordId={client.Id}", "platform-trail");
        Assert.Equal([("Changed", "Development Super Admin"), ("Added", "Team Member")], ofClient.Select(entry => (Text(entry, "action"), Text(entry, "userName"))));
        Assert.Equal("Added", Text(Assert.Single(await SearchAsync(superAdmin, $"recordId={invoice}", "platform-trail")), "action"));
        foreach (var inside in new[] { party, staff.Id })
        {
            Assert.Empty(await SearchAsync(superAdmin, $"recordId={inside}", "platform-trail"));
        }

        var text = await superAdmin.GetStringAsync("/api/v1/platform-trail?pageSize=100", Cancellation);
        Assert.DoesNotContain(staff.Email, text);
        Assert.DoesNotContain(staff.Mobile, text);
    }

    [Fact]
    public async Task Giving_someone_another_role_shows_whose_access_changed_and_can_be_found_by_who_did_it()
    {
        var organization = await host.AddOrganizationAsync();
        var user = await host.AddUserAsync(organization.Administrator, "Viewer");
        var accountant = await ApiHost.GetRoleIdAsync(organization.Administrator, "Accountant");
        var response = await organization.Administrator.PutAsJsonAsync($"/api/v1/users/{user.Id}/roles", new { roleIds = new[] { accountant } }, Cancellation);
        Assert.True(response.IsSuccessStatusCode, response.StatusCode.ToString());
        var administrator = (await organization.Administrator.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation)).GetProperty("userId").GetGuid();

        var entry = (await SearchAsync(organization.Administrator, $"userId={administrator}&recordId={user.Id}&action=Changed"))[0];

        Assert.Equal(("Membership", "Test Middle User"), (Text(entry, "recordType"), Text(entry, "recordName")));
        Assert.Contains(accountant.ToString(), Text(entry.GetProperty("changes")[0], "after"));
        Assert.Empty(await SearchAsync(organization.Administrator, "to=2020-01-01T00:00:00Z"));
    }

    [Fact]
    public async Task A_new_client_has_payment_methods_and_changing_where_tenants_pay_shows_the_old_and_new_account()
    {
        var organization = await host.AddOrganizationAsync();
        var manager = await host.AddUserAsync(organization.Administrator, "Property Manager");
        var method = (await organization.Administrator.GetFromJsonAsync<JsonElement>("/api/v1/payment-methods", Cancellation)).EnumerateArray().Single(entry => Text(entry, "code") == "MPESA").GetProperty("id").GetGuid();
        Task<HttpResponseMessage> SetAsync(HttpClient client, string instructions) =>
            client.PutAsJsonAsync($"/api/v1/payment-methods/{method}", new { name = "M-Pesa", instructions, requiresReference = true }, Cancellation);

        await SetAsync(organization.Administrator, "Till 111");
        await SetAsync(organization.Administrator, "Till 222");
        Assert.Equal(HttpStatusCode.Forbidden, (await SetAsync(manager.Client, "Till 333")).StatusCode);

        var change = Assert.Single((await SearchAsync(organization.Administrator, $"recordId={method}"))[0].GetProperty("changes").EnumerateArray());
        Assert.Equal(("instructions", "Till 111", "Till 222"), (Text(change, "field"), Text(change, "before"), Text(change, "after")));
    }

    private static object Person(string lastName) => new
    {
        firstName = "Test",
        lastName,
        email = "tenant@example.test",
        mobileNumber = "+254700000099",
        nationalityCode = "KE",
        gender = "Female",
        dateOfBirth = "1990-05-17",
        idDocumentType = "NationalId",
        idDocumentNumber = "SECRET-ID-1",
        taxNumber = "SECRET-TAX",
        roles = new[] { "Tenant" },
    };

    private static async Task<Guid> AddFuturePriceAsync(HttpClient client)
    {
        var property = await CreateAsync(client, "/api/v1/properties", ApiTests.NewProperty("P1"));
        var kind = (await client.GetFromJsonAsync<JsonElement>("/api/v1/unit-kinds", Cancellation))[0].GetProperty("id").GetGuid();
        var charge = (await client.GetFromJsonAsync<JsonElement>("/api/v1/charge-types", Cancellation)).EnumerateArray().First(type => Text(type, "category") == "BaseRent").GetProperty("id").GetGuid();
        var category = await CreateAsync(client, $"/api/v1/properties/{property}/unit-categories", new { name = "Rooms", unitKindId = kind, lettingMode = "WholeUnit" });
        return await CreateAsync(client, $"/api/v1/unit-categories/{category}/prices", new { chargeTypeId = charge, amount = 100, intervalCount = 1, intervalUnit = "Month", effectiveFrom = "2099-01-01" });
    }

    private static async Task<Guid> CreateAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ApiHost.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<List<JsonElement>> SearchAsync(HttpClient client, string query, string trail = "trail") =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/{trail}?pageSize=100&{query}", Cancellation)).GetProperty("items").EnumerateArray()];

    private static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();
}
