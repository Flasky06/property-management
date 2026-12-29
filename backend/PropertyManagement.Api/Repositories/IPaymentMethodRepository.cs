using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

public interface IPaymentMethodRepository
{
    Task<PaymentMethod?> FindAsync(Guid paymentMethodId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PaymentMethod>> ListAsync(CancellationToken cancellationToken);

    Task SaveAsync(PaymentMethod method, CancellationToken cancellationToken);
}
