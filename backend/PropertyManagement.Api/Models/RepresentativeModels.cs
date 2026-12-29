using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record RepresentativeRequest
{
    public Guid PersonId { get; init; }

    public string? JobTitle { get; init; }

    public bool CanSign { get; init; }

    public bool CanReceiveNotices { get; init; }

    public DateOnly? AuthorizedFrom { get; init; }

    public DateOnly? AuthorizedTo { get; init; }
}

public sealed record EndRequest
{
    /// <summary>The last day it still applies.</summary>
    public required DateOnly LastDay { get; init; }
}

public sealed record RepresentativeResponse(
    Guid Id,
    Guid PersonId,
    string PersonName,
    string? JobTitle,
    bool CanSign,
    bool CanReceiveNotices,
    DateOnly AuthorizedFrom,
    DateOnly? AuthorizedTo)
{
    public static RepresentativeResponse From(CompanyRepresentative representative, string personName) => new(
        representative.Id,
        representative.PersonId,
        personName,
        representative.JobTitle,
        representative.CanSign,
        representative.CanReceiveNotices,
        representative.AuthorizedFrom,
        representative.AuthorizedTo);
}
