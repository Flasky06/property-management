using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PropertyManagement.Models;
using PropertyManagement.Repositories.InMemory;

namespace PropertyManagement.Tests;

/// <summary>A lost connection must never cost a tenant a second payment. The same request with the same key is done once.</summary>
public sealed class RetryTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_payment_sent_again_gets_the_first_answer_and_is_recorded_once()
    {
        var (client, lease, cash) = await StartAsync();
        var payments = $"/api/v1/leases/{lease}/payments";
        var body = new { amount = 500, paidOn = "2026-01-31", paymentMethodId = cash };

        var first = await SendAsync(client, payments, body, "key-1");
        var again = await SendAsync(client, payments, body, "key-1");
        var together = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => SendAsync(client, payments, new { amount = 700, paidOn = "2026-01-31", paymentMethodId = cash }, "key-2")));

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (first.StatusCode, again.StatusCode));
        Assert.Equal(await first.Content.ReadAsStringAsync(Cancellation), await again.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal((first.Headers.Location, "application/json"), (again.Headers.Location, again.Content.Headers.ContentType?.MediaType));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(again.Headers.Location, Cancellation)).StatusCode);
        Assert.All(together, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        Assert.Equal(2, await CountAsync(client, "/api/v1/payments"));
    }

    [Fact]
    public async Task A_key_belongs_to_one_request_of_one_user()
    {
        var (client, lease, cash) = await StartAsync();
        var payments = $"/api/v1/leases/{lease}/payments";
        var body = new { amount = 500, paidOn = "2026-01-31", paymentMethodId = cash };
        (await SendAsync(client, payments, body, "key-1")).EnsureSuccessStatusCode();

        await ExpectAsync(await SendAsync(client, payments, new { amount = 900, paidOn = "2026-01-31", paymentMethodId = cash }, "key-1"), HttpStatusCode.UnprocessableEntity, "idempotency.key_already_used");
        await ExpectAsync(await SendAsync(client, payments, body, new string('k', 101)), HttpStatusCode.BadRequest, "idempotency.invalid_key");

        // Without the key's protection the ordinary rule applies: the same cash twice has to be confirmed.
        var accountant = (await host.AddUserAsync(client, "Accountant")).Client;
        await ExpectAsync(await SendAsync(accountant, payments, body, "key-1"), HttpStatusCode.Conflict, "payment.similar_exists");
        Assert.Equal(1, await CountAsync(client, "/api/v1/payments"));

        var (other, otherLease, otherCash) = await StartAsync();
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(other, $"/api/v1/leases/{otherLease}/payments", new { amount = 500, paidOn = "2026-01-31", paymentMethodId = otherCash }, "key-1")).StatusCode);
    }

    [Fact]
    public async Task A_refused_request_can_be_corrected_and_sent_with_the_same_key()
    {
        var (client, lease, cash) = await StartAsync();
        var payments = $"/api/v1/leases/{lease}/payments";

        await ExpectAsync(await SendAsync(client, payments, new { paidOn = "2026-01-31", paymentMethodId = cash }, "key-1"), HttpStatusCode.BadRequest, "validation_failed");

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(client, payments, new { amount = 500, paidOn = "2026-01-31", paymentMethodId = cash }, "key-1")).StatusCode);
    }

    [Fact]
    public async Task Invoices_and_write_offs_can_be_sent_again_too()
    {
        var (client, lease, _) = await StartAsync();
        var month = $"{host.Clock.GetUtcNow():yyyy-MM}-01";

        foreach (var (address, body) in new (string, object)[] { ("/api/v1/invoices/run", new { month }), ($"/api/v1/leases/{lease}/write-offs", new { amount = 1000, reason = "Agreed" }) })
        {
            var first = await SendAsync(client, address, body, address);
            var again = await SendAsync(client, address, body, address);
            Assert.True(first.IsSuccessStatusCode, address);
            Assert.Equal(await first.Content.ReadAsStringAsync(Cancellation), await again.Content.ReadAsStringAsync(Cancellation));
        }

        Assert.Equal((1, 1), (await CountAsync(client, "/api/v1/invoices"), await CountAsync(client, "/api/v1/write-offs")));
    }

    [Fact]
    public async Task Answers_are_kept_for_a_day()
    {
        var clock = new TestClock();
        var answers = new InMemorySavedAnswers(clock);
        var user = Guid.NewGuid();
        await answers.SaveAsync(user, "key-1", new SavedAnswer("", 201, "{}", null, clock.GetUtcNow()), Cancellation);

        clock.Offset = TimeSpan.FromHours(23);
        Assert.NotNull(await answers.FindAsync(user, "key-1", Cancellation));
        clock.Offset = TimeSpan.FromHours(25);
        Assert.Null(await answers.FindAsync(user, "key-1", Cancellation));
    }

    private async Task<(HttpClient Client, Guid Lease, Guid Cash)> StartAsync()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var (lease, _, _) = await BillingApiTests.AddLeaseAsync(client, "P1");
        var cash = (await BillingApiTests.ListAsync(client, "/api/v1/payment-methods")).Single(method => method.GetProperty("code").GetString() == "CASH");
        return (client, lease, cash.GetProperty("id").GetGuid());
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string address, object body, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return client.SendAsync(request, Cancellation);
    }

    private static async Task ExpectAsync(HttpResponseMessage response, HttpStatusCode status, string code) =>
        Assert.Equal(code, (await ApiTests.ReadProblemAsync(response, status)).GetProperty("code").GetString());

    private static async Task<int> CountAsync(HttpClient client, string address) =>
        (await client.GetFromJsonAsync<JsonElement>(address, Cancellation)).GetProperty("totalCount").GetInt32();
}
