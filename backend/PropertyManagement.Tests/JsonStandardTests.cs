using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace PropertyManagement.Tests;

/// <summary>Every endpoint speaks the same JSON, and the API description says exactly what it is, so the web app can rely on it.</summary>
public sealed class JsonStandardTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_endpoint_describes_one_successful_answer_and_the_same_errors()
    {
        foreach (var (name, operation) in Operations(await DescribeAsync()))
        {
            var answers = operation.GetProperty("responses").EnumerateObject().ToLookup(answer => answer.Name[0] == '2');
            var success = Assert.Single(answers[true]);
            if (success.Name != "204")
            {
                var content = Assert.Single(success.Value.GetProperty("content").EnumerateObject());
                Assert.Equal((name, name.EndsWith("/file", StringComparison.Ordinal) ? "application/octet-stream" : "application/json"), (name, content.Name));
                Assert.True(content.Value.TryGetProperty("schema", out _), name);
            }

            if (name.Contains("/api/v1/"))
            {
                Assert.All(answers[false], answer => Assert.EndsWith(
                    "/ErrorResponse", answer.Value.GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString()));
            }
        }
    }

    [Fact]
    public async Task Names_are_camelCase_and_numbers_are_never_text()
    {
        foreach (var schema in (await DescribeAsync()).GetProperty("components").GetProperty("schemas").EnumerateObject())
        {
            foreach (var field in schema.Value.TryGetProperty("properties", out var fields) ? fields.EnumerateObject().ToArray() : [])
            {
                var name = $"{schema.Name}.{field.Name}";
                Assert.Matches("^[^.]+[.][a-z][A-Za-z0-9]*$", name);
                var types = field.Value.TryGetProperty("type", out var type) ? type.ToString() : "";
                Assert.False(types.Contains("string") && (types.Contains("number") || types.Contains("integer")), name);
            }
        }
    }

    [Fact]
    public async Task Whatever_can_be_edited_has_a_version_to_send_back()
    {
        var description = await DescribeAsync();
        var schemas = description.GetProperty("components").GetProperty("schemas");
        var edits = Operations(description).Where(found => found.Name.StartsWith("put ", StringComparison.Ordinal) && found.Operation.TryGetProperty("requestBody", out _)).ToList();

        Assert.NotEmpty(edits);
        Assert.All(edits, edit =>
        {
            Assert.True(Schema(edit.Operation.GetProperty("requestBody")).GetProperty("properties").TryGetProperty("version", out _), edit.Name);
            var answer = Schema(edit.Operation.GetProperty("responses").GetProperty("200"));
            Assert.Contains("version", answer.GetProperty("required").EnumerateArray().Select(field => field.GetString()));
        });

        JsonElement Schema(JsonElement body) => schemas.GetProperty(
            body.GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString()!.Split('/')[^1]);
    }

    [Fact]
    public async Task A_page_says_where_it_is_in_the_words_of_the_address()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        foreach (var code in (string[])["P1", "P2", "P3"])
        {
            (await client.PostAsJsonAsync("/api/v1/properties", ApiTests.NewProperty(code), Cancellation)).EnsureSuccessStatusCode();
        }

        var response = await client.GetAsync("/api/v1/properties?page=2&pageSize=2", Cancellation);
        var page = await ApiHost.ReadAsync(response);

        Assert.Equal(["items", "page", "pageSize", "totalCount", "totalPages"], page.EnumerateObject().Select(field => field.Name).Order());
        Assert.Equal((1, 2, 2, 3, 2), (page.GetProperty("items").GetArrayLength(), Number("page"), Number("pageSize"), Number("totalCount"), Number("totalPages")));
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/v1/invoices", Cancellation)).GetProperty("totalPages").GetInt32());

        int Number(string name) => page.GetProperty(name).GetInt32();
    }

    [Fact]
    public async Task An_error_has_a_fixed_title_and_a_detail_for_this_case()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        await client.PostAsJsonAsync("/api/v1/properties", ApiTests.NewProperty("P1"), Cancellation);

        var duplicate = await ApiTests.ReadProblemAsync(await client.PostAsJsonAsync("/api/v1/properties", ApiTests.NewProperty("P1"), Cancellation), HttpStatusCode.Conflict);
        var unknown = await ApiTests.ReadProblemAsync(await client.GetAsync("/api/v1/does-not-exist", Cancellation), HttpStatusCode.NotFound);
        var missing = await ApiTests.ReadProblemAsync(await client.GetAsync($"/api/v1/properties/{Guid.NewGuid()}", Cancellation), HttpStatusCode.NotFound);

        Assert.Equal(["code", "detail", "instance", "status", "title", "type"], duplicate.EnumerateObject().Select(field => field.Name).Order());
        Assert.Equal(["code", "detail", "instance", "status", "title", "type"], unknown.EnumerateObject().Select(field => field.Name).Order());
        Assert.Equal((409, "Another property already uses the code P1."), (duplicate.GetProperty("status").GetInt32(), duplicate.GetProperty("detail").GetString()));
        Assert.Equal(("/problems/property-duplicate-code", "/api/v1/properties"), (duplicate.GetProperty("type").GetString(), duplicate.GetProperty("instance").GetString()));
        Assert.Equal(unknown.GetProperty("title").GetString(), missing.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_number_sent_as_text_is_refused()
    {
        using var body = new StringContent("""{ "amount": "500" }""", Encoding.UTF8, "application/json");

        var problem = await ApiTests.ReadProblemAsync(
            await (await host.SignInAsAdministratorAsync()).PostAsync($"/api/v1/leases/{Guid.NewGuid()}/payments", body, Cancellation), HttpStatusCode.BadRequest);

        Assert.Equal("amount", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    [Fact]
    public async Task Dates_have_no_time_and_times_are_in_UTC()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var (lease, _, _) = await BillingApiTests.AddLeaseAsync(client, "P1");
        var method = (await BillingApiTests.ListAsync(client, "/api/v1/payment-methods")).Single(found => found.GetProperty("code").GetString() == "CASH").GetProperty("id").GetGuid();

        var payment = await ApiHost.ReadAsync(await client.PostAsJsonAsync(
            $"/api/v1/leases/{lease}/payments", new { amount = 500, paidOn = "2026-01-31", paymentMethodId = method }, Cancellation));

        Assert.Equal("2026-01-31", payment.GetProperty("paidOn").GetString());
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", payment.GetProperty("recordedAt").GetString());
        var schemas = (await DescribeAsync()).GetProperty("components").GetProperty("schemas");
        Assert.Equal("date", schemas.GetProperty("PaymentResponse").GetProperty("properties").GetProperty("paidOn").GetProperty("format").GetString());
        Assert.Equal("date-time", schemas.GetProperty("PaymentResponse").GetProperty("properties").GetProperty("recordedAt").GetProperty("format").GetString());
    }

    [Theory]
    [InlineData("web-1.a_2", true)]
    [InlineData("two words", false)]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123456789", false)]
    public async Task Every_answer_has_a_correlation_ID_and_a_safe_one_from_the_client_is_kept(string sent, bool isKept)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/does-not-exist");
        request.Headers.Add("X-Correlation-ID", sent);

        var response = await host.CreateApiClient().SendAsync(request, Cancellation);

        var id = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        Assert.NotEmpty(id);
        Assert.Equal(isKept, id == sent);
    }

    private static IEnumerable<(string Name, JsonElement Operation)> Operations(JsonElement description) =>
        description.GetProperty("paths").EnumerateObject().SelectMany(path => path.Value.EnumerateObject().Select(operation => ($"{operation.Name} {path.Name}", operation.Value)));

    private Task<JsonElement> DescribeAsync() => host.CreateApiClient().GetFromJsonAsync<JsonElement>("/openapi/v1.json", Cancellation);
}
