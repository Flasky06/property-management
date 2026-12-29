using PropertyManagement.Entities;

namespace PropertyManagement.Services;

/// <summary>
/// Set once for each request or job. Until then, reading it fails, so code that runs without an
/// organization stops instead of reading everyone's data.
/// </summary>
public sealed class CurrentOrganization(TimeProvider clock) : ICurrentOrganization
{
    private Organization? _organization;

    public int Id => Organization.Id;

    /// <summary>Null when the work is not for one client, such as the platform team's.</summary>
    public int? ChosenId => _organization?.Id;

    public DateOnly Today => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(Organization.TimeZone)).DateTime);

    public string CurrencyCode => Organization.CurrencyCode;

    private Organization Organization =>
        _organization ?? throw new InvalidOperationException("No organization has been chosen for this work.");

    public void Use(Organization organization)
    {
        if (_organization is not null)
        {
            throw new InvalidOperationException("The organization cannot change during a request.");
        }

        _organization = organization;
    }
}
