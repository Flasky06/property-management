using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryMessageTemplateRepository(InMemoryTable<MessageTemplate> table, ICurrentOrganization organization)
    : IMessageTemplateRepository
{
    private readonly OrganizationRows<MessageTemplate> _templates = new(table, organization);

    public Task<MessageTemplate?> FindAsync(Guid templateId, CancellationToken cancellationToken) =>
        Task.FromResult(_templates.Find(templateId));

    public Task<IReadOnlyList<MessageTemplate>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MessageTemplate>>(_templates.Where(_ => true));

    public Task SaveAsync(MessageTemplate template, CancellationToken cancellationToken) => _templates.SaveAsync(template);
}

public sealed class InMemoryNotificationRepository(InMemoryTable<Notification> table, ICurrentOrganization organization)
    : INotificationRepository
{
    private readonly OrganizationRows<Notification> _notifications = new(table, organization);

    public Task<Notification?> FindAsync(Guid notificationId, CancellationToken cancellationToken) =>
        Task.FromResult(_notifications.Find(notificationId));

    public Task<Page<Notification>> SearchAsync(NotificationSearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_notifications.GetPage(
            page,
            notification =>
                (search.PartyId is null || notification.Deliveries.Exists(delivery => delivery.PartyId == search.PartyId))
                && (search.Kind is null || notification.Kind == search.Kind)
                && (search.Status is null || notification.Status == search.Status),
            found => found.OrderByDescending(notification => notification.CreatedAt).ThenByDescending(notification => notification.Id)));

    public Task SaveAsync(Notification notification, CancellationToken cancellationToken) => _notifications.SaveAsync(notification);
}
