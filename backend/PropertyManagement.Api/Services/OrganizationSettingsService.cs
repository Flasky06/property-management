using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>What an organization can set for itself.</summary>
public interface IOrganizationSettingsService
{
    Task<OrganizationSettingsResponse> GetAsync(CancellationToken cancellationToken);

    /// <summary>Applies to prices saved from now on. Saved prices keep their own currency.</summary>
    Task<Result<OrganizationSettingsResponse>> UpdateAsync(OrganizationSettingsRequest request, CancellationToken cancellationToken);
}

public sealed class OrganizationSettingsService(
    IOrganizationRepository organizations,
    ICurrentOrganization currentOrganization) : IOrganizationSettingsService
{
    public async Task<OrganizationSettingsResponse> GetAsync(CancellationToken cancellationToken) =>
        OrganizationSettingsResponse.From(await GetOwnAsync(cancellationToken));

    public async Task<Result<OrganizationSettingsResponse>> UpdateAsync(
        OrganizationSettingsRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        check.Required(nameof(request.CurrencyCode), request.CurrencyCode, 3);
        var currencyCode = check.Failed ? "" : Currencies.Read(check, nameof(request.CurrencyCode), request.CurrencyCode, whenEmpty: "");
        if (check.Failed)
        {
            return check.ToError();
        }

        var organization = await GetOwnAsync(cancellationToken);
        if (organization.ChangedSince(request.Version))
        {
            return Versions.Changed;
        }

        organization.CurrencyCode = currencyCode;
        await organizations.UpdateAsync(organization, cancellationToken);
        return OrganizationSettingsResponse.From(organization);
    }

    private async Task<Organization> GetOwnAsync(CancellationToken cancellationToken) =>
        (await organizations.FindAsync(currentOrganization.Id, cancellationToken))!;
}
