using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/notifications")]
[Tags("Notifications")]
[Authorize(Permissions.MessagesView)]
public sealed class NotificationsController(INotificationService notifications) : ApiController
{
    [HttpGet]
    [EndpointSummary("History of messages, newest first. Use partyId for what one tenant was sent")]
    public async Task<ActionResult<Page<NotificationSummary>>> Search(
        [FromQuery] NotificationSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await notifications.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{notificationId:guid}")]
    [EndpointSummary("Show a message, with what each person was sent")]
    public async Task<ActionResult<NotificationResponse>> Get(
        Guid notificationId, CancellationToken cancellationToken) =>
        Respond(await notifications.GetAsync(notificationId, cancellationToken));

    [HttpPost("preview")]
    [Authorize(Permissions.MessagesSend)]
    [EndpointSummary("See how many people would get a message and what it would say. Nothing is sent")]
    public async Task<ActionResult<NotificationPreview>> Preview(
        NotificationRequest request, CancellationToken cancellationToken) =>
        Respond(await notifications.PreviewAsync(request, cancellationToken));

    [HttpPost]
    [SafeToRetry]
    [Authorize(Permissions.MessagesSend)]
    [EndpointSummary("Send what was previewed. Messages are only recorded until an email and text provider is connected")]
    [ProducesResponseType<NotificationResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<NotificationResponse>> Send(
        SendNotificationRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await notifications.SendAsync(request, cancellationToken),
            nameof(Get), notification => new { notificationId = notification.Id });

    [HttpPost("{notificationId:guid}/approve")]
    [Authorize(Permissions.MessagesSend)]
    [EndpointSummary("Approve someone else's change of payment method, which then goes out")]
    public async Task<ActionResult<NotificationResponse>> Approve(
        Guid notificationId, CancellationToken cancellationToken) =>
        Respond(await notifications.ApproveAsync(notificationId, cancellationToken));

    [HttpPost("{notificationId:guid}/void")]
    [Authorize(Permissions.MessagesSend)]
    [EndpointSummary("Stop a message that is waiting for approval. It is kept, with the reason")]
    public async Task<ActionResult<NotificationResponse>> Void(
        Guid notificationId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await notifications.VoidAsync(notificationId, request.Reason, cancellationToken));
}
