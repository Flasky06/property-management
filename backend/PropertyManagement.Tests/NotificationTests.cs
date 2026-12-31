using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PropertyManagement.Models;
using PropertyManagement.Repositories.InMemory;
using PropertyManagement.Services;

namespace PropertyManagement.Tests;

public sealed class NotificationTests(ApiHost host) : IClassFixture<ApiHost>
{
    private const string Templates = "/api/v1/message-templates";
    private const string Notifications = "/api/v1/notifications";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private RecordedMessages Recorded => host.Services.GetRequiredService<RecordedMessages>();

    [Fact]
    public async Task A_welcome_to_a_property_is_previewed_sent_and_kept_in_the_history()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var (_, _, tenant) = await BillingApiTests.AddLeaseAsync(client, "P1");
        await BillingApiTests.AddLeaseAsync(client, "P2");
        var property = (await client.GetFromJsonAsync<JsonElement>("/api/v1/properties?text=P1", Cancellation)).GetProperty("items")[0].GetProperty("id").GetGuid();
        var template = await CreateTemplateAsync(client, new
        {
            name = "Welcome",
            kind = "Welcome",
            subject = "Welcome to {{propertyName}}",
            emailText = "Dear {{firstName}}, your room is {{unitName}}. Rent is due on day {{ dueDay }}, from {{startDate}}.",
            smsText = "Karibu {{firstName}}. Room {{unitName}}, lease {{leaseNumber}}.",
        });
        object request = new { templateId = template, audience = "Property", propertyId = property, channels = new[] { "Email", "Sms" } };

        var preview = await PreviewAsync(client, request);
        var sent = await SendAsync(client, template, preview, "Property", propertyId: property, channels: ["Email", "Sms"]);

        Assert.Equal((1, 1, 1, 1, false), (Number(preview, "recipients"), Number(preview, "emails"), Number(preview, "texts"), Number(preview, "smsParts"), preview.GetProperty("needsApproval").GetBoolean()));
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var made = await client.GetFromJsonAsync<JsonElement>(sent.Headers.Location, Cancellation);
        Assert.Equal("Released", made.GetProperty("status").GetString());
        var email = made.GetProperty("deliveries").EnumerateArray().Single(delivery => delivery.GetProperty("channel").GetString() == "Email");
        Assert.Equal("Welcome to Test House", email.GetProperty("subject").GetString());
        Assert.Equal("Dear Test, your room is Mango House. Rent is due on day 5, from 1 January 2020.", email.GetProperty("text").GetString());
        Assert.Equal("Recorded", email.GetProperty("status").GetString());
        Assert.Single(Recorded.All, message => message.To == email.GetProperty("to").GetString());

