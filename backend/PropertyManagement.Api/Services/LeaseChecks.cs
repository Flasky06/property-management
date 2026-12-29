using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

internal static class LeaseChecks
{
    /// <summary>A lease that can be invoiced and paid for. It may have ended, because the tenant can still owe money.</summary>
    public static async Task<Result<Lease>> FindSignedAsync(this ILeaseRepository leases, Guid leaseId, CancellationToken cancellationToken) =>
        await leases.FindAsync(leaseId, cancellationToken) switch
        {
            null => LeaseService.NotFound,
            { Voided: not null } => LeaseService.AlreadyVoided,
            { SignedOn: null } => LeaseService.NotSigned,
            var lease => lease,
        };
}
