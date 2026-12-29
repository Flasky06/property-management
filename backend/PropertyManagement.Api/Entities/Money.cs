namespace PropertyManagement.Entities;

public static class Money
{
    /// <summary>Every amount has to be below this, so a mistyped one is caught.</summary>
    public const decimal Limit = 1_000_000_000_000m;

    /// <summary>To cents, with halves away from zero. Every amount is rounded this way, once.</summary>
    public static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
