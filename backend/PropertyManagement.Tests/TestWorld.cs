using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using PropertyManagement.Repositories.InMemory;
using PropertyManagement.Services;

namespace PropertyManagement.Tests;

/// <summary>Every service, wired to in-memory storage. Each test makes its own, so tests cannot affect each other.</summary>
internal sealed class TestWorld
{
    public static readonly DateOnly Today = new(2027, 1, 15);

    private readonly IChargeTypeRepository _chargeTypes;

    public TestWorld()
    {
        var parties = new InMemoryPartyRepository(new(), Organization);
        var properties = new InMemoryPropertyRepository(new(), Organization);
        var unitKinds = new InMemoryUnitKindRepository(new(), Organization);
        var categories = new InMemoryUnitCategoryRepository(new(), Organization);
        var units = new InMemoryUnitRepository(new(), Organization);
        var definitions = new InMemoryAttributeDefinitionRepository(new(), Organization);
        OpenLeases = new TestLeases(new InMemoryLeaseRepository(new(), units, Organization));
        _chargeTypes = new InMemoryChargeTypeRepository(new(), Organization);
        var voiding = new Voiding(new TestUserOnDuty(), TimeProvider.System);

        Parties = new PartyService(parties, properties, OpenLeases, Organization, voiding);
        Representatives = new CompanyRepresentativeService(parties, Organization);
        Properties = new PropertyService(properties, parties, OpenLeases, Organization);
        UnitKinds = new UnitKindService(unitKinds, Organization);
        Categories = new UnitCategoryService(categories, properties, unitKinds, definitions, Organization);
        Units = new UnitService(units, categories, properties, unitKinds, definitions, OpenLeases, Organization);
        Attributes = new AttributeDefinitionService(definitions, Organization);
        var prices = new InMemoryListPriceRepository(new(), Organization);
        Prices = new ListPriceService(
            prices, categories, units, properties, _chargeTypes, Organization, voiding);
        ChargeTypes = new ChargeTypeService(_chargeTypes, prices, Organization);
        var bills = new InMemoryUtilityBillRepository(new(), Organization);
        var invoices = new InMemoryInvoiceRepository(new(), Organization);
        var payments = new InMemoryPaymentRepository(new(), Organization);
        var methods = new InMemoryPaymentMethodRepository(new(), Organization);
        var writeOffs = new InMemoryWriteOffRepository(new(), Organization);
        var accounts = new LeaseAccountReader(invoices, payments, writeOffs);
        UtilityBills = new UtilityBillService(
            bills, invoices, units, properties, _chargeTypes, Prices, OpenLeases, Organization, voiding, TimeProvider.System);
        Leases = new LeaseService(
            OpenLeases, new LeaseTermsReader(parties, units, _chargeTypes, Prices, Organization), properties, bills, invoices, payments, Organization, voiding, TimeProvider.System);
        Invoices = new InvoiceService(invoices, OpenLeases, bills, properties, accounts, Organization, voiding, TimeProvider.System);
        Payments = new PaymentService(payments, methods, OpenLeases, accounts, Organization, voiding, TimeProvider.System);
        WriteOffs = new WriteOffService(writeOffs, OpenLeases, accounts, Organization, voiding, TimeProvider.System);
        Accounts = new RentAccountService(OpenLeases, units, parties, properties, accounts, Organization);
        Occupancy = new OccupancyService(properties, units, OpenLeases, Organization);
        PaymentMethods = new PaymentMethodService(methods, Organization);
    }

    public TestOrganization Organization { get; } = new();

    public TestLeases OpenLeases { get; }

    public ILeaseService Leases { get; }

    public IOccupancyService Occupancy { get; }

    public IInvoiceService Invoices { get; }

    public IPaymentService Payments { get; }

    public IWriteOffService WriteOffs { get; }

    public IRentAccountService Accounts { get; }

    public IPartyService Parties { get; }

    public ICompanyRepresentativeService Representatives { get; }

    public IPropertyService Properties { get; }

    public IUnitKindService UnitKinds { get; }

    public IUnitCategoryService Categories { get; }

    public IUnitService Units { get; }

