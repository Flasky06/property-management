using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories.InMemory;

namespace PropertyManagement.Tests;

/// <summary>Two people open the same record and both save it. The second one is told, instead of undoing the first one's work.</summary>
public sealed class EditingTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Edits_of_properties_rooms_and_settings_are_refused_if_someone_else_saved_first()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var kind = (await ListAsync(client, "/api/v1/unit-kinds"))[0];
        await ExpectSecondIsToldAsync(client, $"/api/v1/unit-kinds/{Id(kind)}/name", new { name = "Renamed" }, kind);

        var property = await CreateAsync(client, "/api/v1/properties", ApiTests.NewProperty("P1"));
        await ExpectSecondIsToldAsync(client, $"/api/v1/properties/{Id(property)}", ApiTests.NewProperty("P2"), property);

        var category = await CreateAsync(client, $"/api/v1/properties/{Id(property)}/unit-categories", new { name = "Beds", unitKindId = Id(kind), lettingMode = "BySpace" });
        var saved = await ExpectSecondIsToldAsync(client, $"/api/v1/unit-categories/{Id(category)}", new { name = "Beds upstairs", lettingMode = "BySpace" }, category);
        await ExpectSecondIsToldAsync(client, $"/api/v1/unit-categories/{Id(category)}/attributes", new { values = Array.Empty<object>() }, saved);

        var unit = await CreateAsync(client, $"/api/v1/properties/{Id(property)}/units", new { unitCategoryId = Id(category), unitNumber = "A1" });
        saved = await ExpectSecondIsToldAsync(client, $"/api/v1/units/{Id(unit)}", new { unitCategoryId = Id(category), unitNumber = "Mango House" }, unit);
        saved = await ExpectSecondIsToldAsync(client, $"/api/v1/units/{Id(unit)}/attributes", new { values = Array.Empty<object>() }, saved);
        saved = await ExpectSecondIsToldAsync(client, $"/api/v1/units/{Id(unit)}/status", new { status = "OutOfService" }, saved);
        Assert.Equal("Mango House", saved.GetProperty("unitNumber").GetString());

        var attribute = await CreateAsync(client, "/api/v1/attribute-definitions", new { code = "height", name = "Height", dataType = "Number" });
        await ExpectSecondIsToldAsync(client, $"/api/v1/attribute-definitions/{Id(attribute)}", new { name = "Ceiling height" }, attribute);
        var charge = (await ListAsync(client, "/api/v1/charge-types")).Single(found => found.GetProperty("code").GetString() == "PARKING");
        await ExpectSecondIsToldAsync(client, $"/api/v1/charge-types/{Id(charge)}", new { name = "Parking bay", billingTiming = "Advance", calculation = "Fixed" }, charge);
        var method = (await ListAsync(client, "/api/v1/payment-methods"))[0];
        await ExpectSecondIsToldAsync(client, $"/api/v1/payment-methods/{Id(method)}", new { name = "Renamed" }, method);
        await ExpectSecondIsToldAsync(client, "/api/v1/organization-settings", new { currencyCode = "USD" }, await GetAsync(client, "/api/v1/organization-settings"));
    }

    [Fact]
    public async Task Edits_of_people_roles_and_leases_are_refused_if_someone_else_saved_first()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var roles = await ListAsync(client, "/api/v1/roles");
        var viewer = roles.Single(role => role.GetProperty("name").GetString() == "Viewer");
        await ExpectSecondIsToldAsync(client, $"/api/v1/roles/{Id(viewer)}", new { name = "Reader", permissions = new[] { "properties.view" } }, viewer);
        var staff = await host.AddUserAsync(client, "Caretaker");
        var user = (await ListAsync(client, "/api/v1/users")).Single(found => Id(found) == staff.Id);
        await ExpectSecondIsToldAsync(client, $"/api/v1/users/{staff.Id}/roles", new { roleIds = new[] { Id(viewer) } }, user);

        var company = await CreateAsync(client, "/api/v1/parties/companies", new { legalName = "Test Ltd" });
        await ExpectSecondIsToldAsync(client, $"/api/v1/parties/companies/{Id(company)}", new { legalName = "Test Limited" }, company);
        var person = await CreateAsync(client, "/api/v1/parties/individuals", new { firstName = "Test", lastName = "Owner" });
        await ExpectSecondIsToldAsync(client, $"/api/v1/parties/individuals/{Id(person)}", new { firstName = "Test", lastName = "Landlord" }, person);

        var (leaseId, unit, tenant) = await BillingApiTests.AddLeaseAsync(client, "P1");
        var lease = await GetAsync(client, $"/api/v1/leases/{leaseId}");
        await ExpectSecondIsToldAsync(client, $"/api/v1/leases/{leaseId}/end", new { lastDay = $"{host.Clock.GetUtcNow().AddDays(60):yyyy-MM-dd}" }, lease, HttpMethod.Post);
        var change = new { effectiveFrom = $"{host.Clock.GetUtcNow().AddMonths(1):yyyy-MM}-01", reason = "Renewed", tenantIds = new[] { tenant }, dueDay = 6, charges = Array.Empty<object>() };
        await ExpectToldAsync(await SendAsync(client, HttpMethod.Post, $"/api/v1/leases/{leaseId}/changes", change, Version(lease)));

        // Nobody records a signature on terms that were changed after they read them.
        var draft = new { units = new[] { new { unitId = unit } }, tenantIds = new[] { tenant }, startsOn = "2040-01-01", dueDay = 5, charges = lease.GetProperty("terms").GetProperty("charges") };
        var read = await CreateAsync(client, "/api/v1/leases", draft);
        await ExpectSecondIsToldAsync(client, $"/api/v1/leases/{Id(read)}", draft, read);
        await ExpectToldAsync(await SendAsync(client, HttpMethod.Post, $"/api/v1/leases/{Id(read)}/signed", new { }, Version(read)));
    }

    [Fact]
    public async Task Of_many_people_saving_the_same_version_together_only_one_succeeds()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var property = await CreateAsync(client, "/api/v1/properties", ApiTests.NewProperty("P1"));

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(number =>
            SendAsync(client, HttpMethod.Put, $"/api/v1/properties/{Id(property)}", ApiTests.NewProperty("N" + number), Version(property))));

        Assert.Single(results, result => result.IsSuccessStatusCode);
        Assert.Equal(Version(property) + 1, Version(await GetAsync(client, $"/api/v1/properties/{Id(property)}")));
    }

    [Fact]
    public async Task Storage_never_lets_an_old_copy_replace_a_newer_one()
    {
        var table = new InMemoryTable<Property>();
        var property = new Property { OrganizationId = 1, Name = "First" };
        await table.SaveAsync(property.Id, property);
        var (one, two) = (table.Find(property.Id)!, table.Find(property.Id)!);

        one.Name = "Second";
        await table.SaveAsync(one.Id, one);

        await Assert.ThrowsAsync<ChangedMeanwhileException>(async () => await table.SaveAsync(two.Id, two));
        Assert.Equal(("Second", 2), (table.Find(property.Id)!.Name, table.Find(property.Id)!.Version));
    }

    /// <summary>Saves twice from the same version. Returns the record as the first one left it.</summary>
    private static async Task<JsonElement> ExpectSecondIsToldAsync(HttpClient client, string address, object body, JsonElement opened, HttpMethod? method = null)
    {
        method ??= HttpMethod.Put;
        var first = await SendAsync(client, method, address, body, Version(opened));
        Assert.Equal((address, HttpStatusCode.OK), (address, first.StatusCode));
        var saved = await ApiHost.ReadAsync(first);
        Assert.Equal((address, Version(opened) + 1), (address, Version(saved)));

        await ExpectToldAsync(await SendAsync(client, method, address, body, Version(opened)));

        // After reloading it, they can save.
        var again = await SendAsync(client, method, address, body, Version(saved));
        Assert.Equal((address, HttpStatusCode.OK), (address, again.StatusCode));
        return await ApiHost.ReadAsync(again);
    }

    private static async Task ExpectToldAsync(HttpResponseMessage response) =>
        Assert.Equal("record.changed", (await ApiTests.ReadProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("code").GetString());

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string address, object body, int version)
    {
        var json = JsonSerializer.SerializeToNode(body, JsonSerializerOptions.Web)!.AsObject();
        json["version"] = JsonValue.Create(version);
        return client.SendAsync(new HttpRequestMessage(method, address) { Content = JsonContent.Create(json) }, Cancellation);
    }

    private static async Task<JsonElement> CreateAsync(HttpClient client, string address, object body)
    {
        var response = await client.PostAsJsonAsync(address, body, Cancellation);
        Assert.Equal((address, HttpStatusCode.Created), (address, response.StatusCode));
        return await ApiHost.ReadAsync(response);
    }

    private static Task<JsonElement> GetAsync(HttpClient client, string address) => client.GetFromJsonAsync<JsonElement>(address, Cancellation);

    private static Task<List<JsonElement>> ListAsync(HttpClient client, string address) => BillingApiTests.ListAsync(client, address);

    private static Guid Id(JsonElement record) => record.GetProperty("id").GetGuid();

    private static int Version(JsonElement record) => record.GetProperty("version").GetInt32();
}
