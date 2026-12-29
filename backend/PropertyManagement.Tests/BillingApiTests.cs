using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PropertyManagement.Tests;

public sealed class BillingApiTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task From_invoice_to_receipt_only_people_who_handle_money_can_change_anything()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var accountant = (await host.AddUserAsync(administrator, "Accountant")).Client;
        var viewer = (await host.AddUserAsync(administrator, "Viewer")).Client;
        var caretaker = (await host.AddUserAsync(administrator, "Caretaker")).Client;
        var (lease, unit, tenant) = await AddLeaseAsync(administrator, "P1");
        var month = $"{host.Clock.GetUtcNow():yyyy-MM}-01";
        var method = (await ListAsync(accountant, "/api/v1/payment-methods")).Single(found => found.GetProperty("code").GetString() == "MPESA").GetProperty("id").GetGuid();
        object payment = new { amount = 20000, paidOn = month, paymentMethodId = method, transactionCode = "QAB1" };

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/v1/invoices/run", new { month }, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/v1/leases/{lease}/payments", payment, Cancellation)).StatusCode);
        var run = await accountant.PostAsJsonAsync("/api/v1/invoices/run", new { month }, Cancellation);
        var invoice = (await ApiHost.ReadAsync(run)).GetProperty("made")[0].GetProperty("id").GetGuid();
        var paid = await accountant.PostAsJsonAsync($"/api/v1/leases/{lease}/payments", payment, Cancellation);
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        var paymentId = (await accountant.GetFromJsonAsync<JsonElement>(paid.Headers.Location, Cancellation)).GetProperty("id").GetGuid();
        using var receipt = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.7\n%%EOF"u8.ToArray()), "file", "receipt.pdf" } };
        Assert.Equal(HttpStatusCode.Created, (await accountant.PostAsync($"/api/v1/payments/{paymentId}/documents", receipt, Cancellation)).StatusCode);

        string[] addresses =
        [
            "/api/v1/invoices", $"/api/v1/invoices/{invoice}", "/api/v1/payments", $"/api/v1/payments/{paymentId}", $"/api/v1/payments/{paymentId}/documents",
            "/api/v1/write-offs", "/api/v1/arrears", $"/api/v1/leases/{lease}/account", $"/api/v1/units/{unit}/history", $"/api/v1/parties/{tenant}/history",
        ];
        foreach (var address in addresses)
        {
            var (seen, refused) = (await viewer.GetAsync(address, Cancellation), await caretaker.GetAsync(address, Cancellation));
            Assert.Equal((address, HttpStatusCode.OK, HttpStatusCode.Forbidden), (address, seen.StatusCode, refused.StatusCode));
        }

        var account = await viewer.GetFromJsonAsync<JsonElement>($"/api/v1/leases/{lease}/account", Cancellation);
        Assert.Equal((15000m, 20000m, 5000m), (account.GetProperty("charged").GetDecimal(), account.GetProperty("paid").GetDecimal(), account.GetProperty("overpaid").GetDecimal()));
        var trail = (await administrator.GetFromJsonAsync<JsonElement>("/api/v1/trail?pageSize=100", Cancellation)).GetProperty("items").EnumerateArray();
        Assert.Contains(trail, entry => entry.GetProperty("recordName").GetString() == "PAY-00001" && entry.GetProperty("action").GetString() == "Added");
    }

    [Fact]
    public async Task Only_an_administrator_writes_off_a_bill_until_they_allow_someone_else()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var accountant = (await host.AddUserAsync(administrator, "Accountant")).Client;
        var (lease, _, _) = await AddLeaseAsync(administrator, "P1");
        (await accountant.PostAsJsonAsync("/api/v1/invoices/run", new { month = $"{host.Clock.GetUtcNow():yyyy-MM}-01" }, Cancellation)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await WriteOffAsync(accountant, 1000)).StatusCode);
        var made = await WriteOffAsync(administrator, 1000);
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        Assert.Equal(1000, (await accountant.GetFromJsonAsync<JsonElement>(made.Headers.Location, Cancellation)).GetProperty("amount").GetDecimal());

        var role = (await ListAsync(administrator, "/api/v1/roles")).Single(found => found.GetProperty("name").GetString() == "Accountant");
        var permissions = role.GetProperty("permissions").EnumerateArray().Select(permission => permission.GetString()).Append("billing.write_off");
        (await administrator.PutAsJsonAsync($"/api/v1/roles/{role.GetProperty("id")}", new { name = "Accountant", permissions }, Cancellation)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Created, (await WriteOffAsync(accountant, 14000)).StatusCode);

        var trail = (await administrator.GetFromJsonAsync<JsonElement>("/api/v1/trail?pageSize=100", Cancellation)).GetProperty("items").EnumerateArray();
        Assert.Equal(2, trail.Count(entry => entry.GetProperty("recordType").GetString() == "WriteOff"));

        Task<HttpResponseMessage> WriteOffAsync(HttpClient client, decimal amount) =>
            client.PostAsJsonAsync($"/api/v1/leases/{lease}/write-offs", new { amount, reason = "Agreed" }, Cancellation);
    }

    /// <param name="more">Codes of charges besides the rent, at 100 each.</param>
    internal static async Task<(Guid Lease, Guid Unit, Guid Tenant)> AddLeaseAsync(HttpClient client, string propertyCode, params string[] more)
    {
        var kind = (await ListAsync(client, "/api/v1/unit-kinds"))[0].GetProperty("id").GetGuid();
        var charges = (await ListAsync(client, "/api/v1/charge-types"))
            .Select(charge => (Code: charge.GetProperty("code").GetString()!, Id: charge.GetProperty("id").GetGuid()))
            .Where(charge => charge.Code == "BASE_RENT" || more.Contains(charge.Code))
            .Select(charge => new { chargeTypeId = charge.Id, amount = charge.Code == "BASE_RENT" ? 15000 : 100, everyMonths = charge.Code == "WATER" ? (int?)null : 1 });
        var property = await CreateAsync(client, "/api/v1/properties", ApiTests.NewProperty(propertyCode));
        var category = await CreateAsync(client, $"/api/v1/properties/{property}/unit-categories", new { name = "Flats", unitKindId = kind, lettingMode = "WholeUnit" });
        var unit = await CreateAsync(client, $"/api/v1/properties/{property}/units", new { unitCategoryId = category, unitNumber = "Mango House" });
        var tenant = await CreateAsync(client, "/api/v1/parties/individuals", new { firstName = "Test", lastName = "Tenant", email = ApiHost.NewEmail(), mobileNumber = ApiHost.NewMobile(), nationalityCode = "KE", gender = "Female", dateOfBirth = "1990-01-01", idDocumentType = "NationalId", idDocumentNumber = "TEST-" + propertyCode, roles = new[] { "Tenant" } });
        var lease = await CreateAsync(client, "/api/v1/leases", new { units = new[] { new { unitId = unit } }, tenantIds = new[] { tenant }, startsOn = "2020-01-01", dueDay = 5, charges });
        (await client.PostAsJsonAsync($"/api/v1/leases/{lease}/signed", new { }, Cancellation)).EnsureSuccessStatusCode();
        return (lease, unit, tenant);
    }

    internal static async Task<List<JsonElement>> ListAsync(HttpClient client, string address) =>
        [.. (await client.GetFromJsonAsync<JsonElement>(address, Cancellation)).EnumerateArray()];

    private static async Task<Guid> CreateAsync(HttpClient client, string address, object body)
    {
        var response = await client.PostAsJsonAsync(address, body, Cancellation);
        Assert.Equal((address, HttpStatusCode.Created), (address, response.StatusCode));
        return (await ApiHost.ReadAsync(response)).GetProperty("id").GetGuid();
    }
}
