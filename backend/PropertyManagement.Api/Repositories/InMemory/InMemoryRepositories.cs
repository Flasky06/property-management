using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryPartyRepository(InMemoryTable<Party> table, ICurrentOrganization organization) : IPartyRepository
{
    private readonly OrganizationRows<Party> _parties = new(table, organization);

    public Task<Party?> FindAsync(Guid partyId, CancellationToken cancellationToken) => Task.FromResult(_parties.Find(partyId));

    public Task<bool> IdentityExistsAsync(string identityKey, Guid exceptPartyId, CancellationToken cancellationToken) =>
        Task.FromResult(_parties.Where(party => party.IdentityKey == identityKey && party.Id != exceptPartyId).Count > 0);

    public Task<bool> RepresentsACompanyAsync(Guid personId, DateOnly onOrAfter, CancellationToken cancellationToken) =>
        Task.FromResult(_parties
            .Where(party => party is Company)
            .SelectMany(party => ((Company)party).Representatives)
            .Any(representative => representative.PersonId == personId
                && (representative.AuthorizedTo is null || representative.AuthorizedTo >= onOrAfter)));

    public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(
            _parties.Where(party => partyIds.Contains(party.Id)).ToDictionary(party => party.Id, party => party.DisplayName));

    public Task<Page<Party>> SearchAsync(PartySearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_parties.GetPage(
            page,
            party => (search.IncludeArchived || party.Status == RecordStatus.Active)
                && (search.Role is null || party.Roles.Contains(search.Role.Value))
                && TextFilter.Matches(search.Text, party.DisplayName, party.Email, party.MobileNumber),
            party => party.DisplayName));

    public Task SaveAsync(Party party, CancellationToken cancellationToken) => _parties.SaveAsync(party);
}

public sealed class InMemoryPropertyRepository(InMemoryTable<Property> table, ICurrentOrganization organization) : IPropertyRepository
{
    private readonly OrganizationRows<Property> _properties = new(table, organization);

    public Task<Property?> FindAsync(Guid propertyId, CancellationToken cancellationToken) => Task.FromResult(_properties.Find(propertyId));

    public Task<bool> CodeExistsAsync(string code, Guid exceptPropertyId, CancellationToken cancellationToken) =>
        Task.FromResult(_properties.Where(property => TextFilter.Same(property.Code, code) && property.Id != exceptPropertyId).Count > 0);

    public Task<bool> IsActiveOwnerAsync(Guid partyId, CancellationToken cancellationToken) =>
        Task.FromResult(_properties.Where(property => property.OwnerPartyId == partyId && property.Status == RecordStatus.Active).Count > 0);

    public Task<Page<Property>> SearchAsync(PropertySearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_properties.GetPage(
            page,
            property => (search.IncludeArchived || property.Status == RecordStatus.Active)
                && TextFilter.Matches(search.Text, property.Code, property.Name, property.City),
            property => property.Name));

    public Task SaveAsync(Property property, CancellationToken cancellationToken) => _properties.SaveAsync(property);
}

public sealed class InMemoryUnitKindRepository(InMemoryTable<UnitKind> table, ICurrentOrganization organization) : IUnitKindRepository
{
    private readonly OrganizationRows<UnitKind> _kinds = new(table, organization);

    public Task<UnitKind?> FindAsync(Guid unitKindId, CancellationToken cancellationToken) => Task.FromResult(_kinds.Find(unitKindId));

    public Task<IReadOnlyList<UnitKind>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UnitKind>>(_kinds.Where(_ => true));

    public Task SaveAsync(UnitKind kind, CancellationToken cancellationToken) => _kinds.SaveAsync(kind);
}

public sealed class InMemoryUnitCategoryRepository(InMemoryTable<UnitCategory> table, ICurrentOrganization organization) : IUnitCategoryRepository
{
    private readonly OrganizationRows<UnitCategory> _categories = new(table, organization);

    public Task<UnitCategory?> FindAsync(Guid unitCategoryId, CancellationToken cancellationToken) =>
        Task.FromResult(_categories.Find(unitCategoryId));

    public Task<bool> NameExistsAsync(Guid propertyId, string name, Guid exceptCategoryId, CancellationToken cancellationToken) =>
        Task.FromResult(_categories.Where(category =>
            category.PropertyId == propertyId && TextFilter.Same(category.Name, name) && category.Id != exceptCategoryId).Count > 0);

    public Task<IReadOnlyList<UnitCategory>> ListAsync(Guid propertyId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UnitCategory>>(_categories.Where(category => category.PropertyId == propertyId));

    public Task SaveAsync(UnitCategory category, CancellationToken cancellationToken) => _categories.SaveAsync(category);
}

public sealed class InMemoryUnitRepository(InMemoryTable<Unit> table, ICurrentOrganization organization) : IUnitRepository
{
    private readonly OrganizationRows<Unit> _units = new(table, organization);

