using PropertyManagement.Models;

namespace PropertyManagement.Services;

/// <summary>Sends an email or a text message.</summary>
public interface IMessageSender
{
    Task SendAsync(OutgoingMessage message, CancellationToken cancellationToken);
}
