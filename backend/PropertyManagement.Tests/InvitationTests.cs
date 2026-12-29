using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PropertyManagement.Tests;

public sealed class InvitationTests(ApiHost host) : IClassFixture<ApiHost>, IDisposable
{
    private const string NewPassword = "my own new password";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => host.Clock.Offset = TimeSpan.Zero;

    [Fact]
    public async Task A_client_invited_with_only_an_email_sets_up_everything_and_runs_their_organization()
    {
        var member = await host.AddTeamMemberAsync();
        var email = ApiHost.NewEmail();
        var token = await host.InviteAsync(member.Client, "organizations", email);

        var details = await FindAsync(token);
        Assert.Equal(("Client", "Email", email, "New", true), (Text(details, "kind"), Text(details, "channel"), Text(details, "sentTo"), Text(details, "account"), details.GetProperty("needsOrganizationDetails").GetBoolean()));
        await ExpectInvalidAsync(new { token }, "firstName", "lastName", "mobileNumber", "organizationName", "organizationType", "password");
        Assert.Equal(HttpStatusCode.NoContent, (await host.AcceptAsync(new
        {
            token, firstName = "Test", lastName = "Client", mobileNumber = ApiHost.NewMobile(), password = NewPassword, organizationName = "Test Rentals", organizationType = "PropertyManager",
        })).StatusCode);

        var client = await host.SignInAsAsync(email, NewPassword);
        var profile = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation);
        Assert.Equal(("Test Rentals", false), (Text(profile.GetProperty("organization"), "name"), profile.GetProperty("mustChangePassword").GetBoolean()));
        Assert.Equal("KES", Text(await client.GetFromJsonAsync<JsonElement>("/api/v1/organization-settings", Cancellation), "currencyCode"));
        await host.AddUserAsync(client, "Caretaker");
        await ExpectNoLongerValidAsync(token);
    }

    [Fact]
    public async Task Staff_invited_by_text_fill_in_their_email_and_get_the_chosen_role()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var (email, mobile) = (ApiHost.NewEmail(), ApiHost.NewMobile());
        var role = await ApiHost.GetRoleIdAsync(administrator, "Caretaker");
        var local = "0" + mobile["+254".Length..];
        Assert.True((await administrator.PostAsJsonAsync("/api/v1/users/invitations", new { emailOrMobile = local, roleIds = new[] { role } }, Cancellation)).IsSuccessStatusCode);
        var token = host.GetInvitationToken(mobile);

        var details = await FindAsync(token);
        Assert.Equal(("Sms", mobile), (Text(details, "channel"), Text(details, "sentTo")));
        await ExpectInvalidAsync(new { token, firstName = "Test", lastName = "Staff", password = NewPassword }, "email");
        Assert.True((await host.AcceptAsync(new { token, firstName = "Test", lastName = "Staff", email, password = NewPassword })).IsSuccessStatusCode);

        var client = await host.SignInAsAsync(local, NewPassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/properties", Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/parties", Cancellation)).StatusCode);
    }

    [Fact]
    public async Task An_invited_team_member_can_onboard_clients()
    {
        var email = ApiHost.NewEmail();
        var token = await host.InviteAsync(await host.SignInAsSuperAdminAsync(), "platform-team", email);
        await host.AcceptAsync(new { token, firstName = "Team", lastName = "Member", mobileNumber = ApiHost.NewMobile(), password = NewPassword });

        await host.InviteAsync(await host.SignInAsAsync(email, NewPassword), "organizations", ApiHost.NewEmail());
    }

    [Fact]
    public async Task Expired_voided_replaced_and_altered_invitations_do_not_work()
    {
        var team = (await host.AddTeamMemberAsync()).Client;
        var email = ApiHost.NewEmail();

        var replaced = await host.InviteAsync(team, "organizations", email);
        var current = await host.InviteAsync(team, "organizations", email);
        await ExpectNoLongerValidAsync(replaced);
        await ExpectNoLongerValidAsync(current[..^2] + (current.EndsWith("AA") ? "BB" : "AA"));
        await ExpectNoLongerValidAsync(null);
        await ExpectNoLongerValidAsync("made.up");

        host.Clock.Offset = TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1);
        await ExpectNoLongerValidAsync(current);
        host.Clock.Offset = TimeSpan.Zero;
        Assert.Equal(email, Text(await FindAsync(current), "sentTo"));

        var open = (await team.GetFromJsonAsync<JsonElement>("/api/v1/organizations/invitations", Cancellation)).EnumerateArray().Single(invitation => Text(invitation, "sentTo") == email);
        Assert.Equal(HttpStatusCode.OK, (await VoidAsync(team, "organizations", open, "Wrong address")).StatusCode);
        await ExpectNoLongerValidAsync(current);
        Assert.DoesNotContain(email, await team.GetStringAsync("/api/v1/organizations/invitations", Cancellation));
        var kept = (await team.GetFromJsonAsync<JsonElement>("/api/v1/organizations/invitations?includeVoided=true", Cancellation)).EnumerateArray().Single(invitation => Text(invitation, "sentTo") == email);
        Assert.Equal("Wrong address", Text(kept.GetProperty("voided"), "reason"));
    }

    [Fact]
    public async Task Someone_who_set_up_an_account_in_another_persons_name_loses_it_when_that_person_is_invited()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        var account = await host.AddUserAsync(first.Administrator, "Viewer");
        var knownToOthers = ApiHost.Changed(ApiHost.Password);
        var token = await host.InviteAsync(second.Administrator, "users", account.Email, await ApiHost.GetRoleIdAsync(second.Administrator, "Administrator"));

        Assert.Equal("Unconfirmed", Text(await FindAsync(token), "account"));
        await ExpectInvalidAsync(new { token, existingPassword = knownToOthers, password = knownToOthers }, "password");
        Assert.True((await host.AcceptAsync(new { token, existingPassword = knownToOthers, password = NewPassword })).IsSuccessStatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await account.Client.GetAsync("/api/v1/auth/me", Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.PostSignInAsync(account.Email, knownToOthers)).StatusCode);
        var profile = await (await host.SignInAsAsync(account.Email, NewPassword)).GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation);
        Assert.Equal(2, profile.GetProperty("organizations").GetArrayLength());
    }

    [Fact]
    public async Task The_owner_of_a_mistyped_email_cannot_take_over_the_account_it_was_typed_into()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        var mistyped = await host.AddUserAsync(first.Administrator, "Administrator");
        var token = await host.InviteAsync(second.Administrator, "users", mistyped.Email, await ApiHost.GetRoleIdAsync(second.Administrator, "Viewer"));

        await ExpectInvalidAsync(new { token, firstName = "Other", lastName = "Person", mobileNumber = ApiHost.NewMobile(), password = NewPassword }, "existingPassword");
        for (var guess = 0; guess < 5; guess++)
        {
            await ExpectInvalidAsync(new { token, existingPassword = "guess " + guess, password = NewPassword }, "existingPassword");
        }

        // Guessing locks the account, just as it does when signing in.
        await ExpectInvalidAsync(new { token, existingPassword = ApiHost.Changed(ApiHost.Password), password = NewPassword }, "existingPassword");
        Assert.Equal(HttpStatusCode.OK, (await mistyped.Client.GetAsync("/api/v1/auth/me", Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Someone_confirmed_by_email_only_enters_their_password_when_invited_by_text()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        var person = await host.AddInvitedUserAsync(first.Administrator, "Viewer");
        var token = await host.InviteAsync(second.Administrator, "users", person.Mobile, await ApiHost.GetRoleIdAsync(second.Administrator, "Viewer"));

        Assert.Equal("ConfirmedElsewhere", Text(await FindAsync(token), "account"));
        await ExpectInvalidAsync(new { token }, "existingPassword");
        Assert.True((await host.AcceptAsync(new { token, existingPassword = ApiHost.Password })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.PostSignInAsync(person.Email, ApiHost.Password)).StatusCode);
    }

    [Fact]
    public async Task An_email_or_mobile_number_that_belongs_to_someone_else_cannot_be_claimed()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var other = await host.AddInvitedUserAsync(administrator, "Viewer");
        var role = await ApiHost.GetRoleIdAsync(administrator, "Viewer");

        var byText = await host.InviteAsync(administrator, "users", ApiHost.NewMobile(), role);
        await ExpectInvalidAsync(new { token = byText, firstName = "X", lastName = "Y", email = other.Email, password = NewPassword }, "email");
        var byEmail = await host.InviteAsync(administrator, "users", ApiHost.NewEmail(), role);
        await ExpectInvalidAsync(new { token = byEmail, firstName = "X", lastName = "Y", mobileNumber = other.Mobile, password = NewPassword }, "mobileNumber");
    }

    [Fact]
    public async Task After_an_administrator_resets_a_password_the_account_must_be_confirmed_again()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        var person = await host.AddInvitedUserAsync(first.Administrator, "Viewer");
        await first.Administrator.PostAsJsonAsync($"/api/v1/users/{person.Id}/reset-password", new { newPassword = ApiHost.Password }, Cancellation);

        var added = await second.Administrator.PostAsJsonAsync(
            "/api/v1/users",
            new { firstName = "X", lastName = "Y", email = person.Email, mobileNumber = person.Mobile, roleIds = new[] { await ApiHost.GetRoleIdAsync(second.Administrator, "Viewer") } },
            Cancellation);

        Assert.Equal("user.invitation_needed", Text(await ApiHost.ReadAsync(added), "code"));
    }

    [Fact]
    public async Task Invitations_follow_the_same_limits_as_adding_users()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        await first.Administrator.PostAsJsonAsync("/api/v1/roles", new { name = "Helpdesk", permissions = new[] { "users.manage" } }, Cancellation);
        var helpdesk = await host.AddUserAsync(first.Administrator, "Helpdesk");
        var administratorRole = await ApiHost.GetRoleIdAsync(first.Administrator, "Administrator");
        async Task<HttpResponseMessage> Invite(HttpClient client, string to, params Guid[] roleIds) =>
            await client.PostAsJsonAsync("/api/v1/users/invitations", new { emailOrMobile = to, roleIds }, Cancellation);

        Assert.Equal(HttpStatusCode.Forbidden, (await Invite(helpdesk.Client, ApiHost.NewEmail(), administratorRole)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite(first.Administrator, ApiHost.NewEmail())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite(second.Administrator, ApiHost.NewEmail(), administratorRole)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite(first.Administrator, "not a contact", administratorRole)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(first.Administrator, helpdesk.Email, administratorRole)).StatusCode);

        var sent = await ApiHost.ReadAsync(await Invite(first.Administrator, ApiHost.NewEmail(), administratorRole));
        Assert.Equal(0, (await second.Administrator.GetFromJsonAsync<JsonElement>("/api/v1/users/invitations", Cancellation)).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await VoidAsync(second.Administrator, "users", sent, "No")).StatusCode);
    }

    [Fact]
    public async Task A_suspended_organizations_invitations_stop_working()
    {
        var organization = await host.AddOrganizationAsync();
        var token = await host.InviteAsync(organization.Administrator, "users", ApiHost.NewEmail(), await ApiHost.GetRoleIdAsync(organization.Administrator, "Viewer"));

        await (await host.SignInAsSuperAdminAsync()).PostAsync($"/api/v1/organizations/{organization.Id}/suspend", null, Cancellation);

        await ExpectNoLongerValidAsync(token);
    }

    private static Task<HttpResponseMessage> VoidAsync(HttpClient client, string kind, JsonElement invitation, string reason) =>
        client.PostAsJsonAsync($"/api/v1/{kind}/invitations/{invitation.GetProperty("id").GetGuid()}/void", new { reason }, Cancellation);

    private async Task<JsonElement> FindAsync(string token)
    {
        var response = await host.CreateApiClient().PostAsJsonAsync("/api/v1/invitations/find", new { token }, Cancellation);
        response.EnsureSuccessStatusCode();
        return await ApiHost.ReadAsync(response);
    }

    private async Task ExpectNoLongerValidAsync(string? token)
    {
        var find = await host.CreateApiClient().PostAsJsonAsync("/api/v1/invitations/find", new { token }, Cancellation);
        Assert.Equal("invitation.no_longer_valid", Text(await ApiTests.ReadProblemAsync(find, HttpStatusCode.NotFound), "code"));
        Assert.Equal("invitation.no_longer_valid", Text(await ApiTests.ReadProblemAsync(await host.AcceptAsync(new { token }), HttpStatusCode.NotFound), "code"));
    }

    private async Task ExpectInvalidAsync(object request, params string[] fields)
    {
        var problem = await ApiTests.ReadProblemAsync(await host.AcceptAsync(request), HttpStatusCode.BadRequest);
        Assert.Equal(fields.Order(), problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order());
    }

    private static string? Text(JsonElement element, string property) => element.GetProperty(property).GetString();
}
