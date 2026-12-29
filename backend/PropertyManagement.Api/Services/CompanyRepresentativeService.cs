using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

public interface ICompanyRepresentativeService
{
    Task<Result<RepresentativeResponse>> AuthorizeAsync(Guid companyId, RepresentativeRequest request, CancellationToken cancellationToken);

    /// <summary>Ends a person's authority after <paramref name="lastDay"/>. To change it, end it and authorize again.</summary>
    Task<Result<RepresentativeResponse>> EndAsync(Guid companyId, Guid representativeId, DateOnly lastDay, CancellationToken cancellationToken);

    /// <param name="onDay">Only those with authority on this day, or null for everyone past and present.</param>
    Task<Result<IReadOnlyList<RepresentativeResponse>>> ListAsync(Guid companyId, DateOnly? onDay, CancellationToken cancellationToken);
}

public sealed class CompanyRepresentativeService(
    IPartyRepository parties,
    ICurrentOrganization organization) : ICompanyRepresentativeService
{
    private static readonly Error CompanyNotFound = Error.NotFound("company.not_found", "This company was not found.");

    public async Task<Result<RepresentativeResponse>> AuthorizeAsync(
        Guid companyId, RepresentativeRequest request, CancellationToken cancellationToken)
    {
        if (await parties.FindAsync(companyId, cancellationToken) is not Company company)
        {
            return CompanyNotFound;
        }

        if (company.Status == RecordStatus.Archived)
        {
            return Error.Conflict("party.archived", "This record is archived. Restore it before changing it.");
        }

        var person = await parties.FindAsync(request.PersonId, cancellationToken) as Individual;

        var check = new Validation();
        check.Check(person is { Status: RecordStatus.Active }, nameof(request.PersonId), "Choose a person who is recorded and not archived.");
        var jobTitle = check.Optional(nameof(request.JobTitle), request.JobTitle, 100);
        check.Check(request.CanSign || request.CanReceiveNotices, nameof(request.CanSign), "Allow at least one of signing and receiving notices.");
        check.Required(nameof(request.AuthorizedFrom), request.AuthorizedFrom);
        check.Check(
            request.AuthorizedTo is null || request.AuthorizedFrom is null || request.AuthorizedTo >= request.AuthorizedFrom,
            nameof(request.AuthorizedTo), "The last day cannot be before the first.");
        if (check.Failed)
        {
            return check.ToError();
        }

        var representative = new CompanyRepresentative
        {
            OrganizationId = organization.Id,
            PersonId = person!.Id,
            JobTitle = jobTitle,
            CanSign = request.CanSign,
            CanReceiveNotices = request.CanReceiveNotices,
            AuthorizedFrom = request.AuthorizedFrom!.Value,
            AuthorizedTo = request.AuthorizedTo,
        };

        if (company.Representatives.Any(other =>
            other.PersonId == person.Id && other.GetPeriod().Overlaps(representative.GetPeriod())))
        {
            return Error.Conflict("representative.already_authorized", "This person already has authority for this company in that period.");
        }

        company.Representatives.Add(representative);
        await parties.SaveAsync(company, cancellationToken);
        return RepresentativeResponse.From(representative, person.DisplayName);
    }

    public async Task<Result<RepresentativeResponse>> EndAsync(
        Guid companyId, Guid representativeId, DateOnly lastDay, CancellationToken cancellationToken)
    {
        if (await parties.FindAsync(companyId, cancellationToken) is not Company company)
        {
            return CompanyNotFound;
        }

        if (company.Representatives.Find(candidate => candidate.Id == representativeId) is not { } representative)
        {
            return Error.NotFound("representative.not_found", "This representative was not found.");
        }

        var check = new Validation();
        check.Check(lastDay >= representative.AuthorizedFrom, "LastDay", "The last day cannot be before the first.");
        check.Check(
            representative.AuthorizedTo is null || lastDay <= representative.AuthorizedTo,
            "LastDay", "Authority can be shortened, not extended. Authorize the person again for a new period.");
        if (check.Failed)
        {
            return check.ToError();
        }

        representative.AuthorizedTo = lastDay;
        await parties.SaveAsync(company, cancellationToken);
        return (await ToResponsesAsync([representative], cancellationToken))[0];
    }

    public async Task<Result<IReadOnlyList<RepresentativeResponse>>> ListAsync(
        Guid companyId, DateOnly? onDay, CancellationToken cancellationToken)
    {
        if (await parties.FindAsync(companyId, cancellationToken) is not Company company)
        {
            return CompanyNotFound;
        }

        return await ToResponsesAsync(
            [.. company.Representatives
                .Where(representative => onDay is null || representative.GetPeriod().Contains(onDay.Value))
                .OrderBy(representative => representative.AuthorizedFrom)],
            cancellationToken);
    }

    private async Task<RepresentativeResponse[]> ToResponsesAsync(
        IReadOnlyList<CompanyRepresentative> representatives, CancellationToken cancellationToken)
    {
        var names = await parties.GetDisplayNamesAsync(
            [.. representatives.Select(representative => representative.PersonId).Distinct()], cancellationToken);

        return [.. representatives.Select(representative => RepresentativeResponse.From(representative, names[representative.PersonId]))];
    }
}
