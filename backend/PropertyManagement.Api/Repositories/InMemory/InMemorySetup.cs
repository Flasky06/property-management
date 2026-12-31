using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

/// <summary>Lets the API run before there is a database. Everything is lost on restart, so this is for development only.</summary>
public static class InMemorySetup
{
    public static IServiceCollection AddInMemoryStorage(this IServiceCollection services) => services
        .AddSingleton(typeof(InMemoryTable<>))
        .AddSingleton<ITrailRepository, InMemoryTrailRepository>()
        .AddSingleton<ITurns, InMemoryTurns>()
        .AddSingleton<ISavedAnswerRepository, InMemorySavedAnswers>()
        .AddSingleton<RecordedMessages>()
        .AddSingleton<IMessageSender>(provider => provider.GetRequiredService<RecordedMessages>())
        .AddScoped<IInvitationRepository, InMemoryInvitationRepository>()
        .AddScoped<IPlatformStatisticsRepository, InMemoryPlatformStatistics>()
        .AddScoped<IPlatformInvoiceRepository, InMemoryPlatformInvoiceRepository>()
        .AddScoped<IUserRepository, InMemoryUserRepository>()
        .AddScoped<IOrganizationRepository, InMemoryOrganizationRepository>()
        .AddScoped<ISessionRepository, InMemorySessionRepository>()
        .AddScoped<IMembershipRepository, InMemoryMembershipRepository>()
        .AddScoped<IRoleRepository, InMemoryRoleRepository>()
        .AddSingleton<IFileStore, InMemoryFileStore>()
        .AddScoped<IDocumentRepository, InMemoryDocumentRepository>()
        .AddScoped<IPartyRepository, InMemoryPartyRepository>()
        .AddScoped<IPropertyRepository, InMemoryPropertyRepository>()
        .AddScoped<IUnitKindRepository, InMemoryUnitKindRepository>()
        .AddScoped<IUnitCategoryRepository, InMemoryUnitCategoryRepository>()
        .AddScoped<IUnitRepository, InMemoryUnitRepository>()
        .AddScoped<IAttributeDefinitionRepository, InMemoryAttributeDefinitionRepository>()
        .AddScoped<IListPriceRepository, InMemoryListPriceRepository>()
        .AddScoped<IChargeTypeRepository, InMemoryChargeTypeRepository>()
        .AddScoped<IPaymentMethodRepository, InMemoryPaymentMethodRepository>()
        .AddScoped<IUtilityBillRepository, InMemoryUtilityBillRepository>()
        .AddScoped<ILeaseRepository, InMemoryLeaseRepository>()
        .AddScoped<IInvoiceRepository, InMemoryInvoiceRepository>()
        .AddScoped<IPaymentRepository, InMemoryPaymentRepository>()
        .AddScoped<IWriteOffRepository, InMemoryWriteOffRepository>()
        .AddScoped<IMessageTemplateRepository, InMemoryMessageTemplateRepository>()
        .AddScoped<INotificationRepository, InMemoryNotificationRepository>();

    /// <summary>Adds the test accounts from the DevelopmentAccounts setting, so there is someone to sign in as.</summary>
    public static async Task AddStartingDataAsync(IServiceProvider services, IConfiguration configuration)
    {
        var accounts = configuration.GetRequiredSection("DevelopmentAccounts").Get<DevelopmentAccounts>()!;
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var passwords = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

        await users.SaveAsync(
            new User
            {
                Email = accounts.SuperAdmin.Email,
                FirstName = "Development",
                LastName = "Super Admin",
                MobileNumber = accounts.SuperAdmin.MobileNumber,
                PasswordHash = passwords.Hash(accounts.SuperAdmin.Password),
                PlatformRole = PlatformRole.SuperAdmin,
                IsEmailConfirmed = true,
            },
            CancellationToken.None);

        // Saved first so that it does not have to change its password.
        await users.SaveAsync(
            new User
            {
                Email = accounts.Administrator.Email,
                FirstName = "Development",
                LastName = "Administrator",
                MobileNumber = accounts.Administrator.MobileNumber,
                PasswordHash = passwords.Hash(accounts.Administrator.Password),
                IsEmailConfirmed = true,
            },
            CancellationToken.None);

        var created = await scope.ServiceProvider.GetRequiredService<IOrganizationService>().CreateAsync(
            new NewOrganizationRequest
            {
                Name = "Development Landlord",
                Type = OrganizationType.Landlord,
                TimeZone = accounts.TimeZone,
                AdministratorEmail = accounts.Administrator.Email,
                AdministratorFirstName = "Development",
                AdministratorLastName = "Administrator",
                AdministratorMobileNumber = accounts.Administrator.MobileNumber,
            },
            CancellationToken.None);
        if (!created.IsSuccess)
        {
            throw new InvalidOperationException($"The development organization could not be created: {created.Error.Code}");
        }
    }

    private sealed record DevelopmentAccounts(Account SuperAdmin, Account Administrator, string TimeZone);

    private sealed record Account(string Email, string MobileNumber, string Password);
}
