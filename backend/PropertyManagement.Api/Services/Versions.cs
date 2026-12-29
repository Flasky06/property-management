using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Services;

public static class Versions
{
    public static readonly Error Changed = Error.Conflict(
        "record.changed", "Someone else changed this after you opened it. Reload it to see their change, then make yours again.");

    /// <param name="opened">The version the person was looking at. Null if the client did not say.</param>
    internal static bool ChangedSince(this IVersioned record, int? opened) => opened is not null && opened != record.Version;
}
