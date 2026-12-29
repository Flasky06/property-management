using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PropertyManagement.Models;
using PropertyManagement.Repositories.InMemory;

namespace PropertyManagement.Tests;

public sealed class PlatformInvoiceTests(ApiHost host) : IClassFixture<ApiHost>
{
    private const string Invoices = "/api/v1/platform-invoices";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_draft_is_checked_then_sent_to_the_clients_administrators_with_a_number_and_due_date()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var client = await host.AddOrganizationAsync();
        var viewer = await host.AddUserAsync(client.Administrator, "Viewer");

        var draft = await CreateAsync(superAdmin, client.Id, new { description = "Platform fee, January", unitPrice = 1500.50 }, new { description = "Rooms", quantity = 3, unitPrice = 33.33 });
        Assert.Equal(("Draft", 1600.49m, "KES"), (Text(draft, "status"), draft.GetProperty("total").GetDecimal(), Text(draft, "currencyCode")));
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("number").ValueKind);
        Assert.Empty(MessagesTo(client.AdministratorEmail));

        var sent = await ApiHost.ReadAsync(await PostAsync(superAdmin, draft, "send"));

        Assert.Equal((0m, 1600.49m), (draft.GetProperty("amountDue").GetDecimal(), sent.GetProperty("amountDue").GetDecimal()));
        var issued = DateOnly.Parse(Text(sent, "issuedOn")!);
        Assert.Equal(("Sent", issued.AddDays(14)), (Text(sent, "status"), DateOnly.Parse(Text(sent, "dueOn")!)));
        var message = Assert.Single(MessagesTo(client.AdministratorEmail));
        Assert.All([Text(sent, "number")!, "Platform fee, January: 1 x 1,500.50 = 1,500.50", "Rooms: 3 x 33.33 = 99.99", "Total: KES 1,600.49"], part => Assert.Contains(part, message.Text));
        Assert.Empty(MessagesTo(viewer.Email));
    }

    [Fact]
    public async Task Numbers_follow_each_other_and_a_voided_draft_leaves_no_gap()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var client = await host.AddOrganizationAsync();
        async Task<int> SendNewAsync() => int.Parse(Text(await ApiHost.ReadAsync(await PostAsync(superAdmin, await CreateAsync(superAdmin, client.Id), "send")), "number")!["INV-".Length..]);

        var first = await SendNewAsync();
        await PostAsync(superAdmin, await CreateAsync(superAdmin, client.Id), "void", new { reason = "Not needed" });

        Assert.Equal(first + 1, await SendNewAsync());
    }

    [Fact]
    public async Task An_invoice_moves_only_forward()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var client = await host.AddOrganizationAsync();
        var invoice = await CreateAsync(superAdmin, client.Id);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        await ExpectConflictAsync(await PostAsync(superAdmin, invoice, "paid", new { paidOn = today }), "platform_invoice.not_waiting_for_payment");
        Assert.True((await PostAsync(superAdmin, invoice, "send")).IsSuccessStatusCode);
        await ExpectConflictAsync(await PostAsync(superAdmin, invoice, "send"), "platform_invoice.already_sent");
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(superAdmin, invoice, "paid", new { paidOn = today.AddDays(2) })).StatusCode);
        Assert.Equal("Paid", Text(await ApiHost.ReadAsync(await PostAsync(superAdmin, invoice, "paid", new { paidOn = today })), "status"));
        await ExpectConflictAsync(await PostAsync(superAdmin, invoice, "void", new { reason = "Mistake" }), "platform_invoice.closed");
    }

    [Fact]
    public async Task Voiding_a_sent_invoice_keeps_it_with_the_reason_and_tells_the_client()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var client = await host.AddOrganizationAsync();
        var invoice = await CreateAsync(superAdmin, client.Id);
        await PostAsync(superAdmin, invoice, "send");

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(superAdmin, invoice, "void", new { reason = "" })).StatusCode);
        var voided = await ApiHost.ReadAsync(await PostAsync(superAdmin, invoice, "void", new { reason = "Charged twice" }));

        Assert.Equal(("Void", "Charged twice"), (Text(voided, "status"), Text(voided.GetProperty("voided"), "reason")));
        Assert.Equal((1000m, 0m), (voided.GetProperty("total").GetDecimal(), voided.GetProperty("amountDue").GetDecimal()));
        Assert.StartsWith("INV-", Text(voided, "number"));

        Assert.Contains("do not have to pay", MessagesTo(client.AdministratorEmail)[0].Text);
    }

    [Fact]
    public async Task Every_mistake_in_an_invoice_is_named()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();

        var problem = await ApiTests.ReadProblemAsync(
            await superAdmin.PostAsJsonAsync(
                Invoices,
                new { organizationId = 999999, currencyCode = "KEX", paymentDays = -1, lines = new object[] { new { description = "Fine", unitPrice = 1 }, new { quantity = 0, unitPrice = 1.005 } } },
                Cancellation),
            HttpStatusCode.BadRequest);

        Assert.Equal(
            ["currencyCode", "lines[1].description", "lines[1].quantity", "lines[1].unitPrice", "organizationId", "paymentDays"],
            problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        var client = await host.AddOrganizationAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await superAdmin.PostAsJsonAsync(Invoices, new { organizationId = client.Id, lines = Array.Empty<object>() }, Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Invoices_can_be_listed_by_client_and_only_the_super_admin_sees_them()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var client = await host.AddOrganizationAsync();
        var invoice = await CreateAsync(superAdmin, client.Id);
        await CreateAsync(superAdmin, (await host.AddOrganizationAsync()).Id);

        var found = await superAdmin.GetFromJsonAsync<JsonElement>($"{Invoices}?organizationId={client.Id}&status=Draft", Cancellation);
        Assert.Equal(invoice.GetProperty("id").GetGuid(), Assert.Single(found.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        foreach (var other in new[] { client.Administrator, (await host.AddTeamMemberAsync()).Client })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(Invoices, Cancellation)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(other, invoice, "send")).StatusCode);
        }
    }

    private List<OutgoingMessage> MessagesTo(string email) =>
        [.. host.Services.GetRequiredService<RecordedMessages>().All.Where(message => message.To == email)];

    private static async Task<JsonElement> CreateAsync(HttpClient superAdmin, int organizationId, params object[] lines)
    {
        var response = await superAdmin.PostAsJsonAsync(
            Invoices, new { organizationId, lines = lines.Length > 0 ? lines : [new { description = "Platform fee", unitPrice = 1000 }] }, Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ApiHost.ReadAsync(response);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, JsonElement invoice, string action, object? body = null) =>
        client.PostAsync($"{Invoices}/{invoice.GetProperty("id").GetGuid()}/{action}", body is null ? null : JsonContent.Create(body), Cancellation);

    private static async Task ExpectConflictAsync(HttpResponseMessage response, string code) =>
        Assert.Equal(code, Text(await ApiTests.ReadProblemAsync(response, HttpStatusCode.Conflict), "code"));

    private static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();
}
