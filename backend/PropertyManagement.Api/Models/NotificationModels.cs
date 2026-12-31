using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public record NotificationRequest
{
    public Guid? TemplateId { get; init; }

    public AudienceType? Audience { get; init; }

    /// <summary>For one tenant or other party.</summary>
    public Guid? PartyId { get; init; }

    /// <summary>For the tenants of one property.</summary>
    public Guid? PropertyId { get; init; }

    public IReadOnlyList<MessageChannel> Channels { get; init; } = [];
}

public sealed record SendNotificationRequest : NotificationRequest
{
    /// <summary>From the preview. Nothing is sent if the people or the words are no longer what the preview showed.</summary>
    public string? ConfirmationCode { get; init; }
}

/// <param name="Recipients">How many people get at least one message.</param>
/// <param name="SmsParts">How many text messages the provider would charge for. A long text counts as several.</param>
/// <param name="Samples">The first message of each channel, as it would be sent.</param>
/// <param name="NotReached">People with no email address or mobile number for a chosen channel.</param>
public sealed record NotificationPreview(
    int Recipients,
    int Emails,
    int Texts,
    int SmsParts,
    IReadOnlyList<MessageSample> Samples,
    IReadOnlyList<NotReached> NotReached,
    bool NeedsApproval,
    string ConfirmationCode);

public sealed record MessageSample(MessageChannel Channel, string Name, string To, string? Subject, string Text);

public sealed record NotReached(Guid PartyId, string Name, MessageChannel Channel);

public sealed record NotificationSearch(Guid? PartyId = null, MessageKind? Kind = null, NotificationStatus? Status = null);

/// <summary>For lists.</summary>
public sealed record NotificationSummary(
    Guid Id,
    string TemplateName,
    MessageKind Kind,
    AudienceType Audience,
    NotificationStatus Status,
    int Recipients,
    int Failed,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt)
{
    public static NotificationSummary From(Notification notification) => new(
        notification.Id,
        notification.TemplateName,
        notification.Kind,
        notification.Audience,
        notification.Status,
        notification.Deliveries.Select(delivery => delivery.PartyId).Distinct().Count(),
        notification.Deliveries.Count(delivery => delivery.Status == DeliveryStatus.Failed),
        notification.CreatedByUserId,
        notification.CreatedAt);
}

public sealed record NotificationResponse(
    Guid Id,
    Guid TemplateId,
    string TemplateName,
    MessageKind Kind,
    AudienceType Audience,
    NotificationStatus Status,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAt,
    IReadOnlyList<DeliveryResponse> Deliveries,
    VoidedResponse? Voided)
{
    public static NotificationResponse From(Notification notification) => new(
        notification.Id,
        notification.TemplateId,
        notification.TemplateName,
        notification.Kind,
        notification.Audience,
        notification.Status,
        notification.CreatedByUserId,
        notification.CreatedAt,
        notification.ApprovedByUserId,
        notification.ApprovedAt,
        [.. notification.Deliveries.Select(DeliveryResponse.From)],
        VoidedResponse.From(notification.Voided));
}

public sealed record DeliveryResponse(
    Guid PartyId, string Name, MessageChannel Channel, string To, string? Subject, string Text, DeliveryStatus Status)
{
    public static DeliveryResponse From(Delivery delivery) => new(
        delivery.PartyId, delivery.Name, delivery.Channel, delivery.To, delivery.Subject, delivery.Text, delivery.Status);
}
