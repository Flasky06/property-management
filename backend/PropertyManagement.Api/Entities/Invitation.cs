namespace PropertyManagement.Entities;

/// <summary>An offer of access sent by email or text. Accepting it proves that the person controls that address or number.</summary>
public sealed class Invitation : IVoidable
{
    public Guid Id { get; init; } = EntityId.New();

    public required InvitationKind Kind { get; init; }

    public required MessageChannel Channel { get; init; }

    /// <summary>An email in lower case, or a mobile number with its country code.</summary>
    public required string SentTo { get; init; }

    /// <summary>Set for staff. A client's organization does not exist until they accept.</summary>
    public int? OrganizationId { get; init; }

    public List<Guid> RoleIds { get; init; } = [];

    /// <summary>The token itself is only in the message.</summary>
    [NotInTrail]
    public required string TokenHash { get; init; }

    public required Guid InvitedByUserId { get; init; }

    public required DateTimeOffset SentAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When it was accepted, voided or replaced by a newer one.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    public Voided? Voided { get; set; }
}
