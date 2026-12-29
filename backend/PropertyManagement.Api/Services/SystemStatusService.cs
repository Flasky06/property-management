using PropertyManagement.Models;

namespace PropertyManagement.Services;

public interface ISystemStatusService
{
    SystemStatusResponse GetStatus();
}

public sealed class SystemStatusService(TimeProvider clock) : ISystemStatusService
{
    private static readonly string Version =
        typeof(SystemStatusService).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    public SystemStatusResponse GetStatus() => new(Version, clock.GetUtcNow());
}
