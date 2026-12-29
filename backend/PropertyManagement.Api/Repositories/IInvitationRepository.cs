using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

/// <summary>Not limited to the current organization, because an invitation is accepted before signing in.</summary>
public interface IInvitationRepository
{
    Task<Invitation?> FindAsync(Guid invitationId, CancellationToken cancellationToken);

    /// <summary>Invitations that can still be accepted.</summary>
    /// <param name="organizationId">Required for staff, and empty for the other kinds.</param>
    Task<IReadOnlyList<Invitation>> ListOpenAsync(
        InvitationKind kind, int? organizationId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<Invitation>> ListVoidedAsync(InvitationKind kind, int? organizationId, CancellationToken cancellationToken);

    Task SaveAsync(Invitation invitation, CancellationToken cancellationToken);
}
