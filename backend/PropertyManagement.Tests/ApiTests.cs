using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace PropertyManagement.Tests;

public sealed class ApiTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/health")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/swagger/index.html")]
    [InlineData("/api/v1/system-status")]
    public async Task Public_pages_work_without_signing_in(string path)
    {
        Assert.Equal(HttpStatusCode.OK, (await host.CreateApiClient().GetAsync(path, Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Creating_returns_201_and_a_link_that_works()
    {
        var client = await host.SignInAsAdministratorAsync();

        var response = await client.PostAsJsonAsync(
            "/api/v1/parties/companies", new { legalName = "Test Traders Ltd", email = "company@example.test", mobileNumber = "0700000004", roles = new[] { "Tenant" } }, Cancellation);
        var saved = await client.GetFromJsonAsync<JsonElement>(response.Headers.Location, Cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("Test Traders Ltd", saved.GetProperty("displayName").GetString());
        Assert.Equal("Tenant", saved.GetProperty("roles")[0].GetString());
    }

    [Fact]
    public async Task Validation_errors_are_400_and_name_the_fields_as_sent()
    {
        var client = await host.SignInAsAdministratorAsync();

        var problem = await ReadProblemAsync(
            await client.PostAsJsonAsync("/api/v1/parties/individuals", new { firstName = "Test", lastName = "Person", mobileNumber = "12" }, Cancellation), HttpStatusCode.BadRequest);

        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.Equal("mobileNumber", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    [Fact]
    public async Task Missing_records_are_404_and_conflicts_are_409()
    {
        var client = await host.SignInAsAdministratorAsync();
        await client.PostAsJsonAsync("/api/v1/properties", NewProperty("API-1"), Cancellation);

        var missing = await ReadProblemAsync(await client.GetAsync($"/api/v1/properties/{Guid.NewGuid()}", Cancellation), HttpStatusCode.NotFound);
        var conflict = await ReadProblemAsync(
            await client.PostAsJsonAsync("/api/v1/properties", NewProperty("API-1"), Cancellation), HttpStatusCode.Conflict);

        Assert.Equal("property.not_found", missing.GetProperty("code").GetString());
        Assert.Equal("property.duplicate_code", conflict.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("\"Landlord\"")]
    [InlineData("1")]
    public async Task Choices_must_be_known_words(string role)
    {
        using var body = new StringContent($$"""{ "legalName": "Test", "roles": [{{role}}] }""", null, "application/json");
        var client = await host.SignInAsAdministratorAsync();

        await ReadProblemAsync(await client.PostAsync("/api/v1/parties/companies", body, Cancellation), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Unknown_addresses_return_problem_details()
    {
        var client = await host.SignInAsAdministratorAsync();

        await ReadProblemAsync(await client.GetAsync("/api/v1/does-not-exist", Cancellation), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Unexpected_errors_do_not_reveal_details()
    {
        await using var production = host.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("UseInMemoryStorage", "true");
            builder.UseSetting("WebAppUrl", "https://example.test");
            // UseSetting would also set each parent section to an empty value, which cannot be read as an account.
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                host.Configuration.GetSection("DevelopmentAccounts").AsEnumerable().Where(setting => setting.Value is not null)));
            builder.ConfigureTestServices(services => services.AddControllers().AddApplicationPart(typeof(FailingController).Assembly));
        });
        var client = production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        var response = await client.GetAsync("/test-failure", Cancellation);

        Assert.DoesNotContain(FailingController.Secret, await response.Content.ReadAsStringAsync(Cancellation));
        await ReadProblemAsync(response, HttpStatusCode.InternalServerError);
    }

    [Fact]
    public void Outside_development_the_API_refuses_to_run_on_in_memory_storage()
    {
        using var production = host.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));

        Assert.Contains("no database", Assert.ThrowsAny<InvalidOperationException>(() => production.CreateClient()).Message);
    }

    internal static object NewProperty(string code) =>
        new { code, name = "Test House", propertyType = "MixedUse", addressLine = "1 Test Road", city = "Testville", countryCode = "KE" };

    internal static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await ApiHost.ReadAsync(response);
    }
}

[ApiController]
[AllowAnonymous]
[Route("test-failure")]
public sealed class FailingController : ControllerBase
{
    public const string Secret = "internal detail that must not reach the caller";

    [HttpGet]
    public IActionResult Get() => throw new InvalidOperationException(Secret);
}
