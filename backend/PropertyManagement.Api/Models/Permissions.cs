namespace PropertyManagement.Models;

/// <summary>What a role can allow. Endpoints ask for these, never for a role by name.</summary>
public static class Permissions
{
    public const string PartiesView = "parties.view";
    public const string PartiesManage = "parties.manage";
    public const string PropertiesView = "properties.view";
    public const string PropertiesManage = "properties.manage";
    public const string PricesManage = "prices.manage";

    /// <summary>Shows who rents each room, so it is separate from seeing properties.</summary>
    public const string LeasesView = "leases.view";
    public const string LeasesManage = "leases.manage";

    /// <summary>See what tenants were charged, what they paid and what they owe, and who had each room before.</summary>
    public const string BillingView = "billing.view";

    /// <summary>Make and void invoices, and record and void payments.</summary>
    public const string BillingManage = "billing.manage";

    /// <summary>
    /// Decide not to collect what a tenant owes. Separate, because a write-off could hide a payment that was never recorded.
    /// </summary>
    public const string BillingWriteOff = "billing.write_off";

    /// <summary>Enter meter readings and other utility bills, and void them.</summary>
    public const string UtilitiesManage = "utilities.manage";

    /// <summary>See the message templates, and what was sent to whom.</summary>
    public const string MessagesView = "messages.view";

    /// <summary>Write message templates. Separate from sending them.</summary>
    public const string MessagesWrite = "messages.write";

    /// <summary>Send messages, and approve those another person made.</summary>
    public const string MessagesSend = "messages.send";

    public const string SettingsManage = "settings.manage";
    public const string UsersManage = "users.manage";

    /// <summary>The trail has old and new values of every kind of record, so this shows more than any other permission.</summary>
    public const string TrailView = "trail.view";

    public static readonly IReadOnlyList<string> All =
    [
        PartiesView, PartiesManage, PropertiesView, PropertiesManage, PricesManage,
        LeasesView, LeasesManage, BillingView, BillingManage, BillingWriteOff, UtilitiesManage,
        MessagesView, MessagesWrite, MessagesSend, SettingsManage, UsersManage, TrailView,
    ];
}
