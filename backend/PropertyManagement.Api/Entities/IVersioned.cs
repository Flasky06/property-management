namespace PropertyManagement.Entities;

/// <summary>A record that two people may have open at the same time.</summary>
public interface IVersioned
{
    /// <summary>Goes up by one at every save. Storage sets it, and refuses a record that was read before the latest save.</summary>
    int Version { get; set; }
}
