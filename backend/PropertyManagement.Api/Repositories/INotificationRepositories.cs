using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

public interface IMessageTemplateRepository
{
    Task<MessageTemplate?> FindAsync(Guid templateId, CancellationToken cancellationToken);

    /// <summary>Includes voided ones.</summary>
    Task<IReadOnlyList<MessageTemplate>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(MessageTemplate template, CancellationToken cancellationToken);
}

public interface INotificationRepository
{
    Task<Notification?> FindAsync(Guid notificationId, CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<Page<Notification>> SearchAsync(NotificationSearch search, PageRequest page, CancellationToken cancellationToken);

    Task SaveAsync(Notification notification, CancellationToken cancellationToken);
}
