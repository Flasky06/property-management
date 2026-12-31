using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface IRoleService
{
    Task<IReadOnlyList<RoleResponse>> ListAsync(CancellationToken cancellationToken);

    Task<Result<RoleResponse>> CreateAsync(RoleRequest request, CancellationToken cancellationToken);

    /// <summary>Takes effect on the next request of everyone who has the role.</summary>
    Task<Result<RoleResponse>> UpdateAsync(Guid roleId, RoleRequest request, CancellationToken cancellationToken);
}

public sealed class RoleService(
    IRoleRepository roles,
    ICurrentUser currentUser,
    ICurrentOrganization organization) : IRoleService
{
    internal static readonly (string Name, string[] Permissions)[] Defaults =
    [
        ("Property Manager",
        [
            Permissions.PartiesView, Permissions.PartiesManage, Permissions.PropertiesView, Permissions.PropertiesManage,
            Permissions.PricesManage, Permissions.LeasesView, Permissions.LeasesManage, Permissions.BillingView, Permissions.BillingManage,
            Permissions.UtilitiesManage, Permissions.MessagesView, Permissions.MessagesWrite, Permissions.MessagesSend,
        ]),
        ("Accountant",
        [
            Permissions.PartiesView, Permissions.PropertiesView, Permissions.PricesManage, Permissions.LeasesView,
            Permissions.BillingView, Permissions.BillingManage, Permissions.UtilitiesManage,
            Permissions.MessagesView,
        ]),
        ("Caretaker", [Permissions.PropertiesView, Permissions.UtilitiesManage]),
        ("Viewer",
        [
            Permissions.PartiesView, Permissions.PropertiesView, Permissions.LeasesView, Permissions.BillingView,
            Permissions.MessagesView,
        ]),
    ];

    public async Task<IReadOnlyList<RoleResponse>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await roles.ListAsync(cancellationToken))
            .OrderByDescending(role => role.IsAdministrator)
            .ThenBy(role => role.Name)
            .Select(RoleResponse.From)];

    public Task<Result<RoleResponse>> CreateAsync(RoleRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(new Role { OrganizationId = organization.Id }, request, cancellationToken);

    public async Task<Result<RoleResponse>> UpdateAsync(Guid roleId, RoleRequest request, CancellationToken cancellationToken)
    {
        if (await roles.FindAsync(roleId, cancellationToken) is not { } role)
        {
            return Error.NotFound("role.not_found", "This role was not found.");
        }

        return role.IsAdministrator
            ? Error.Conflict("role.administrator_is_fixed", "The Administrator role always has every permission and cannot be changed.")
            : role.ChangedSince(request.Version) ? Versions.Changed
            : await ApplyAsync(role, request, cancellationToken);
    }

    private async Task<Result<RoleResponse>> ApplyAsync(Role role, RoleRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var name = check.Required(nameof(request.Name), request.Name, 50);
        check.Check(!request.Permissions.Except(Permissions.All).Any(), nameof(request.Permissions), "Choose from the listed permissions.");
        if (check.Failed)
        {
            return check.ToError();
        }

        if (!currentUser.Covers(request.Permissions.Concat(role.Permissions)))
        {
            return Error.Forbidden("role.beyond_your_access", "You can only give or take away permissions that you have yourself.");
        }

        if ((await roles.ListAsync(cancellationToken)).Any(other =>
            other.Id != role.Id && string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return Error.Conflict("role.duplicate_name", $"There is already a role called {name}.");
        }

        role.Name = name;
        role.Permissions = [.. request.Permissions.Distinct()];
        await roles.SaveAsync(role, cancellationToken);
        return RoleResponse.From(role);
    }
}
