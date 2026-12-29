using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record NewOrganizationRequest
{
    public string? Name { get; init; }

    public OrganizationType? Type { get; init; }

    /// <summary>An IANA name. Africa/Nairobi if empty.</summary>
    public string? TimeZone { get; init; }

    /// <summary>KES if empty. The organization can change it later.</summary>
    public string? CurrencyCode { get; init; }

    public string? AdministratorEmail { get; init; }

    public string? AdministratorFirstName { get; init; }

    public string? AdministratorMiddleName { get; init; }

    public string? AdministratorLastName { get; init; }

    public string? AdministratorMobileNumber { get; init; }

    /// <summary>Has to be changed at first sign-in. Ignored if the person already has an account.</summary>
    public string? AdministratorInitialPassword { get; init; }
}

public sealed record OrganizationResponse(int Id, string Name, OrganizationType Type, string TimeZone, string CurrencyCode, bool IsActive)
{
    public static OrganizationResponse From(Organization organization) =>
        new(organization.Id, organization.Name, organization.Type, organization.TimeZone, organization.CurrencyCode, organization.IsActive);
}

public sealed record OrganizationSettingsRequest : EditRequest
{
    /// <summary>Such as KES or USD.</summary>
    public string? CurrencyCode { get; init; }
}

public sealed record OrganizationSettingsResponse(string OrganizationName, string TimeZone, string CurrencyCode) : EditableResponse
{
    public static OrganizationSettingsResponse From(Organization organization) =>
        new(organization.Name, organization.TimeZone, organization.CurrencyCode) { Version = organization.Version };
}
