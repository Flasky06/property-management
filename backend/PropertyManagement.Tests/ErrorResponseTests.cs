using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace PropertyManagement.Tests;

/// <summary>Whatever goes wrong, people get a plain message and programs get a code. Nothing technical gets out.</summary>
public sealed class ErrorResponseTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static readonly string[] Technical = ["System.", "PropertyManagement.", "Path:", "LineNumber", "Exception", " at ", "traceId"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("""{ "month": "soon" }""", "month", "Enter a date between 1900 and 2199, such as 2027-01-31.")]
    [InlineData("""{ "month": "9999-12-31" }""", "month", "Enter a date between 1900 and 2199, such as 2027-01-31.")]
    [InlineData("""{ "month": "0227-01-01" }""", "month", "Enter a date between 1900 and 2199, such as 2027-01-31.")]
    [InlineData("""{ "month": "2027-01-01", "propertyId": "A1" }""", "propertyId", "This is missing or not in the right format.")]
    [InlineData("""{ "month": """, "body", "Send the information as JSON, with everything that is required.")]
    [InlineData("", "body", "Send the information as JSON, with everything that is required.")]
    [InlineData("null", "body", "Send the information as JSON, with everything that is required.")]
    public async Task Unreadable_information_names_the_field_and_says_what_is_expected(string body, string field, string message)
    {
        var problem = await SendAsync(HttpMethod.Post, "/api/v1/invoices/run", body, HttpStatusCode.BadRequest);

        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        var error = Assert.Single(problem.GetProperty("errors").EnumerateObject());
        Assert.Equal((field, message), (error.Name, error.Value[0].GetString()));
    }

    [Theory]
    [InlineData("""{ "amount": "lots" }""", "amount")]
    [InlineData("""{ "amount": 1e400 }""", "amount")]
    public async Task An_amount_that_is_not_a_number_is_refused(string body, string field)
    {
        var problem = await SendAsync(HttpMethod.Post, $"/api/v1/leases/{Guid.NewGuid()}/payments", body, HttpStatusCode.BadRequest);

        Assert.Equal(field, Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    [Theory]
    [InlineData("GET", "/api/v1/does-not-exist", HttpStatusCode.NotFound, "not_found")]
    [InlineData("PUT", "/api/v1/arrears", HttpStatusCode.MethodNotAllowed, "method_not_allowed")]
    [InlineData("GET", "/api/v1/invoices?month=soon", HttpStatusCode.BadRequest, "validation_failed")]
    public async Task Wrong_addresses_and_searches_are_explained(string method, string address, HttpStatusCode status, string code) =>
        Assert.Equal(code, (await SendAsync(new HttpMethod(method), address, null, status)).GetProperty("code").GetString());

    [Fact]
    public async Task Information_that_is_not_JSON_is_explained()
    {
        using var text = new StringContent("month=2027-01-01", Encoding.UTF8, "text/plain");

        var response = await (await host.SignInAsAdministratorAsync()).PostAsync("/api/v1/invoices/run", text, Cancellation);

        Assert.Equal("unsupported_format", (await ReadAsync(response, HttpStatusCode.UnsupportedMediaType)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Missing_sign_in_and_missing_permission_are_told_apart()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var caretaker = (await host.AddUserAsync(administrator, "Caretaker")).Client;

        Assert.Equal("not_signed_in", (await ReadAsync(await host.CreateApiClient().GetAsync("/api/v1/arrears", Cancellation), HttpStatusCode.Unauthorized)).GetProperty("code").GetString());
        Assert.Equal("not_allowed", (await ReadAsync(await caretaker.GetAsync("/api/v1/arrears", Cancellation), HttpStatusCode.Forbidden)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task An_unexpected_error_gives_a_plain_message_and_a_reference_to_the_log()
    {
        await using var failing = host.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddControllers().AddApplicationPart(typeof(FailingController).Assembly)));

        var problem = await ReadAsync(await failing.CreateClient().GetAsync("/test-failure", Cancellation), HttpStatusCode.InternalServerError);

        Assert.Equal("unexpected_error", problem.GetProperty("code").GetString());
        Assert.StartsWith("Something went wrong on our side.", problem.GetProperty("title").GetString());
        Assert.NotEmpty(problem.GetProperty("reference").GetString()!);
        Assert.DoesNotContain(FailingController.Secret, problem.GetRawText());
    }

    private async Task<JsonElement> SendAsync(HttpMethod method, string address, string? body, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(method, address) { Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/json") };
        return await ReadAsync(await (await host.SignInAsAdministratorAsync()).SendAsync(request, Cancellation), expected);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var problem = await ApiTests.ReadProblemAsync(response, expected);
        Assert.All(Technical, word => Assert.DoesNotContain(word, problem.GetRawText()));
        return problem;
    }
}
