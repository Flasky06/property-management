using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/message-templates")]
[Tags("Notifications")]
[Authorize(Permissions.MessagesView)]
public sealed class MessageTemplatesController(IMessageTemplateService templates) : ApiController
{
    [HttpGet]
    [EndpointSummary("List the organization's wording for welcomes, notices and changes of payment method")]
    public async Task<ActionResult<IReadOnlyList<MessageTemplateResponse>>> List(
        bool includeVoided, CancellationToken cancellationToken) =>
        Ok(await templates.ListAsync(includeVoided, cancellationToken));

    [HttpGet("fields")]
    [EndpointSummary("List the fields each kind of message can use, such as {{firstName}}")]
    public ActionResult<IReadOnlyList<MessageKindFields>> ListFields() => Ok(templates.ListFields());

    [HttpGet("{templateId:guid}")]
    [EndpointSummary("Get one template")]
    public async Task<ActionResult<MessageTemplateResponse>> Get(
        Guid templateId, CancellationToken cancellationToken) =>
        Respond(await templates.GetAsync(templateId, cancellationToken));

    [HttpPost]
    [Authorize(Permissions.MessagesWrite)]
    [EndpointSummary("Write a new template")]
    [ProducesResponseType<MessageTemplateResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<MessageTemplateResponse>> Create(
        NewMessageTemplateRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await templates.CreateAsync(request, cancellationToken),
            nameof(Get), template => new { templateId = template.Id });

    [HttpPut("{templateId:guid}")]
    [Authorize(Permissions.MessagesWrite)]
    [EndpointSummary("Change a template. Messages already made keep their words")]
    public async Task<ActionResult<MessageTemplateResponse>> Update(
        Guid templateId, MessageTemplateRequest request, CancellationToken cancellationToken) =>
        Respond(await templates.UpdateAsync(templateId, request, cancellationToken));

    [HttpPost("{templateId:guid}/void")]
    [Authorize(Permissions.MessagesWrite)]
    [EndpointSummary("Stop using a template. It is kept, with the reason")]
    public async Task<ActionResult<MessageTemplateResponse>> Void(
        Guid templateId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await templates.VoidAsync(templateId, request.Reason, cancellationToken));
}
