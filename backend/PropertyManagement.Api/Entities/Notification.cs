namespace PropertyManagement.Entities;

/// <summary>One sending of a template. Who it goes to and the exact words are fixed when it is made.</summary>
public sealed class Notification : OrganizationEntity, IVoidable
{
    public required Guid TemplateId { get; init; }

    public required string TemplateName { get; init; }

    public required MessageKind Kind { get; init; }

    public required AudienceType Audience { get; init; }

    /// <summary>Has phone numbers, email addresses and people's details, so the trail only says that it changed.</summary>
    [HiddenInTrail]
    public List<Delivery> Deliveries { get; init; } = [];

    public required Guid CreatedByUserId { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public Guid? ApprovedByUserId { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    /// <summary>Set if it was stopped before it was approved.</summary>
    public Voided? Voided { get; set; }

    /// <summary>A false change of where to pay is a common fraud, so one person cannot send this alone.</summary>
    public bool NeedsApproval => Kind == MessageKind.PaymentMethodChange;

    public NotificationStatus Status =>
        Voided is not null ? NotificationStatus.Void
        : NeedsApproval && ApprovedByUserId is null ? NotificationStatus.AwaitingApproval
        : NotificationStatus.Released;
}

/// <summary>One message to one person, by email or by text.</summary>
/// <param name="To">The email address or mobile number it was written for.</param>
public sealed record Delivery(Guid PartyId, string Name, MessageChannel Channel, string To, string? Subject, string Text)
{
    public DeliveryStatus Status { get; set; }
}
