using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>The organization's own wording for the messages it sends.</summary>
public interface IMessageTemplateService
{
    IReadOnlyList<MessageKindFields> ListFields();

    Task<IReadOnlyList<MessageTemplateResponse>> ListAsync(bool includeVoided, CancellationToken cancellationToken);

    Task<Result<MessageTemplateResponse>> GetAsync(Guid templateId, CancellationToken cancellationToken);

    Task<Result<MessageTemplateResponse>> CreateAsync(NewMessageTemplateRequest request, CancellationToken cancellationToken);

    /// <summary>Messages already made keep the words they were made with.</summary>
    Task<Result<MessageTemplateResponse>> UpdateAsync(Guid templateId, MessageTemplateRequest request, CancellationToken cancellationToken);

    Task<Result<MessageTemplateResponse>> VoidAsync(Guid templateId, string? reason, CancellationToken cancellationToken);
}

public sealed class MessageTemplateService(
    IMessageTemplateRepository templates,
    ICurrentOrganization organization,
    Voiding voiding) : IMessageTemplateService
{
    internal static readonly Error NotFound = Error.NotFound("message_template.not_found", "This message template was not found.");

    internal static readonly Error IsVoided = Error.Conflict("message_template.voided", "This message template is void.");

    public IReadOnlyList<MessageKindFields> ListFields() =>
        [.. Enum.GetValues<MessageKind>().Select(kind =>
            new MessageKindFields(kind, MessageFields.For(kind), kind == MessageKind.PaymentMethodChange))];

    public async Task<IReadOnlyList<MessageTemplateResponse>> ListAsync(bool includeVoided, CancellationToken cancellationToken) =>
        [.. (await templates.ListAsync(cancellationToken))
            .Where(template => includeVoided || template.Voided is null)
            .OrderBy(template => template.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MessageTemplateResponse.From)];

    public async Task<Result<MessageTemplateResponse>> GetAsync(Guid templateId, CancellationToken cancellationToken) =>
        await templates.FindAsync(templateId, cancellationToken) is { } template ? MessageTemplateResponse.From(template) : NotFound;

    public async Task<Result<MessageTemplateResponse>> CreateAsync(
        NewMessageTemplateRequest request, CancellationToken cancellationToken)
    {
        var check = new Validation();
        var template = new MessageTemplate
        {
            OrganizationId = organization.Id,
            Kind = check.RequiredChoice(nameof(request.Kind), request.Kind),
        };
        return await ApplyAsync(check, template, request, cancellationToken);
    }

    public async Task<Result<MessageTemplateResponse>> UpdateAsync(
        Guid templateId, MessageTemplateRequest request, CancellationToken cancellationToken)
    {
        if (await templates.FindAsync(templateId, cancellationToken) is not { } template)
        {
            return NotFound;
        }

        return template.Voided is not null ? IsVoided
            : template.ChangedSince(request.Version) ? Versions.Changed
            : await ApplyAsync(new Validation(), template, request, cancellationToken);
    }

    public async Task<Result<MessageTemplateResponse>> VoidAsync(Guid templateId, string? reason, CancellationToken cancellationToken)
    {
        if (await templates.FindAsync(templateId, cancellationToken) is not { } template)
        {
            return NotFound;
        }

        if (template.Voided is not null)
        {
            return IsVoided;
        }

        if (voiding.Apply(template, reason) is { } problem)
        {
            return problem;
        }

        await templates.SaveAsync(template, cancellationToken);
        return MessageTemplateResponse.From(template);
    }

    private async Task<Result<MessageTemplateResponse>> ApplyAsync(
        Validation check, MessageTemplate template, MessageTemplateRequest request, CancellationToken cancellationToken)
    {
        template.Name = check.Required(nameof(request.Name), request.Name, 100);
        template.Subject = check.Optional(nameof(request.Subject), request.Subject, 150)?.ReplaceLineEndings(" ");
        template.EmailText = check.Optional(nameof(request.EmailText), request.EmailText, 5000);
        template.SmsText = check.Optional(nameof(request.SmsText), request.SmsText, 1000);
        check.Check(
            template.EmailText is not null || template.SmsText is not null,
            nameof(request.EmailText), "Write the email, the text message or both.");
        check.Check(template.EmailText is null || template.Subject is not null, nameof(request.Subject), "Give the email a subject.");
        check.Check(template.Subject is null || template.EmailText is not null, nameof(request.EmailText), "Write the email.");
        MessageFields.Check(check, nameof(request.Subject), template.Subject, template.Kind);
        MessageFields.Check(check, nameof(request.EmailText), template.EmailText, template.Kind);
        MessageFields.Check(check, nameof(request.SmsText), template.SmsText, template.Kind);
        if (check.Failed)
        {
            return check.ToError();
        }

        var isTaken = (await templates.ListAsync(cancellationToken)).Any(other => other.Id != template.Id
            && other.Voided is null
            && string.Equals(other.Name, template.Name, StringComparison.OrdinalIgnoreCase));
        if (isTaken)
        {
            return Error.Conflict("message_template.duplicate_name", $"Another message template is already called {template.Name}.");
        }

        await templates.SaveAsync(template, cancellationToken);
        return MessageTemplateResponse.From(template);
    }
}
