using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Sends messages made from templates, and keeps what was sent to whom.</summary>
public interface INotificationService
{
    Task<Page<NotificationSummary>> SearchAsync(NotificationSearch search, PageRequest page, CancellationToken cancellationToken);

    Task<Result<NotificationResponse>> GetAsync(Guid notificationId, CancellationToken cancellationToken);

    /// <summary>Shows who would get it and what it would say. Nothing is saved or sent.</summary>
    Task<Result<NotificationPreview>> PreviewAsync(NotificationRequest request, CancellationToken cancellationToken);

    /// <summary>Sends what was previewed. A change of payment method waits until a second person approves it.</summary>
    Task<Result<NotificationResponse>> SendAsync(SendNotificationRequest request, CancellationToken cancellationToken);

    Task<Result<NotificationResponse>> ApproveAsync(Guid notificationId, CancellationToken cancellationToken);

    /// <summary>Stops a message that is waiting for approval. One already sent cannot be taken back.</summary>
    Task<Result<NotificationResponse>> VoidAsync(Guid notificationId, string? reason, CancellationToken cancellationToken);
}

public sealed class NotificationService(
    INotificationRepository notifications,
    IMessageTemplateRepository templates,
    IPartyRepository parties,
    IPropertyRepository properties,
    AudienceReader audienceReader,
    IMessageSender sender,
    ICurrentOrganization organization,
    ICurrentUser currentUser,
    Voiding voiding,
    TimeProvider clock,
    ILogger<NotificationService> logger) : INotificationService
{
    private static readonly Error NotFound = Error.NotFound("notification.not_found", "This message was not found.");

    private static readonly Error NotWaiting = Error.Conflict(
        "notification.not_waiting", "This message is not waiting for approval.");

    public async Task<Page<NotificationSummary>> SearchAsync(
        NotificationSearch search, PageRequest page, CancellationToken cancellationToken) =>
        (await notifications.SearchAsync(search, page, cancellationToken)).Map(NotificationSummary.From);

    public async Task<Result<NotificationResponse>> GetAsync(Guid notificationId, CancellationToken cancellationToken) =>
        await notifications.FindAsync(notificationId, cancellationToken) is { } notification
            ? NotificationResponse.From(notification)
            : NotFound;

    public async Task<Result<NotificationPreview>> PreviewAsync(NotificationRequest request, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(request, cancellationToken);
        if (!prepared.IsSuccess)
        {
            return prepared.Error;
        }

        var (template, _, deliveries, notReached, code) = prepared.Value;
        var texts = deliveries.Where(delivery => delivery.Channel == MessageChannel.Sms).ToList();
        return new NotificationPreview(
            deliveries.Select(delivery => delivery.PartyId).Distinct().Count(),
            deliveries.Count - texts.Count,
            texts.Count,
            texts.Sum(delivery => SmsLength.Parts(delivery.Text)),
            [.. deliveries.DistinctBy(delivery => delivery.Channel).Select(delivery =>
                new MessageSample(delivery.Channel, delivery.Name, delivery.To, delivery.Subject, delivery.Text))],
            notReached,
            template.Kind == MessageKind.PaymentMethodChange,
            code);
    }

    public async Task<Result<NotificationResponse>> SendAsync(SendNotificationRequest request, CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(request, cancellationToken);
        if (!prepared.IsSuccess)
        {
            return prepared.Error;
        }

        var (template, audience, deliveries, _, code) = prepared.Value;
        if (string.IsNullOrWhiteSpace(request.ConfirmationCode))
        {
            return Validation.ToError(new Dictionary<string, string[]>
            {
                [nameof(request.ConfirmationCode)] = ["Preview the message first, then send the confirmation code it gives."],
            });
        }

        if (request.ConfirmationCode != code)
        {
            return Error.Conflict(
                "notification.changed_since_preview",
                "The people or the words have changed since the preview. Preview it again before sending.");
        }

        var notification = new Notification
        {
            OrganizationId = organization.Id,
            TemplateId = template.Id,
            TemplateName = template.Name,
            Kind = template.Kind,
            Audience = audience,
            Deliveries = [.. deliveries],
            CreatedByUserId = currentUser.Id,
            CreatedAt = clock.GetUtcNow(),
        };
        await notifications.SaveAsync(notification, cancellationToken);
        if (!notification.NeedsApproval)
        {
            await DeliverAsync(notification);
        }

        return NotificationResponse.From(notification);
    }

    public async Task<Result<NotificationResponse>> ApproveAsync(Guid notificationId, CancellationToken cancellationToken)
    {
        if (await notifications.FindAsync(notificationId, cancellationToken) is not { } notification)
        {
            return NotFound;
        }

        if (notification.Status != NotificationStatus.AwaitingApproval)
        {
            return NotWaiting;
        }

        if (notification.CreatedByUserId == currentUser.Id)
        {
            return Error.Forbidden("notification.needs_second_person", "Someone else has to approve a message that you made.");
        }

        notification.ApprovedByUserId = currentUser.Id;
        notification.ApprovedAt = clock.GetUtcNow();
        await notifications.SaveAsync(notification, cancellationToken);
        await DeliverAsync(notification);
        return NotificationResponse.From(notification);
    }

    public async Task<Result<NotificationResponse>> VoidAsync(
        Guid notificationId, string? reason, CancellationToken cancellationToken)
    {
        if (await notifications.FindAsync(notificationId, cancellationToken) is not { } notification)
        {
            return NotFound;
        }

        if (notification.Status != NotificationStatus.AwaitingApproval)
        {
            return NotWaiting;
        }

        if (voiding.Apply(notification, reason) is { } problem)
        {
            return problem;
        }

        await notifications.SaveAsync(notification, cancellationToken);
        return NotificationResponse.From(notification);
    }

    private sealed record Prepared(
        MessageTemplate Template,
        AudienceType Audience,
        IReadOnlyList<Delivery> Deliveries,
        IReadOnlyList<NotReached> NotReached,
        string ConfirmationCode);

    /// <summary>Writes every message, so that a preview and a sending are worked out in exactly the same way.</summary>
    private async Task<Result<Prepared>> PrepareAsync(NotificationRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var audience = check.RequiredChoice(nameof(request.Audience), request.Audience);
        if (request.Audience == AudienceType.Party)
        {
            var exists = request.PartyId is { } partyId && await parties.FindAsync(partyId, cancellationToken) is not null;
            check.Check(exists, nameof(request.PartyId), "Choose a tenant or another party.");
        }

        if (request.Audience == AudienceType.Property)
        {
            var exists = request.PropertyId is { } propertyId
                && await properties.FindAsync(propertyId, cancellationToken) is not null;
            check.Check(exists, nameof(request.PropertyId), "Choose one of your properties.");
        }

        var channels = request.Channels.Distinct().Order().ToList();
        check.Check(channels.Count > 0, nameof(request.Channels), "Choose email, text message or both.");
        var template = request.TemplateId is { } templateId ? await templates.FindAsync(templateId, cancellationToken) : null;
        check.Check(template is { Voided: null }, nameof(request.TemplateId), "Choose one of your message templates.");
        check.Check(
            template is null || channels.TrueForAll(channel => TextFor(template, channel) is not null),
            nameof(request.Channels), "This template has no wording for one of these.");
        if (check.Failed)
        {
            return check.ToError();
        }

        var addressees = await audienceReader.ReadAsync(audience, request.PartyId, request.PropertyId, cancellationToken);
        if (FindMissing(template!, channels, addressees) is { } missing)
        {
            return missing;
        }

        List<Delivery> deliveries = [];
        List<NotReached> notReached = [];
        foreach (var (party, fields) in addressees)
        {
            foreach (var channel in channels)
            {
                var to = channel == MessageChannel.Email ? party.Email : party.MobileNumber;
                if (to is null)
                {
                    notReached.Add(new NotReached(party.Id, party.DisplayName, channel));
                    continue;
                }

                var subject = channel == MessageChannel.Email ? MessageFields.Fill(template!.Subject!, fields) : null;
                var text = MessageFields.Fill(TextFor(template!, channel)!, fields);
                deliveries.Add(new Delivery(party.Id, party.DisplayName, channel, to, subject, text));
            }
        }

        if (deliveries.Count == 0)
        {
            return Error.Conflict("notification.nobody_to_send_to", "There is nobody to send this to.");
        }

        var written = JsonSerializer.Serialize(new { template!.Id, audience, deliveries });
        var code = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(written)));
        return new Prepared(template, audience, deliveries, notReached, code);
    }

    private static string? TextFor(MessageTemplate template, MessageChannel channel) =>
        channel == MessageChannel.Email ? template.EmailText : template.SmsText;

    /// <summary>A message never goes out with a blank, so one person without a value stops the whole sending.</summary>
    private static Error? FindMissing(
        MessageTemplate template, IReadOnlyList<MessageChannel> channels, IReadOnlyList<Addressee> addressees)
    {
        const int Named = 5;
        var used = MessageFields.UsedIn(
            [.. channels.Select(channel => TextFor(template, channel)),
            channels.Contains(MessageChannel.Email) ? template.Subject : null]).ToList();
        var without = addressees.Where(addressee => !used.TrueForAll(addressee.Fields.ContainsKey)).ToList();
        if (without.Count == 0)
        {
            return null;
        }

        var fields = used.Where(field => without.Exists(addressee => !addressee.Fields.ContainsKey(field)));
        var names = string.Join(", ", without.Take(Named).Select(addressee => addressee.Party.DisplayName));
        var more = without.Count > Named ? $" and {without.Count - Named} more" : "";
        return Error.Conflict(
            "notification.missing_details",
            $"Nothing was sent. There is no {string.Join(" or ", fields)} for {names}{more}, "
            + "who may not be on a signed lease. Choose other people or take the field out of the wording.");
    }

    /// <summary>
    /// Hands each message to the sender. It carries on if the caller goes away, and one that fails does not stop the others
    /// or undo what was saved.
    /// </summary>
    private async Task DeliverAsync(Notification notification)
    {
        foreach (var delivery in notification.Deliveries)
        {
            try
            {
                await sender.SendAsync(
                    new OutgoingMessage(delivery.Channel, delivery.To, delivery.Subject, delivery.Text, clock.GetUtcNow()),
                    CancellationToken.None);
                delivery.Status = DeliveryStatus.Recorded;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "A message of notification {NotificationId} was not sent.", notification.Id);
                delivery.Status = DeliveryStatus.Failed;
            }
        }

        await notifications.SaveAsync(notification, CancellationToken.None);
    }
}