    public Task<Unit?> FindAsync(Guid unitId, CancellationToken cancellationToken) => Task.FromResult(_units.Find(unitId));

    public Task<IReadOnlyList<Unit>> ListInUseAsync(Guid propertyId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Unit>>(
            [.. _units
                .Where(unit => unit.PropertyId == propertyId && unit.OperationalStatus != OperationalStatus.Retired)
                .OrderBy(unit => unit.UnitNumber, StringComparer.OrdinalIgnoreCase)]);

    public Task<bool> NumberExistsAsync(Guid propertyId, string unitNumber, Guid exceptUnitId, CancellationToken cancellationToken) =>
        Task.FromResult(_units.Where(unit =>
            unit.PropertyId == propertyId && TextFilter.Same(unit.UnitNumber, unitNumber) && unit.Id != exceptUnitId).Count > 0);

    public Task<Page<Unit>> SearchAsync(Guid propertyId, UnitSearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_units.GetPage(
            page,
            unit => unit.PropertyId == propertyId
                && (search.IncludeRetired || unit.OperationalStatus != OperationalStatus.Retired)
                && (search.UnitCategoryId is null || unit.UnitCategoryId == search.UnitCategoryId)
                && TextFilter.Matches(search.Text, unit.UnitNumber, unit.Block, unit.Floor),
            unit => unit.UnitNumber));

    public Task SaveAsync(Unit unit, CancellationToken cancellationToken) => _units.SaveAsync(unit);
}

public sealed class InMemoryAttributeDefinitionRepository(InMemoryTable<AttributeDefinition> table, ICurrentOrganization organization) : IAttributeDefinitionRepository
{
    private readonly OrganizationRows<AttributeDefinition> _definitions = new(table, organization);

    public Task<AttributeDefinition?> FindAsync(Guid attributeDefinitionId, CancellationToken cancellationToken) =>
        Task.FromResult(_definitions.Find(attributeDefinitionId));

    public Task<IReadOnlyList<AttributeDefinition>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AttributeDefinition>>(_definitions.Where(_ => true));

    public Task SaveAsync(AttributeDefinition definition, CancellationToken cancellationToken) => _definitions.SaveAsync(definition);
}

public sealed class InMemoryListPriceRepository(InMemoryTable<ListPrice> table, ICurrentOrganization organization) : IListPriceRepository
{
    private readonly OrganizationRows<ListPrice> _prices = new(table, organization);

    public Task<ListPrice?> FindAsync(Guid listPriceId, CancellationToken cancellationToken) => Task.FromResult(_prices.Find(listPriceId));

    public Task<IReadOnlyList<ListPrice>> ListForCategoryAsync(Guid unitCategoryId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ListPrice>>(_prices.Where(price => price.UnitCategoryId == unitCategoryId));

    public Task<IReadOnlyList<ListPrice>> ListForUnitAsync(Guid unitId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ListPrice>>(_prices.Where(price => price.UnitId == unitId));

    public Task<bool> ExistForChargeAsync(Guid chargeTypeId, CancellationToken cancellationToken) =>
        Task.FromResult(_prices.Where(price => price.ChargeTypeId == chargeTypeId && price.Voided is null).Count > 0);

    public Task SaveAsync(ListPrice price, CancellationToken cancellationToken) => _prices.SaveAsync(price);
}

public sealed class InMemoryPaymentMethodRepository(
    InMemoryTable<PaymentMethod> table, ICurrentOrganization organization) : IPaymentMethodRepository
{
    private readonly OrganizationRows<PaymentMethod> _methods = new(table, organization);

    public Task<PaymentMethod?> FindAsync(Guid paymentMethodId, CancellationToken cancellationToken) =>
        Task.FromResult(_methods.Find(paymentMethodId));

    public Task<IReadOnlyList<PaymentMethod>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PaymentMethod>>(_methods.Where(_ => true));

    public Task SaveAsync(PaymentMethod method, CancellationToken cancellationToken) => _methods.SaveAsync(method);
}

public sealed class InMemoryChargeTypeRepository(InMemoryTable<ChargeType> table, ICurrentOrganization organization) : IChargeTypeRepository
{
    private readonly OrganizationRows<ChargeType> _chargeTypes = new(table, organization);

    public Task<ChargeType?> FindAsync(Guid chargeTypeId, CancellationToken cancellationToken) =>
        Task.FromResult(_chargeTypes.Find(chargeTypeId));

    public Task<IReadOnlyList<ChargeType>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChargeType>>(_chargeTypes.Where(_ => true));

    public Task SaveAsync(ChargeType chargeType, CancellationToken cancellationToken) => _chargeTypes.SaveAsync(chargeType);
}

internal static class TextFilter
{
    public static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    public static bool Matches(string? search, params string?[] values) =>
        string.IsNullOrWhiteSpace(search)
        || values.Any(value => value?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true);
}
