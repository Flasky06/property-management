using PropertyManagement.Entities;

namespace PropertyManagement.Models;

/// <summary>Give the email wording, the text message wording, or both. Fields such as {{firstName}} are filled in for each person.</summary>
public record MessageTemplateRequest : EditRequest
{
    public string? Name { get; init; }

    /// <summary>Needed with the email wording.</summary>
    public string? Subject { get; init; }

    public string? EmailText { get; init; }

    public string? SmsText { get; init; }
}

public sealed record NewMessageTemplateRequest : MessageTemplateRequest
{
    public MessageKind? Kind { get; init; }
}

public sealed record MessageTemplateResponse(
    Guid Id, string Name, MessageKind Kind, string? Subject, string? EmailText, string? SmsText, VoidedResponse? Voided)
    : EditableResponse
{
    public static MessageTemplateResponse From(MessageTemplate template) =>
        new(
            template.Id, template.Name, template.Kind, template.Subject, template.EmailText, template.SmsText,
            VoidedResponse.From(template.Voided))
        { Version = template.Version };
}

/// <param name="Fields">Write each as {{name}} in the wording.</param>
public sealed record MessageKindFields(MessageKind Kind, IReadOnlyList<string> Fields, bool NeedsApproval);
