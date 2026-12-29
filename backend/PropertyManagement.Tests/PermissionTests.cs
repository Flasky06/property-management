using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using PropertyManagement.Controllers;

namespace PropertyManagement.Tests;

public sealed class PermissionTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static IEnumerable<(string Name, MethodInfo Method, HttpMethodAttribute Http)> Actions =>
        from type in typeof(ApiController).Assembly.GetTypes()
        where typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract
        from method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
        from http in method.GetCustomAttributes<HttpMethodAttribute>()
        select ($"{type.Name}.{method.Name}", method, http);

    [Fact]
    public void Only_these_actions_are_open_to_everyone()
    {
        var open = Actions.Where(action => action.Method.IsDefined(typeof(AllowAnonymousAttribute))
            || action.Method.ReflectedType!.IsDefined(typeof(AllowAnonymousAttribute)));

        Assert.Equal(
            ["AuthController.Refresh", "AuthController.SignIn", "AuthController.SignOut", "ReceivedInvitationsController.Accept", "ReceivedInvitationsController.Find", "SystemStatusController.Get"],
            open.Select(action => action.Name).Order());
    }

    [Fact]
    public void Every_other_action_names_a_permission_and_viewing_is_never_enough_to_change_something()
    {
        foreach (var (name, method, http) in Actions.Where(action => action.Method.ReflectedType!.Name is not ("AuthController" or "ReceivedInvitationsController" or "SystemStatusController")))
        {
            var policies = method.GetCustomAttributes<AuthorizeAttribute>()
                .Concat(method.ReflectedType!.GetCustomAttributes<AuthorizeAttribute>())
                .Select(attribute => attribute.Policy)
                .OfType<string>()
                .ToList();

            Assert.True(policies.Count > 0, $"{name} has no permission");
            Assert.True(
                http.HttpMethods.Contains("GET") || policies.Exists(policy => !policy.EndsWith(".view")),
                $"{name} changes something with only {string.Join(", ", policies)}");
        }
    }

    [Fact]
    public async Task Without_signing_in_every_documented_endpoint_that_needs_it_answers_401()
    {
        var client = host.CreateApiClient();
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Cancellation);
        var checkedCount = 0;

        foreach (var path in document.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject().Where(operation => operation.Value.TryGetProperty("security", out _)))
            {
                var url = path.Name.Replace("{role}", "Tenant").Replace("{organizationId}", "1");
                url = System.Text.RegularExpressions.Regex.Replace(url, "{[^}]+}", Guid.NewGuid().ToString());
                var request = new HttpRequestMessage(new HttpMethod(operation.Name.ToUpperInvariant()), url);
                if (operation.Name != "get")
                {
                    request.Content = JsonContent.Create(new { });
                }

                var response = await client.SendAsync(request, Cancellation);
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{operation.Name} {path.Name} answered {response.StatusCode}");
                checkedCount++;
            }
        }

        Assert.Equal(Actions.Count() - 6, checkedCount);
    }

    [Fact]
    public async Task Standard_roles_allow_what_they_say()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var viewer = await host.AddUserAsync(administrator, "Viewer");
        var caretaker = await host.AddUserAsync(administrator, "Caretaker");
        var manager = await host.AddUserAsync(administrator, "Property Manager");

        Assert.Equal(HttpStatusCode.OK, await GetAsync(viewer.Client, "/api/v1/parties"));
        Assert.Equal(HttpStatusCode.Forbidden, await AddPropertyAsync(viewer.Client));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(caretaker.Client, "/api/v1/properties"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(caretaker.Client, "/api/v1/parties"));
        Assert.Equal(HttpStatusCode.Created, await AddPropertyAsync(manager.Client));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(manager.Client, "/api/v1/users"));
    }

    [Fact]
    public async Task Only_people_who_may_see_leases_can_see_who_rents_a_room_or_open_the_signed_copy()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var caretaker = (await host.AddUserAsync(administrator, "Caretaker")).Client;
        var viewer = (await host.AddUserAsync(administrator, "Viewer")).Client;
        var kinds = await administrator.GetFromJsonAsync<JsonElement>("/api/v1/unit-kinds", Cancellation);
        var charges = await administrator.GetFromJsonAsync<JsonElement>("/api/v1/charge-types", Cancellation);
        var rent = charges.EnumerateArray().Single(charge => charge.GetProperty("code").GetString() == "BASE_RENT").GetProperty("id").GetGuid();
        var property = await CreateAsync(administrator, "/api/v1/properties", ApiTests.NewProperty("P1"));
        var category = await CreateAsync(administrator, $"/api/v1/properties/{property}/unit-categories", new { name = "Flats", unitKindId = kinds[0].GetProperty("id").GetGuid(), lettingMode = "WholeUnit" });
        var unit = await CreateAsync(administrator, $"/api/v1/properties/{property}/units", new { unitCategoryId = category, unitNumber = "Mango House" });
        var tenant = await CreateAsync(administrator, "/api/v1/parties/individuals", new { firstName = "Test", lastName = "Tenant", email = ApiHost.NewEmail(), mobileNumber = ApiHost.NewMobile(), nationalityCode = "KE", gender = "Female", dateOfBirth = "1990-01-01", idDocumentType = "NationalId", idDocumentNumber = "TEST-1", roles = new[] { "Tenant" } });
        object request = new { units = new[] { new { unitId = unit } }, tenantIds = new[] { tenant }, startsOn = "2020-01-01", dueDay = 5, charges = new[] { new { chargeTypeId = rent, amount = 15000, everyMonths = 1 } } };

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/v1/leases", request, Cancellation)).StatusCode);
        var lease = await CreateAsync(administrator, "/api/v1/leases", request);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/v1/leases/{lease}/signed", new { }, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await administrator.PostAsJsonAsync($"/api/v1/leases/{lease}/signed", new { }, Cancellation)).StatusCode);
        using var signedCopy = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.7\n%%EOF"u8.ToArray()), "file", "signed.pdf" } };
        Assert.Equal(HttpStatusCode.Created, (await administrator.PostAsync($"/api/v1/leases/{lease}/documents", signedCopy, Cancellation)).StatusCode);

        string[] addresses = ["/api/v1/leases", $"/api/v1/leases/{lease}", $"/api/v1/leases/{lease}/documents", $"/api/v1/properties/{property}/occupancy"];
        foreach (var address in addresses)
        {
            Assert.Equal((address, HttpStatusCode.Forbidden, HttpStatusCode.OK), (address, await GetAsync(caretaker, address), await GetAsync(viewer, address)));
        }

        var room = (await viewer.GetFromJsonAsync<JsonElement>($"/api/v1/properties/{property}/occupancy", Cancellation)).GetProperty("rooms")[0];
        Assert.Equal(("Mango House", "Test Tenant"), (room.GetProperty("name").GetString(), room.GetProperty("tenants")[0].GetString()));
    }

    [Fact]
    public async Task A_caretaker_can_enter_a_meter_reading_but_a_viewer_can_only_see_the_bill()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var caretaker = await host.AddUserAsync(administrator, "Caretaker");
        var viewer = await host.AddUserAsync(administrator, "Viewer");
        var kinds = await administrator.GetFromJsonAsync<JsonElement>("/api/v1/unit-kinds", Cancellation);
        var charges = await administrator.GetFromJsonAsync<JsonElement>("/api/v1/charge-types", Cancellation);
        var water = charges.EnumerateArray().Single(charge => charge.GetProperty("code").GetString() == "WATER").GetProperty("id").GetGuid();
        var property = await CreateAsync(administrator, "/api/v1/properties", ApiTests.NewProperty("P1"));
        var category = await CreateAsync(administrator, $"/api/v1/properties/{property}/unit-categories", new { name = "Flats", unitKindId = kinds[0].GetProperty("id").GetGuid(), lettingMode = "WholeUnit" });
        var unit = await CreateAsync(administrator, $"/api/v1/properties/{property}/units", new { unitCategoryId = category, unitNumber = "A1" });
        await CreateAsync(administrator, $"/api/v1/units/{unit}/prices", new { chargeTypeId = water, amount = 20, effectiveFrom = "2020-01-01" });
        object Reading(int previousReading, int reading) => new { chargeTypeId = water, month = "2020-01-01", previousReading, reading };

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Client.PostAsJsonAsync($"/api/v1/units/{unit}/utility-bills", Reading(100, 110), Cancellation)).StatusCode);
        var bill = await CreateAsync(caretaker.Client, $"/api/v1/units/{unit}/utility-bills", Reading(100, 110));

        var seen = (await viewer.Client.GetFromJsonAsync<JsonElement>($"/api/v1/utility-bills?unitId={unit}&month=2020-01-31", Cancellation)).GetProperty("items")[0];
        Assert.Equal((bill, 10m, 20m, 200m), (seen.GetProperty("id").GetGuid(), seen.GetProperty("used").GetDecimal(), seen.GetProperty("pricePerUnit").GetDecimal(), seen.GetProperty("total").GetDecimal()));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Client.PostAsJsonAsync($"/api/v1/utility-bills/{bill}/void", new { reason = "Mistake" }, Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Changing_a_role_or_removing_access_acts_on_the_next_request()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var user = await host.AddUserAsync(administrator, "Viewer");
        var roleId = await ApiHost.GetRoleIdAsync(administrator, "Viewer");

        await administrator.PutAsJsonAsync($"/api/v1/roles/{roleId}", new { name = "Viewer", permissions = new[] { "properties.view" } }, Cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(user.Client, "/api/v1/parties"));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(user.Client, "/api/v1/properties"));

        await administrator.PostAsync($"/api/v1/users/{user.Id}/deactivate", null, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(user.Client, "/api/v1/properties"));
    }

    [Fact]
    public async Task Nobody_can_give_out_or_take_over_more_access_than_they_have()
    {
        var organization = await host.AddOrganizationAsync();
        var administrator = organization.Administrator;
        await administrator.PostAsJsonAsync("/api/v1/roles", new { name = "Helpdesk", permissions = new[] { "users.manage" } }, Cancellation);
        var helpdesk = await host.AddUserAsync(administrator, "Helpdesk");
        var administratorRole = await ApiHost.GetRoleIdAsync(administrator, "Administrator");
        var administratorId = (await administrator.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation)).GetProperty("userId").GetGuid();

        HttpResponseMessage[] attempts =
        [
            await helpdesk.Client.PutAsJsonAsync($"/api/v1/users/{helpdesk.Id}/roles", new { roleIds = new[] { administratorRole } }, Cancellation),
            await helpdesk.Client.PostAsJsonAsync("/api/v1/users", new { email = ApiHost.NewEmail(), firstName = "X", lastName = "Y", mobileNumber = ApiHost.NewMobile(), initialPassword = ApiHost.Password, roleIds = new[] { administratorRole } }, Cancellation),
            await helpdesk.Client.PostAsJsonAsync("/api/v1/roles", new { name = "Mine", permissions = new[] { "properties.manage" } }, Cancellation),
            await helpdesk.Client.PostAsJsonAsync($"/api/v1/users/{administratorId}/reset-password", new { newPassword = ApiHost.Password }, Cancellation),
            await helpdesk.Client.PostAsync($"/api/v1/users/{administratorId}/deactivate", null, Cancellation),
        ];

        Assert.All(attempts, attempt => Assert.Equal(HttpStatusCode.Forbidden, attempt.StatusCode));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(administrator, "/api/v1/users"));
    }

    [Fact]
    public async Task The_last_administrator_cannot_be_removed()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var ownId = (await administrator.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation)).GetProperty("userId").GetGuid();
        var viewerRole = await ApiHost.GetRoleIdAsync(administrator, "Viewer");

        Assert.Equal("user.last_administrator", await CodeAsync(await administrator.PostAsync($"/api/v1/users/{ownId}/deactivate", null, Cancellation)));
        Assert.Equal("user.last_administrator", await CodeAsync(await administrator.PutAsJsonAsync($"/api/v1/users/{ownId}/roles", new { roleIds = new[] { viewerRole } }, Cancellation)));

        await host.AddUserAsync(administrator, "Administrator");
        Assert.True((await administrator.PutAsJsonAsync($"/api/v1/users/{ownId}/roles", new { roleIds = new[] { viewerRole } }, Cancellation)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Organizations_cannot_see_or_change_each_others_records()
    {
        var first = (await host.AddOrganizationAsync()).Administrator;
        var second = (await host.AddOrganizationAsync()).Administrator;
        var property = await CreateAsync(first, "/api/v1/properties", ApiTests.NewProperty("P1"));
        var kind = (await first.GetFromJsonAsync<JsonElement>("/api/v1/unit-kinds", Cancellation))[0].GetProperty("id").GetGuid();
        var category = await CreateAsync(first, $"/api/v1/properties/{property}/unit-categories", new { name = "Flats", unitKindId = kind, lettingMode = "WholeUnit" });
        var unit = await CreateAsync(first, $"/api/v1/properties/{property}/units", new { unitCategoryId = category, unitNumber = "A1" });
        var party = await CreateAsync(first, "/api/v1/parties/individuals", new { firstName = "Test", lastName = "Person" });
        var user = await host.AddUserAsync(first, "Viewer");

        foreach (var path in new[] { $"properties/{property}", $"properties/{property}/units", $"unit-categories/{category}", $"units/{unit}", $"units/{unit}/prices", $"parties/{party}" })
        {
            Assert.Equal(HttpStatusCode.OK, await GetAsync(first, "/api/v1/" + path));
            Assert.Equal(HttpStatusCode.NotFound, await GetAsync(second, "/api/v1/" + path));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await second.PostAsync($"/api/v1/parties/{party}/archive", null, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await second.PutAsJsonAsync($"/api/v1/units/{unit}/status", new { status = "Retired" }, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await second.PostAsync($"/api/v1/users/{user.Id}/deactivate", null, Cancellation)).StatusCode);
        Assert.Equal(0, (await second.GetFromJsonAsync<JsonElement>("/api/v1/parties", Cancellation)).GetProperty("totalCount").GetInt32());
        Assert.Equal(1, (await second.GetFromJsonAsync<JsonElement>("/api/v1/users", Cancellation)).GetArrayLength());

        // Another organization's records cannot be linked to either.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await second.PostAsJsonAsync($"/api/v1/properties/{await CreateAsync(second, "/api/v1/properties", ApiTests.NewProperty("P1"))}/unit-categories", new { name = "X", unitKindId = kind, lettingMode = "WholeUnit" }, Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Someone_in_two_organizations_chooses_one_and_can_switch()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        var outsider = await host.AddOrganizationAsync();
        var person = await host.AddInvitedUserAsync(first.Administrator, "Property Manager");
        var token = await host.InviteAsync(second.Administrator, "users", person.Email, await ApiHost.GetRoleIdAsync(second.Administrator, "Viewer"));
        Assert.True((await host.AcceptAsync(new { token })).IsSuccessStatusCode);
        var client = await host.SignInAsAsync(person.Email, ApiHost.Password);

        var profile = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("organization").ValueKind);
        Assert.Equal(2, profile.GetProperty("organizations").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(client, "/api/v1/properties"));

        Assert.Equal(HttpStatusCode.NotFound, (await SwitchAsync(client, outsider.Id)).StatusCode);
        var inFirst = host.CreateApiClient((await ApiHost.ReadAsync(await SwitchAsync(client, first.Id))).GetProperty("accessToken").GetString());
        await CreateAsync(inFirst, "/api/v1/properties", ApiTests.NewProperty("P1"));
        var inSecond = host.CreateApiClient((await ApiHost.ReadAsync(await SwitchAsync(client, second.Id))).GetProperty("accessToken").GetString());
        Assert.Equal(0, (await inSecond.GetFromJsonAsync<JsonElement>("/api/v1/properties", Cancellation)).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task An_administrator_cannot_reset_the_password_of_someone_who_also_works_elsewhere()
    {
        var first = await host.AddOrganizationAsync();
        var second = await host.AddOrganizationAsync();
        var shared = await host.AddInvitedUserAsync(first.Administrator, "Viewer");
        var added = await second.Administrator.PostAsJsonAsync(
            "/api/v1/users", new { email = shared.Email, firstName = "X", lastName = "Y", mobileNumber = shared.Mobile, roleIds = new[] { await ApiHost.GetRoleIdAsync(second.Administrator, "Viewer") } }, Cancellation);

        var response = await ApiHost.ReadAsync(added);
        Assert.True(response.GetProperty("hadAccount").GetBoolean());
        Assert.Equal("Test Middle User", response.GetProperty("user").GetProperty("fullName").GetString());
        Assert.Equal(
            "user.account_is_shared",
            await CodeAsync(await second.Administrator.PostAsJsonAsync($"/api/v1/users/{shared.Id}/reset-password", new { newPassword = ApiHost.Password }, Cancellation)));
    }

    [Fact]
    public async Task Adding_someone_with_an_account_needs_both_their_email_and_mobile_number()
    {
        var first = (await host.AddOrganizationAsync()).Administrator;
        var second = (await host.AddOrganizationAsync()).Administrator;
        var user = await host.AddUserAsync(first, "Viewer");
        var other = await host.AddUserAsync(first, "Viewer");
        var roleIds = new[] { await ApiHost.GetRoleIdAsync(second, "Viewer") };

        foreach (var (email, mobile) in new[] { (user.Email, ApiHost.NewMobile()), (ApiHost.NewEmail(), user.Mobile), (user.Email, other.Mobile) })
        {
            var response = await second.PostAsJsonAsync(
                "/api/v1/users", new { email, firstName = "X", lastName = "Y", mobileNumber = mobile, initialPassword = ApiHost.Password, roleIds }, Cancellation);
            Assert.Equal("user.details_do_not_match", await CodeAsync(response));
        }

        // Even with both, an account that someone else set up needs an invitation.
        Assert.Equal("user.invitation_needed", await CodeAsync(await second.PostAsJsonAsync(
            "/api/v1/users", new { email = user.Email, firstName = "X", lastName = "Y", mobileNumber = user.Mobile, roleIds }, Cancellation)));
        Assert.Equal(1, (await second.GetFromJsonAsync<JsonElement>("/api/v1/users", Cancellation)).GetArrayLength());
    }

    [Fact]
    public async Task A_user_needs_a_first_and_last_name_email_and_mobile_number()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;

        var problem = await ApiTests.ReadProblemAsync(
            await administrator.PostAsJsonAsync("/api/v1/users", new { initialPassword = ApiHost.Password, roleIds = new[] { await ApiHost.GetRoleIdAsync(administrator, "Viewer") } }, Cancellation),
            HttpStatusCode.BadRequest);

        Assert.Equal(["email", "firstName", "lastName", "mobileNumber"], problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order());
    }

    [Fact]
    public async Task Each_organization_sets_its_own_currency_and_saved_prices_keep_theirs()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var other = (await host.AddOrganizationAsync()).Administrator;
        var viewer = await host.AddUserAsync(administrator, "Viewer");
        var kinds = await administrator.GetFromJsonAsync<JsonElement>("/api/v1/unit-kinds", Cancellation);
        var charges = await administrator.GetFromJsonAsync<JsonElement>("/api/v1/charge-types", Cancellation);
        var rent = charges.EnumerateArray().Single(charge => charge.GetProperty("category").GetString() == "BaseRent").GetProperty("id").GetGuid();
        var property = await CreateAsync(administrator, "/api/v1/properties", ApiTests.NewProperty("P1"));
        var category = await CreateAsync(administrator, $"/api/v1/properties/{property}/unit-categories", new { name = "Flats", unitKindId = kinds[0].GetProperty("id").GetGuid(), lettingMode = "WholeUnit" });
        Task<Guid> SetRentAsync(string from) => CreateAsync(
            administrator, $"/api/v1/unit-categories/{category}/prices", new { chargeTypeId = rent, amount = 100, intervalCount = 1, intervalUnit = "Month", effectiveFrom = from });
        const string Settings = "/api/v1/organization-settings";

        var before = await SetRentAsync("2030-01-01");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Client.PutAsJsonAsync(Settings, new { currencyCode = "USD" }, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await administrator.PutAsJsonAsync(Settings, new { currencyCode = "" }, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await administrator.PutAsJsonAsync(Settings, new { currencyCode = "usd" }, Cancellation)).StatusCode);
        var after = await SetRentAsync("2031-01-01");

        var prices = (await administrator.GetFromJsonAsync<JsonElement>($"/api/v1/unit-categories/{category}/price-history", Cancellation))
            .EnumerateArray().ToDictionary(price => price.GetProperty("id").GetGuid(), price => price.GetProperty("currencyCode").GetString());
        Assert.Equal(("KES", "USD"), (prices[before], prices[after]));
        Assert.Equal("KES", (await other.GetFromJsonAsync<JsonElement>(Settings, Cancellation)).GetProperty("currencyCode").GetString());
    }

    [Fact]
    public async Task A_team_member_onboards_a_client_who_then_adds_their_own_staff()
    {
        var member = await host.AddTeamMemberAsync();

        var client = await host.AddOrganizationAsync(onboardedBy: member.Client, type: "PropertyManager");
        var staff = await host.AddUserAsync(client.Administrator, "Caretaker");

        Assert.Equal(HttpStatusCode.OK, await GetAsync(staff.Client, "/api/v1/properties"));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(member.Client, "/api/v1/organizations"));
        foreach (var path in new[] { "properties", "parties", "users", "roles", "platform-team" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(member.Client, "/api/v1/" + path));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.PostAsync($"/api/v1/organizations/{client.Id}/suspend", null, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(client.Administrator, "/api/v1/platform-team"));
    }

    [Fact]
    public async Task Voiding_a_team_member_or_resetting_their_password_acts_at_once()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var member = await host.AddTeamMemberAsync();

        Assert.True((await superAdmin.PostAsJsonAsync($"/api/v1/platform-team/{member.Id}/reset-password", new { newPassword = ApiHost.Password }, Cancellation)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(member.Client, "/api/v1/organizations"));

        var other = await host.AddTeamMemberAsync();
        async Task<HttpStatusCode> VoidAsync(Guid userId) =>
            (await superAdmin.PostAsJsonAsync($"/api/v1/platform-team/{userId}/void", new { reason = "Left the company" }, Cancellation)).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await VoidAsync(other.Id));
        Assert.DoesNotContain(other.Email, await superAdmin.GetStringAsync("/api/v1/platform-team", Cancellation));
        var kept = (await superAdmin.GetFromJsonAsync<JsonElement>("/api/v1/platform-team?includeVoided=true", Cancellation)).EnumerateArray().Single(person => person.GetProperty("id").GetGuid() == other.Id);
        Assert.Equal("Left the company", kept.GetProperty("voided")[0].GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(other.Client, "/api/v1/organizations"));

        var ownId = (await superAdmin.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation)).GetProperty("userId").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, await VoidAsync(ownId));
    }

    [Fact]
    public async Task A_clients_user_cannot_be_put_on_the_platform_team()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var user = await host.AddInvitedUserAsync((await host.AddOrganizationAsync()).Administrator, "Viewer");

        Assert.Equal("team_member.belongs_to_a_client", await CodeAsync(await superAdmin.PostAsJsonAsync(
            "/api/v1/platform-team", new { firstName = "X", lastName = "Y", email = user.Email, mobileNumber = user.Mobile }, Cancellation)));
        Assert.Equal("team_member.belongs_to_a_client", await CodeAsync(await superAdmin.PostAsJsonAsync(
            "/api/v1/platform-team/invitations", new { emailOrMobile = user.Mobile }, Cancellation)));
    }

    [Fact]
    public async Task Resetting_a_users_password_ends_every_session_and_the_old_password()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var user = await host.AddUserAsync(administrator, "Viewer");
        const string Temporary = "a temporary password";

        Assert.True((await administrator.PostAsJsonAsync($"/api/v1/users/{user.Id}/reset-password", new { newPassword = Temporary }, Cancellation)).IsSuccessStatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(user.Client, "/api/v1/properties"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.PostSignInAsync(user.Email, ApiHost.Changed(ApiHost.Password))).StatusCode);
        var again = await host.SignInAsAsync(user.Mobile, Temporary);
        Assert.True((await again.GetFromJsonAsync<JsonElement>("/api/v1/auth/me", Cancellation)).GetProperty("mustChangePassword").GetBoolean());
    }

    [Fact]
    public async Task The_super_admin_sees_how_much_each_client_uses_the_platform_but_only_counts_and_property_names()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var before = await superAdmin.GetFromJsonAsync<JsonElement>("/api/v1/platform-overview", Cancellation);
        var client = await host.AddOrganizationAsync();
        var other = await host.AddOrganizationAsync();
        var administrator = client.Administrator;
        var shared = await host.AddInvitedUserAsync(administrator, "Viewer");
        var token = await host.InviteAsync(other.Administrator, "users", shared.Email, await ApiHost.GetRoleIdAsync(other.Administrator, "Viewer"));
        await host.AcceptAsync(new { token });
        var left = await host.AddUserAsync(administrator, "Viewer");
        await administrator.PostAsync($"/api/v1/users/{left.Id}/deactivate", null, Cancellation);

        var kind = (await administrator.GetFromJsonAsync<JsonElement>("/api/v1/unit-kinds", Cancellation))[0].GetProperty("id").GetGuid();
        List<Guid> properties = [], units = [];
        foreach (var (code, rooms) in new[] { ("P1", 3), ("P2", 1), ("P3", 2) })
        {
            var property = await CreateAsync(administrator, "/api/v1/properties", ApiTests.NewProperty(code));
            var category = await CreateAsync(administrator, $"/api/v1/properties/{property}/unit-categories", new { name = "Rooms", unitKindId = kind, lettingMode = "WholeUnit" });
            for (var room = 1; room <= rooms; room++)
            {
                units.Add(await CreateAsync(administrator, $"/api/v1/properties/{property}/units", new { unitCategoryId = category, unitNumber = "R" + room }));
            }

            properties.Add(property);
        }

        // A retired room and an archived property no longer count.
        Assert.True((await administrator.PutAsJsonAsync($"/api/v1/units/{units[0]}/status", new { status = "Retired" }, Cancellation)).IsSuccessStatusCode);
        Assert.True((await administrator.PostAsync($"/api/v1/properties/{properties[2]}/archive", null, Cancellation)).IsSuccessStatusCode);

        var after = await superAdmin.GetFromJsonAsync<JsonElement>("/api/v1/platform-overview", Cancellation);
        int Added(string name) => after.GetProperty(name).GetInt32() - before.GetProperty(name).GetInt32();
        Assert.Equal((2, 2, 3, 2, 3), (Added("clients"), Added("activeClients"), Added("users"), Added("properties"), Added("rooms")));
        var row = after.GetProperty("clientList").EnumerateArray().Single(entry => entry.GetProperty("id").GetInt32() == client.Id);
        Assert.Equal((2, 2, 3), (row.GetProperty("users").GetInt32(), row.GetProperty("properties").GetInt32(), row.GetProperty("rooms").GetInt32()));

        var listed = await superAdmin.GetFromJsonAsync<JsonElement>($"/api/v1/platform-overview/clients/{client.Id}/properties", Cancellation);
        Assert.Equal([1, 2], listed.EnumerateArray().Select(property => property.GetProperty("rooms").GetInt32()).Order());
        Assert.All(listed.EnumerateArray(), property => Assert.Equal(["name", "rooms"], property.EnumerateObject().Select(field => field.Name)));
        Assert.Equal(HttpStatusCode.NotFound, await GetAsync(superAdmin, "/api/v1/platform-overview/clients/999999/properties"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(administrator, "/api/v1/platform-overview"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync((await host.AddTeamMemberAsync()).Client, "/api/v1/platform-overview"));
    }

    [Fact]
    public async Task The_super_admin_manages_organizations_but_cannot_read_their_data()
    {
        var superAdmin = await host.SignInAsSuperAdminAsync();
        var organization = await host.AddOrganizationAsync();

        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(superAdmin, "/api/v1/properties"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(superAdmin, "/api/v1/parties"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(organization.Administrator, "/api/v1/organizations"));

        await superAdmin.PostAsync($"/api/v1/organizations/{organization.Id}/suspend", null, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(organization.Administrator, "/api/v1/properties"));

        await superAdmin.PostAsync($"/api/v1/organizations/{organization.Id}/reactivate", null, Cancellation);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(organization.Administrator, "/api/v1/properties"));
    }

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string path) => (await client.GetAsync(path, Cancellation)).StatusCode;

    private static async Task<HttpStatusCode> AddPropertyAsync(HttpClient client) =>
        (await client.PostAsJsonAsync("/api/v1/properties", ApiTests.NewProperty("P" + Guid.NewGuid().ToString("N")[..8]), Cancellation)).StatusCode;

    private static async Task<Guid> CreateAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, Cancellation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ApiHost.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> SwitchAsync(HttpClient client, int organizationId) =>
        client.PostAsJsonAsync("/api/v1/auth/switch-organization", new { organizationId }, Cancellation);

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await ApiHost.ReadAsync(response)).GetProperty("code").GetString();
}
