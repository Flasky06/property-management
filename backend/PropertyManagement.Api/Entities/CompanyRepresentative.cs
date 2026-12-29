namespace PropertyManagement.Entities;

/// <summary>A person's authority to act for a company between two dates. Kept after it ends, as a record.</summary>
public sealed class CompanyRepresentative : OrganizationEntity
{
    public required Guid PersonId { get; init; }

    public string? JobTitle { get; init; }

    public bool CanSign { get; init; }

    public bool CanReceiveNotices { get; init; }

    public DateOnly AuthorizedFrom { get; init; }

    public DateOnly? AuthorizedTo { get; set; }

    public DateRange GetPeriod() => new(AuthorizedFrom, AuthorizedTo);
}
