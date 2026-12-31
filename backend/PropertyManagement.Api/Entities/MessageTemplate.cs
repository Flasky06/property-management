namespace PropertyManagement.Entities;

/// <summary>An organization's own wording for a message. Email and text messages are worded separately.</summary>
public sealed class MessageTemplate : OrganizationEntity, IVoidable
{
    public string Name { get; set; } = "";

    /// <summary>Cannot change, because the fields the wording may use depend on it.</summary>
    public required MessageKind Kind { get; init; }

    /// <summary>The subject line of the email.</summary>
    public string? Subject { get; set; }

    public string? EmailText { get; set; }

    public string? SmsText { get; set; }

    public Voided? Voided { get; set; }
}