        var history = await client.GetFromJsonAsync<JsonElement>($"{Notifications}?partyId={tenant}", Cancellation);
        Assert.Equal(1, history.GetProperty("totalCount").GetInt32());
        Assert.Equal("Welcome", history.GetProperty("items")[0].GetProperty("templateName").GetString());
        var trail = await (await client.GetAsync("/api/v1/trail?pageSize=100", Cancellation)).Content.ReadAsStringAsync(Cancellation);
        Assert.DoesNotContain("Dear Test", trail);
    }

    [Fact]
    public async Task Wording_is_checked_when_it_is_saved()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;

        var unknown = await RefusedAsync(new { name = "A", kind = "GeneralNotice", smsText = "Pay {{amountDue}} by {{dueDay}}" }, "smsText");
        Assert.Contains("{{amountDue}}, {{dueDay}}", unknown);
        await RefusedAsync(new { name = "A", kind = "GeneralNotice", smsText = "Dear {{firstName}" }, "smsText");
        await RefusedAsync(new { name = "A", kind = "GeneralNotice", emailText = "Hello" }, "subject");
        await RefusedAsync(new { name = "A", kind = "GeneralNotice", subject = "Hello" }, "emailText");
        await RefusedAsync(new { name = "A", kind = "GeneralNotice" }, "emailText");

        var id = await CreateTemplateAsync(client, new { name = "Water", kind = "GeneralNotice", smsText = "No water on Tuesday." });
        var duplicate = await ApiTests.ReadProblemAsync(
            await client.PostAsJsonAsync(Templates, new { name = "water", kind = "GeneralNotice", smsText = "Again" }, Cancellation), HttpStatusCode.Conflict);
        Assert.Equal("message_template.duplicate_name", duplicate.GetProperty("code").GetString());

        (await client.PutAsJsonAsync($"{Templates}/{id}", new { name = "Water", smsText = "No water on Friday.", version = 1 }, Cancellation)).EnsureSuccessStatusCode();
        var stale = await ApiTests.ReadProblemAsync(
            await client.PutAsJsonAsync($"{Templates}/{id}", new { name = "Water", smsText = "Mine", version = 1 }, Cancellation), HttpStatusCode.Conflict);
        Assert.Equal("record.changed", stale.GetProperty("code").GetString());

        async Task<string> RefusedAsync(object template, string field)
        {
            var problem = await ApiTests.ReadProblemAsync(await client.PostAsJsonAsync(Templates, template, Cancellation), HttpStatusCode.BadRequest);
            return problem.GetProperty("errors").GetProperty(field)[0].GetString()!;
        }
    }

    [Fact]
    public async Task Nothing_goes_out_unless_it_is_what_was_previewed_and_it_goes_only_once()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var tenant = await AddTenantAsync(client);
        var template = await CreateTemplateAsync(client, new { name = "Notice", kind = "GeneralNotice", smsText = "Hello {{firstName}} from {{organizationName}}" });
        var preview = await PreviewAsync(client, new { templateId = template, audience = "Party", partyId = tenant, channels = new[] { "Sms" } });

        var unconfirmed = await ApiTests.ReadProblemAsync(
            await client.PostAsJsonAsync(Notifications, new { templateId = template, audience = "Party", partyId = tenant, channels = new[] { "Sms" } }, Cancellation), HttpStatusCode.BadRequest);
        Assert.True(unconfirmed.GetProperty("errors").TryGetProperty("confirmationCode", out _));

        (await client.PutAsJsonAsync($"{Templates}/{template}", new { name = "Notice", smsText = "Changed {{firstName}}" }, Cancellation)).EnsureSuccessStatusCode();
        var stale = await ApiTests.ReadProblemAsync(await SendAsync(client, template, preview, "Party", partyId: tenant), HttpStatusCode.Conflict);
        Assert.Equal("notification.changed_since_preview", stale.GetProperty("code").GetString());

        var fresh = await PreviewAsync(client, new { templateId = template, audience = "Party", partyId = tenant, channels = new[] { "Sms" } });
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var first = await ApiHost.ReadAsync(await SendAsync(client, template, fresh, "Party", partyId: tenant));
        var again = await ApiHost.ReadAsync(await SendAsync(client, template, fresh, "Party", partyId: tenant));

        Assert.Equal(first.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>(Notifications, Cancellation)).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task A_change_of_payment_method_waits_for_a_second_person()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var manager = (await host.AddUserAsync(administrator, "Property Manager")).Client;
        var tenant = await AddTenantAsync(administrator);
        var template = await CreateTemplateAsync(administrator, new { name = "New paybill", kind = "PaymentMethodChange", smsText = "{{firstName}}, pay to 123456 from today." });
        var preview = await PreviewAsync(administrator, new { templateId = template, audience = "Party", partyId = tenant, channels = new[] { "Sms" } });
        var before = Recorded.All.Count(message => message.Text.EndsWith("pay to 123456 from today.", StringComparison.Ordinal));

        var made = await ApiHost.ReadAsync(await SendAsync(administrator, template, preview, "Party", partyId: tenant));
        var address = $"{Notifications}/{made.GetProperty("id").GetGuid()}";
        var own = await ApiTests.ReadProblemAsync(await administrator.PostAsJsonAsync($"{address}/approve", new { }, Cancellation), HttpStatusCode.Forbidden);

        Assert.True(preview.GetProperty("needsApproval").GetBoolean());
        Assert.Equal("AwaitingApproval", made.GetProperty("status").GetString());
        Assert.Equal("Waiting", made.GetProperty("deliveries")[0].GetProperty("status").GetString());
        Assert.Equal("notification.needs_second_person", own.GetProperty("code").GetString());
        Assert.Equal(before, Sent());

        var approved = await ApiHost.ReadAsync(await manager.PostAsJsonAsync($"{address}/approve", new { }, Cancellation));
        Assert.Equal(("Released", "Recorded"), (approved.GetProperty("status").GetString(), approved.GetProperty("deliveries")[0].GetProperty("status").GetString()));
        Assert.Equal(before + 1, Sent());
        await ApiTests.ReadProblemAsync(await manager.PostAsJsonAsync($"{address}/approve", new { }, Cancellation), HttpStatusCode.Conflict);
        await ApiTests.ReadProblemAsync(await manager.PostAsJsonAsync($"{address}/void", new { reason = "Too late" }, Cancellation), HttpStatusCode.Conflict);

        var second = await ApiHost.ReadAsync(await SendAsync(administrator, template, preview, "Party", partyId: tenant));
        var stopped = await ApiHost.ReadAsync(await manager.PostAsJsonAsync($"{Notifications}/{second.GetProperty("id").GetGuid()}/void", new { reason = "Wrong number" }, Cancellation));
        Assert.Equal("Void", stopped.GetProperty("status").GetString());
        await ApiTests.ReadProblemAsync(await manager.PostAsJsonAsync($"{Notifications}/{second.GetProperty("id").GetGuid()}/approve", new { }, Cancellation), HttpStatusCode.Conflict);
        Assert.Equal(before + 1, Sent());

        int Sent() => Recorded.All.Count(message => message.Text.EndsWith("pay to 123456 from today.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_tenants_who_are_still_there_get_it_and_a_field_is_never_left_blank()
    {
        var client = (await host.AddOrganizationAsync()).Administrator;
        var (lease, _, _) = await BillingApiTests.AddLeaseAsync(client, "P1");
        var (_, _, staying) = await BillingApiTests.AddLeaseAsync(client, "P2");
        var yesterday = host.Clock.GetUtcNow().AddDays(-1).ToString("yyyy-MM-dd");
        (await client.PostAsJsonAsync($"/api/v1/leases/{lease}/end", new { lastDay = yesterday }, Cancellation)).EnsureSuccessStatusCode();
        var noLease = await AddTenantAsync(client);
        var template = await CreateTemplateAsync(client, new { name = "Room", kind = "GeneralNotice", smsText = "Room {{unitName}}" });

        var everyone = await PreviewAsync(client, new { templateId = template, audience = "AllTenants", channels = new[] { "Sms" } });
        var missing = await ApiTests.ReadProblemAsync(
            await client.PostAsJsonAsync($"{Notifications}/preview", new { templateId = template, audience = "Party", partyId = noLease, channels = new[] { "Sms" } }, Cancellation), HttpStatusCode.Conflict);
        var noWording = await ApiTests.ReadProblemAsync(
            await client.PostAsJsonAsync($"{Notifications}/preview", new { templateId = template, audience = "AllTenants", channels = new[] { "Email" } }, Cancellation), HttpStatusCode.BadRequest);

        Assert.Equal(1, Number(everyone, "recipients"));
        var stillThere = await client.GetFromJsonAsync<JsonElement>($"/api/v1/parties/{staying}", Cancellation);
        Assert.Equal(stillThere.GetProperty("mobileNumber").GetString(), everyone.GetProperty("samples")[0].GetProperty("to").GetString());
        Assert.Equal("notification.missing_details", missing.GetProperty("code").GetString());
        Assert.Contains("unitName", missing.GetProperty("detail").GetString());
        Assert.True(noWording.GetProperty("errors").TryGetProperty("channels", out _));
    }

    [Fact]
    public async Task Each_organization_sees_only_its_own_and_writing_and_sending_need_their_own_permission()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var viewer = (await host.AddUserAsync(administrator, "Viewer")).Client;
        var caretaker = (await host.AddUserAsync(administrator, "Caretaker")).Client;
        var other = (await host.AddOrganizationAsync()).Administrator;
        var tenant = await AddTenantAsync(administrator);
        object wording = new { name = "Notice", kind = "GeneralNotice", smsText = "Hello" };
        var template = await CreateTemplateAsync(administrator, wording);
        object request = new { templateId = template, audience = "Party", partyId = tenant, channels = new[] { "Sms" } };

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(Templates, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(Notifications, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(Templates, wording, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"{Notifications}/preview", request, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await caretaker.GetAsync(Notifications, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Templates}/{template}", Cancellation)).StatusCode);
        var theirs = await ApiTests.ReadProblemAsync(await other.PostAsJsonAsync($"{Notifications}/preview", request, Cancellation), HttpStatusCode.BadRequest);
        Assert.Equal(["partyId", "templateId"], theirs.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order());
    }

    [Fact]
    public async Task One_message_that_fails_does_not_stop_the_others()
    {
        await using var failing = host.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<IMessageSender, EmailFails>()));
        var client = failing.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        var signedIn = await client.PostAsJsonAsync(
            "/api/v1/auth/sign-in",
            new { emailOrMobile = host.Configuration["DevelopmentAccounts:Administrator:Email"], password = host.Configuration["DevelopmentAccounts:Administrator:Password"] },
            Cancellation);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await ApiHost.ReadAsync(signedIn)).GetProperty("accessToken").GetString());
        var tenant = await AddTenantAsync(client);
        var template = await CreateTemplateAsync(client, new { name = "Both", kind = "GeneralNotice", subject = "Hello", emailText = "Hello", smsText = "Hello" });
        var preview = await PreviewAsync(client, new { templateId = template, audience = "Party", partyId = tenant, channels = new[] { "Email", "Sms" } });

        var sent = await SendAsync(client, template, preview, "Party", partyId: tenant, channels: ["Email", "Sms"]);

        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var statuses = (await ApiHost.ReadAsync(sent)).GetProperty("deliveries").EnumerateArray()
            .ToDictionary(delivery => delivery.GetProperty("channel").GetString()!, delivery => delivery.GetProperty("status").GetString());
        Assert.Equal(("Failed", "Recorded"), (statuses["Email"], statuses["Sms"]));
    }

    [Theory]
    [InlineData('a', 160, 1)]
    [InlineData('a', 161, 2)]
    [InlineData('a', 306, 2)]
    [InlineData('a', 307, 3)]
    [InlineData('€', 80, 1)]
    [InlineData('€', 81, 2)]
    [InlineData('’', 70, 1)]
    [InlineData('’', 71, 2)]
    public void A_long_text_message_counts_as_several(char character, int length, int parts) =>
        Assert.Equal(parts, SmsLength.Parts(new string(character, length)));

    private static int Number(JsonElement element, string name) => element.GetProperty(name).GetInt32();

    private static async Task<Guid> CreateTemplateAsync(HttpClient client, object template)
    {
        var response = await client.PostAsJsonAsync(Templates, template, Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ApiHost.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> AddTenantAsync(HttpClient client)
    {
        var mobileNumber = ApiHost.NewMobile();
        var response = await client.PostAsJsonAsync(
            "/api/v1/parties/individuals",
            new { firstName = "New", lastName = "Tenant", email = ApiHost.NewEmail(), mobileNumber, nationalityCode = "KE", gender = "Female", dateOfBirth = "1990-01-01", idDocumentType = "NationalId", idDocumentNumber = "ID" + mobileNumber[1..], roles = new[] { "Tenant" } },
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await ApiHost.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> PreviewAsync(HttpClient client, object request)
    {
        var response = await client.PostAsJsonAsync($"{Notifications}/preview", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return await ApiHost.ReadAsync(response);
    }

    private static Task<HttpResponseMessage> SendAsync(
        HttpClient client, Guid templateId, JsonElement preview, string audience, Guid? partyId = null, Guid? propertyId = null, string[]? channels = null) =>
        client.PostAsJsonAsync(
            Notifications,
            new { templateId, audience, partyId, propertyId, channels = channels ?? ["Sms"], confirmationCode = preview.GetProperty("confirmationCode").GetString() },
            Cancellation);

    private sealed class EmailFails : IMessageSender
    {
        public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken) =>
            message.Channel == Entities.MessageChannel.Email
                ? throw new InvalidOperationException("The email provider is down.")
                : Task.CompletedTask;
    }
}
