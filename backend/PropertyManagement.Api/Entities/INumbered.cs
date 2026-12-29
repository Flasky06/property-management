namespace PropertyManagement.Entities;

/// <summary>A record people refer to by number. Each organization has its own numbers, without gaps.</summary>
public interface INumbered
{
    int? Number { get; set; }
}