    public IAttributeDefinitionService Attributes { get; }

    public IListPriceService Prices { get; }

    public IChargeTypeService ChargeTypes { get; }

    public IPaymentMethodService PaymentMethods { get; }

    public IUtilityBillService UtilityBills { get; }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async Task<PartyResponse> AddPersonAsync(string lastName = "Person", params PartyRole[] roles) =>
        (await Parties.RegisterIndividualAsync(
            PersonRequest(lastName) with { Roles = roles }, Cancellation)).Value;

    /// <summary>Someone with everything a tenant needs. Every test person has the same ID number, which is confirmed as intended.</summary>
    public static NewIndividualRequest PersonRequest(string lastName = "Person") => new()
    {
        FirstName = "Test",
        LastName = lastName,
        Email = "person@example.test",
        MobileNumber = "0700000003",
        NationalityCode = "ke",
        Gender = Gender.Female,
        DateOfBirth = new DateOnly(1990, 5, 17),
        IdDocumentType = IdDocumentType.NationalId,
        IdDocumentNumber = "TEST-1",
        AllowDuplicateIdentity = true,
    };

    public async Task<PartyResponse> AddCompanyAsync(string legalName = "Test Traders Ltd", params PartyRole[] roles) =>
        (await Parties.RegisterCompanyAsync(
            new NewCompanyRequest { LegalName = legalName, Email = "company@example.test", MobileNumber = "0700000004", Roles = roles }, Cancellation)).Value;

    public static PropertyRequest PropertyRequest(string code = "P1", PropertyType type = PropertyType.Residential, Guid? ownerId = null) => new()
    {
        Code = code,
        Name = "Test House",
        PropertyType = type,
        OwnerPartyId = ownerId,
        AddressLine = "1 Test Road",
        City = "Testville",
        CountryCode = "KE",
    };

    public async Task<PropertyResponse> AddPropertyAsync(
        string code = "P1", PropertyType type = PropertyType.Residential, Guid? ownerId = null) =>
        (await Properties.CreateAsync(PropertyRequest(code, type, ownerId), Cancellation)).Value;

    public async Task<Guid> GetKindIdAsync(string code)
    {
        await UnitKinds.AddMissingDefaultsAsync(Cancellation);
        return (await UnitKinds.ListAsync(Cancellation)).Single(kind => kind.Code == code).Id;
    }

    public async Task<UnitCategoryResponse> AddCategoryAsync(
        Guid propertyId, string kindCode = "APARTMENT", LettingMode lettingMode = LettingMode.WholeUnit, string? name = null) =>
        (await Categories.CreateAsync(
            propertyId,
            new NewUnitCategoryRequest { Name = name ?? kindCode, UnitKindId = await GetKindIdAsync(kindCode), LettingMode = lettingMode },
            Cancellation)).Value;

    public async Task<UnitResponse> AddUnitAsync(UnitCategoryResponse category, string number = "A1") =>
        (await Units.CreateAsync(
            category.PropertyId, new UnitRequest { UnitCategoryId = category.Id, UnitNumber = number }, Cancellation)).Value;

    /// <summary>A property with one category and one unit in it.</summary>
    public async Task<UnitResponse> AddUnitAsync(string kindCode = "APARTMENT", LettingMode lettingMode = LettingMode.WholeUnit) =>
        await AddUnitAsync(await AddCategoryAsync((await AddPropertyAsync()).Id, kindCode, lettingMode));

    public async Task<AttributeDefinitionResponse> AddAttributeAsync(
        string code, AttributeDataType dataType = AttributeDataType.Number, UsageClass? usageClass = null) =>
        (await Attributes.CreateAsync(
            new AttributeDefinitionRequest { Code = code, Name = code, DataType = dataType, UsageClass = usageClass }, Cancellation)).Value;

    public async Task<Guid> GetChargeIdAsync(ChargeCategory category)
    {
        await ChargeTypes.AddMissingDefaultsAsync(Cancellation);
        return (await ChargeTypes.ListAsync(Cancellation)).Single(charge => charge.Category == category).Id;
    }

