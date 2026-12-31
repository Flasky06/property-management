using PropertyManagement.Entities;
using PropertyManagement.Repositories;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Services;

/// <summary>Someone a message is for, with what goes in their fields. A field they have nothing for is left out.</summary>
public sealed record Addressee(Party Party, IReadOnlyDictionary<string, string> Fields);

/// <summary>Works out from the leases who a message is for.</summary>
public sealed class AudienceReader(
    IPartyRepository parties,
    IPropertyRepository properties,
    ILeaseRepository leases,
    IOrganizationRepository organizations,
    ICurrentOrganization organization)
{
    /// <summary>
    /// Tenants are those on a signed lease that has not ended, including one that starts later. Each person appears once,
    /// however many rooms they rent.
    /// </summary>
    /// <param name="partyId">An existing party, when the audience is one party.</param>
    /// <param name="propertyId">An existing property, when the audience is one property.</param>
    public async Task<IReadOnlyList<Addressee>> ReadAsync(
        AudienceType audience, Guid? partyId, Guid? propertyId, CancellationToken cancellationToken)
    {
        var today = organization.Today;
        var open = (audience == AudienceType.Party
                ? await leases.ListSignedForPartyAsync(partyId!.Value, cancellationToken)
                : await leases.ListSignedAsync(
                    audience == AudienceType.Property ? propertyId : null, new DateRange(today, null), cancellationToken))
            .Where(lease => lease.IsOpenOn(today))
            .OrderBy(lease => lease.StartsOn)
            .ThenBy(lease => lease.Number)
            .ToList();
        var leasesOfTenant = open
            .SelectMany(lease => lease.GetTermsOn(today).Tenants.Select(tenant => (tenant.PartyId, Lease: lease)))
            .ToLookup(let => let.PartyId, let => let.Lease);

        var propertyNames = new Dictionary<Guid, string>();
        foreach (var id in open.Select(lease => lease.PropertyId).Distinct())
        {
            propertyNames[id] = (await properties.FindAsync(id, cancellationToken))!.Name;
        }

        var organizationName = (await organizations.FindAsync(organization.Id, cancellationToken))!.Name;
        var partyIds = audience == AudienceType.Party ? [partyId!.Value] : leasesOfTenant.Select(tenant => tenant.Key);
        List<Addressee> addressees = [];
        foreach (var id in partyIds)
        {
            var party = (await parties.FindAsync(id, cancellationToken))!;
            addressees.Add(new Addressee(party, FillFields(party, [.. leasesOfTenant[id]])));
        }

        // Always in the same order, so that a preview and the sending after it can be compared.
        return [.. addressees.OrderBy(addressee => addressee.Party.DisplayName).ThenBy(addressee => addressee.Party.Id)];

        Dictionary<string, string> FillFields(Party party, IReadOnlyList<Lease> theirs)
        {
            var fields = new Dictionary<string, string>
            {
                [MessageFields.FirstName] = party is Individual person ? person.FirstName : party.DisplayName,
                [MessageFields.Name] = party.DisplayName,
                [MessageFields.OrganizationName] = organizationName,
            };
            if (theirs.Count > 0)
            {
                fields[MessageFields.PropertyName] = Join(theirs.Select(lease => propertyNames[lease.PropertyId]));
                fields[MessageFields.UnitName] = Join(theirs.SelectMany(lease => lease.Units).Select(unit => unit.Name));
                fields[MessageFields.LeaseNumber] = Join(theirs.Select(lease => lease.Reference!));
                fields[MessageFields.StartDate] = Join(theirs.Select(lease => Text($"{lease.StartsOn:d MMMM yyyy}")));
                fields[MessageFields.DueDay] = Join(theirs.Select(lease => Text($"{lease.GetTermsOn(today).DueDay}")));
            }

            return fields;
        }
    }

    private static string Join(IEnumerable<string> values) => string.Join(", ", values.Distinct());
}
