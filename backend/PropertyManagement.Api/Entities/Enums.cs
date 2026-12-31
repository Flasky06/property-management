namespace PropertyManagement.Entities;

// Organizations

public enum OrganizationType { Landlord, Agency, PropertyManager }

/// <summary>For people who run the platform. Neither role gives access to any client's data.</summary>
public enum PlatformRole { SuperAdmin, TeamMember }

public enum InvitationKind { Client, Staff, TeamMember }

public enum MessageChannel { Email, Sms }

public enum PlatformInvoiceStatus { Draft, Sent, Paid, Void }

public enum TrailAction { Added, Changed, Voided, SignedIn, SignInFailed, SignedOut }

// Documents

public enum DocumentOwner { Party, User, Property, Unit, Lease, Payment }

// Parties

public enum PartyType { Individual, Company }

public enum PartyRole { Tenant, Owner, Guarantor }

public enum Gender { Male, Female, Other }

public enum IdDocumentType { NationalId, Passport, AlienId, MilitaryId, Other }

public enum RecordStatus { Active, Archived }

// Properties

/// <summary>A label for the building. Rental rules never depend on it, because one building can hold both.</summary>
public enum PropertyType { Residential, Commercial, MixedUse }

/// <summary>What a unit is used for. Comes from its kind, not from the property.</summary>
public enum UsageClass { Residential, Commercial }

public enum LettingMode
{
    WholeUnit,
    /// <summary>Beds or desks in the unit are let separately.</summary>
    BySpace,
}

public enum OperationalStatus { Available, OutOfService, Retired }

public enum AttributeDataType { Text, Number, Date, YesNo }

// Charges

public enum ChargeCategory { BaseRent, SecurityDeposit, ServiceCharge, Utility, Parking, Maintenance, Other }

/// <summary>Whether a charge is paid before or after the period it covers.</summary>
public enum BillingTiming { Advance, Arrears }

public enum ChargeCalculation { Fixed, PerArea, Usage }

public enum PaymentMethodKind { Cash, BankTransfer, MobileMoney, Card, Cheque, Other }

public enum IntervalUnit { Week, Month, Year }

// Leases

/// <summary>Worked out from the lease's dates, never stored.</summary>
public enum LeaseStatus { Draft, Upcoming, Active, Ended, Void }

/// <summary>How a late payment penalty or a rent increase is worked out.</summary>
public enum AdjustmentKind { Percentage, Amount }

// Billing

/// <summary>Worked out from the payments, never stored.</summary>
/// <summary>WrittenOff means nothing is left to pay, although not all of it was paid.</summary>
public enum InvoiceStatus { Unpaid, PartlyPaid, Overdue, Paid, WrittenOff, Void }

// Notifications

/// <summary>What a message is for. It decides which fields its wording may use, and whether a second person approves it.</summary>
public enum MessageKind { Welcome, GeneralNotice, PaymentMethodChange }

public enum AudienceType { Party, Property, AllTenants }

public enum NotificationStatus { AwaitingApproval, Released, Void }

/// <summary>Recorded means handed over for sending. With no email or text provider yet, nothing reaches anyone.</summary>
public enum DeliveryStatus { Waiting, Recorded, Failed }
