using System.Collections.Concurrent;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryInvitationRepository(InMemoryTable<Invitation> table) : IInvitationRepository
{
    public Task<Invitation?> FindAsync(Guid invitationId, CancellationToken cancellationToken) => Task.FromResult(table.Find(invitationId));

    public Task<IReadOnlyList<Invitation>> ListOpenAsync(
        InvitationKind kind, int? organizationId, DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Invitation>>(table.Where(invitation =>
            invitation.Kind == kind
            && invitation.OrganizationId == organizationId
            && invitation.ClosedAt is null
            && invitation.ExpiresAt > now));

    public Task<IReadOnlyList<Invitation>> ListVoidedAsync(
        InvitationKind kind, int? organizationId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Invitation>>(table.Where(invitation =>
            invitation.Kind == kind && invitation.OrganizationId == organizationId && invitation.Voided is not null));

    public Task SaveAsync(Invitation invitation, CancellationToken cancellationToken) => table.SaveAsync(invitation.Id, invitation);
}

/// <summary>Records messages instead of sending them. In development they can be read at /development/messages.</summary>
public sealed class RecordedMessages : IMessageSender
{
    private readonly ConcurrentQueue<OutgoingMessage> _messages = new();

    /// <summary>Newest first.</summary>
    public IReadOnlyList<OutgoingMessage> All => [.. _messages.Reverse()];

    public Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }
}
