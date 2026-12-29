using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

/// <summary>
/// Lets changes that could disturb each other happen one after the other, so each one sees what the last one saved. With a
/// database this becomes a lock inside the transaction, which also works across several servers.
/// </summary>
public interface ITurns
{
    /// <param name="about">One of <see cref="TurnFor"/>. Other changes about the same thing wait.</param>
    /// <returns>Dispose it when everything is saved.</returns>
    /// <exception cref="BusyException">The turn did not come within half a minute.</exception>
    Task<IDisposable> WaitAsync(string about, CancellationToken cancellationToken);
}

/// <summary>
/// What a change can be about. A change that needs several turns takes them in the order below. Otherwise two changes could
/// wait for each other forever.
/// </summary>
public static class TurnFor
{
    /// <param name="organizationId">Null for the platform's own records, which come before a client's.</param>
    public static string Client(int? organizationId) => organizationId is null ? "platform" : $"client {organizationId}";

    /// <summary>For adding people, because an email or mobile number can be used once across all clients.</summary>
    public static string NewAccounts => "new accounts";

    /// <summary>For one person's password and sessions, which their clients share.</summary>
    public static string Account(Guid userId) => $"account {userId}";
}