    public async Task<ListPriceRequest> RentAsync(
        decimal amount, DateOnly from, int? count = 1, IntervalUnit? unit = IntervalUnit.Month, LettingMode? lettingMode = null) => new()
        {
            ChargeTypeId = await GetChargeIdAsync(ChargeCategory.BaseRent),
            LettingMode = lettingMode,
            Amount = amount,
            CurrencyCode = "KES",
            IntervalCount = count,
            IntervalUnit = unit,
            EffectiveFrom = from,
        };
}

internal sealed class TestOrganization : ICurrentOrganization
{
    public int Id { get; set; } = 1;

    public DateOnly Today { get; set; } = TestWorld.Today;

    public string CurrencyCode { get; set; } = "KES";
}

internal sealed class TestUserOnDuty : ICurrentUser
{
    public static readonly Guid UserId = Guid.NewGuid();

    public Guid Id => UserId;

    public Guid SessionId => Guid.Empty;

    public IReadOnlyCollection<string> Permissions => [];
}

/// <summary>The real storage, but adding the ID of a party, property, unit or space here also says it has an open lease.</summary>
internal sealed class TestLeases(ILeaseRepository leases) : ILeaseRepository
{
    public HashSet<Guid> Open { get; } = [];

    public Task<Lease?> FindAsync(Guid leaseId, CancellationToken cancellationToken) => leases.FindAsync(leaseId, cancellationToken);

    public Task<Page<Lease>> SearchAsync(LeaseSearch search, PageRequest page, CancellationToken cancellationToken) =>
        leases.SearchAsync(search, page, cancellationToken);

    public Task<IReadOnlyList<Lease>> ListSignedAsync(Guid? propertyId, DateRange days, CancellationToken cancellationToken) =>
        leases.ListSignedAsync(propertyId, days, cancellationToken);

    public Task<IReadOnlyList<Lease>> ListSignedForUnitAsync(Guid unitId, CancellationToken cancellationToken) =>
        leases.ListSignedForUnitAsync(unitId, cancellationToken);

    public Task<IReadOnlyList<Lease>> ListSignedForPartyAsync(Guid partyId, CancellationToken cancellationToken) =>
        leases.ListSignedForPartyAsync(partyId, cancellationToken);

    public Task SaveAsync(Lease lease, CancellationToken cancellationToken) => leases.SaveAsync(lease, cancellationToken);

    public Task<Lease?> SaveUnlessTakenAsync(Lease lease, CancellationToken cancellationToken) =>
        leases.SaveUnlessTakenAsync(lease, cancellationToken);

    public Task<bool> PartyHasOpenLeaseAsync(Guid partyId, PartyRole? role, CancellationToken cancellationToken) =>
        IsOpenAsync(partyId, leases.PartyHasOpenLeaseAsync(partyId, role, cancellationToken));

    public Task<bool> PropertyHasOpenLeaseAsync(Guid propertyId, CancellationToken cancellationToken) =>
        IsOpenAsync(propertyId, leases.PropertyHasOpenLeaseAsync(propertyId, cancellationToken));

    public Task<bool> UnitHasOpenLeaseAsync(Guid unitId, CancellationToken cancellationToken) =>
        IsOpenAsync(unitId, leases.UnitHasOpenLeaseAsync(unitId, cancellationToken));

    public Task<bool> SpaceHasOpenLeaseAsync(Guid unitSpaceId, CancellationToken cancellationToken) =>
        IsOpenAsync(unitSpaceId, leases.SpaceHasOpenLeaseAsync(unitSpaceId, cancellationToken));

    private async Task<bool> IsOpenAsync(Guid id, Task<bool> stored) => await stored || Open.Contains(id);
}

internal static class Expect
{
    public static void Fails<T>(Result<T> result, string code) => Assert.Equal(code, result.Error?.Code);

    public static void Fails(Result result, string code) => Assert.Equal(code, result.Error?.Code);

    /// <summary>Checks that exactly these fields were rejected.</summary>
    public static void Invalid<T>(Result<T> result, params string[] fields) =>
        Assert.Equal(fields.Order(), (result.Error?.Fields?.Keys ?? []).Order());
}
