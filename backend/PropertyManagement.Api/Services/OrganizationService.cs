using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>For the Super Admin and team. Manages clients without giving access to their data.</summary>
public interface IOrganizationService
{
    Task<IReadOnlyList<OrganizationResponse>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Adds an organization with its first administrator, standard roles, unit kinds and charges.</summary>
    Task<Result<OrganizationResponse>> CreateAsync(NewOrganizationRequest request, CancellationToken cancellationToken);

    /// <summary>A suspended organization's users lose access on their next request.</summary>
    Task<Result<OrganizationResponse>> SetActiveAsync(int organizationId, bool isActive, CancellationToken cancellationToken);
}

public sealed class OrganizationService(
    IOrganizationRepository organizations,
    IUserRepository users,
    IPasswordHasher passwords,
    OrganizationSetup setup,
    ITurns turns) : IOrganizationService
{
    public async Task<IReadOnlyList<OrganizationResponse>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await organizations.ListAsync(cancellationToken)).OrderBy(organization => organization.Name).Select(OrganizationResponse.From)];

    public async Task<Result<OrganizationResponse>> CreateAsync(NewOrganizationRequest request, CancellationToken cancellationToken)
    {
        using var turn = await turns.WaitAsync(TurnFor.NewAccounts, cancellationToken);
        var check = new Validation();
        var organization = OrganizationSetup.Read(
            check, nameof(request.Name), request.Name, nameof(request.Type), request.Type, request.TimeZone, request.CurrencyCode);
        var account = await users.FindOrPrepareAsync(
            passwords,
            check,
            new AccountDetails(
                request.AdministratorFirstName,
                request.AdministratorMiddleName,
                request.AdministratorLastName,
                request.AdministratorEmail,
                request.AdministratorMobileNumber,
                request.AdministratorInitialPassword),
            prefix: "Administrator",
            cancellationToken);
        if (!account.IsSuccess)
        {
            return account.Error;
        }

        var (administrator, hadAccount) = account.Value;
        if (!hadAccount)
        {
            await users.SaveAsync(administrator, cancellationToken);
        }

        await setup.CreateAsync(organization, administrator.Id, cancellationToken);
        return OrganizationResponse.From(organization);
    }

    public async Task<Result<OrganizationResponse>> SetActiveAsync(int organizationId, bool isActive, CancellationToken cancellationToken)
    {
        // The client may be changing its own settings right now.
        using var turn = await turns.WaitAsync(TurnFor.Client(organizationId), cancellationToken);
        if (await organizations.FindAsync(organizationId, cancellationToken) is not { } organization)
        {
            return Error.NotFound("organization.not_found", "This organization was not found.");
        }

        organization.IsActive = isActive;
        await organizations.UpdateAsync(organization, cancellationToken);
        return OrganizationResponse.From(organization);
    }
}
