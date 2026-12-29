using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record InvitationRequest
{
    /// <summary>Where to send it. An email address gets an email, and a mobile number gets a text.</summary>
    public string? EmailOrMobile { get; init; }

    /// <summary>Only for staff: what they will be able to do.</summary>
    public IReadOnlyList<Guid> RoleIds { get; init; } = [];
}

public sealed record InvitationResponse(
    Guid Id,
    MessageChannel Channel,
    string SentTo,
    IReadOnlyList<Guid> RoleIds,
    Guid InvitedByUserId,
    DateTimeOffset SentAt,
    DateTimeOffset ExpiresAt,
    VoidedResponse? Voided)
{
    public static InvitationResponse From(Invitation invitation) => new(
        invitation.Id,
        invitation.Channel,
        invitation.SentTo,
        [.. invitation.RoleIds],
        invitation.InvitedByUserId,
        invitation.SentAt,
        invitation.ExpiresAt,
        VoidedResponse.From(invitation.Voided));
}

public sealed record InvitationTokenRequest(string? Token);

public enum InvitedAccount
{
    /// <summary>Ask for their names, a password, and whichever of email and mobile number the invitation was not sent to.</summary>
    New,

    /// <summary>Someone else set this account up. Ask for its password and a new one.</summary>
    Unconfirmed,

    /// <summary>Their account, but this email or mobile number on it was never confirmed. Ask for its password.</summary>
    ConfirmedElsewhere,

    /// <summary>They have used it before. Ask for nothing.</summary>
    Confirmed,
}

/// <param name="OrganizationName">For staff: who invited them.</param>
/// <param name="NeedsOrganizationDetails">True for a new client.</param>
public sealed record InvitationDetails(
    InvitationKind Kind,
    MessageChannel Channel,
    string SentTo,
    string? OrganizationName,
    InvitedAccount Account,
    bool NeedsOrganizationDetails,
    DateTimeOffset ExpiresAt);

public sealed record AcceptInvitationRequest
{
    public string? Token { get; init; }

    public string? FirstName { get; init; }

    public string? MiddleName { get; init; }

    public string? LastName { get; init; }

    /// <summary>Needed if the invitation came by text.</summary>
    public string? Email { get; init; }

    /// <summary>Needed if the invitation came by email.</summary>
    public string? MobileNumber { get; init; }

    /// <summary>The password of the account they already have, if it has to be checked.</summary>
    public string? ExistingPassword { get; init; }

    public string? Password { get; init; }

    /// <summary>For a new client, with the three fields after it.</summary>
    public string? OrganizationName { get; init; }

    public OrganizationType? OrganizationType { get; init; }

    /// <summary>An IANA name. Africa/Nairobi if empty.</summary>
    public string? TimeZone { get; init; }

    /// <summary>KES if empty.</summary>
    public string? CurrencyCode { get; init; }
}

/// <param name="Subject">Only for email.</param>
public sealed record OutgoingMessage(MessageChannel Channel, string To, string? Subject, string Text, DateTimeOffset SentAt);
