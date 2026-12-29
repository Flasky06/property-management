namespace PropertyManagement.Services;

/// <summary>The organization this request or job is working for.</summary>
public interface ICurrentOrganization
{
    int Id { get; }

    /// <summary>Today's date in the organization's own time zone.</summary>
    DateOnly Today { get; }

    /// <summary>The currency for a price that does not state its own.</summary>
    string CurrencyCode { get; }
}
