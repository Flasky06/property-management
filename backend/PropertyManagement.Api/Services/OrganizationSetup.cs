using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Creates an organization, whether the platform team fills in its details or the client does.</summary>
public sealed class OrganizationSetup(IOrganizationRepository organizations, IServiceScopeFactory scopes)
{
    private const string DefaultTimeZone = "Africa/Nairobi";

    /// <param name="nameField">What the caller's request calls the name, for messages. The same goes for the type.</param>
    public static Organization Read(
        Validation check, string nameField, string? name, string typeField, OrganizationType? type, string? timeZone, string? currencyCode)
    {
        var organization = new Organization
        {
            Name = check.Required(nameField, name, 200),
            Type = check.RequiredChoice(typeField, type),
            TimeZone = check.Optional("TimeZone", timeZone, 100) ?? DefaultTimeZone,
            CurrencyCode = Currencies.Read(check, "CurrencyCode", currencyCode, whenEmpty: Currencies.Default),
        };
        check.Check(
            TimeZoneInfo.TryFindSystemTimeZoneById(organization.TimeZone, out _), "TimeZone", "Use an IANA time zone name, such as Africa/Nairobi.");
        return organization;
    }

    /// <summary>Saves the organization with its first administrator, standard roles, unit kinds, charges and payment methods.</summary>
    public async Task CreateAsync(Organization organization, Guid administratorId, CancellationToken cancellationToken)
    {
        await organizations.AddAsync(organization, cancellationToken);

        // A scope of its own, because this request is not working inside the new organization.
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentOrganization>().Use(organization);

        var roles = scope.ServiceProvider.GetRequiredService<IRoleRepository>();
        var administratorRole = new Role { OrganizationId = organization.Id, Name = "Administrator", IsAdministrator = true };
        await roles.SaveAsync(administratorRole, cancellationToken);
        foreach (var (name, permissions) in RoleService.Defaults)
        {
            await roles.SaveAsync(
                new Role { OrganizationId = organization.Id, Name = name, Permissions = [.. permissions] }, cancellationToken);
        }

        await scope.ServiceProvider.GetRequiredService<IMembershipRepository>().SaveAsync(
            new Membership { OrganizationId = organization.Id, UserId = administratorId, RoleIds = [administratorRole.Id] },
            cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IUnitKindService>().AddMissingDefaultsAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IChargeTypeService>().AddMissingDefaultsAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<IPaymentMethodService>().AddMissingDefaultsAsync(cancellationToken);
    }
}
