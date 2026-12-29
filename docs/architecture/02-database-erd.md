# 2. Database design

Status: **parked draft**. The backend is being built first, so this will be corrected to match the finished models before anything is created from it. Users, parties, list prices, leases, utility bills, and the first diagram in section 7 (invoices, payments and write-offs) already match the code. Deposits, penalties and notifications do not exist yet, and the last two have no tables here. It has not been tested against SQL Server. Read [the architecture specification](01-architecture-specification.md) first for the vocabulary.

## 1. Conventions

These apply to every table, so the diagrams do not repeat them.

- **Voiding.** Nothing is deleted. `Document`, `ListPrice`, `UtilityBill`, `Lease`, `LeaseTerms`, `Invitation`, `PlatformInvoice`, `Invoice`, `Payment` and `WriteOff` each have `VoidedByUserId`, `VoidedAt` and `VoidReason`, all empty or all filled in. So does `PartyRole`, so a role can be voided and given again. A team member's voided places are kept in `VoidedTeamPlace`. The diagrams leave these columns out.
- **Organization key.** Every table starts with `OrganizationId int`. The primary key is `(OrganizationId, <keys shown>)`, and every foreign key includes `OrganizationId`. The exceptions are `Organization`, `User`, `UserSession`, `Invitation` and `PlatformInvoice`, which belong to the platform, and `TrailEntry` and `OutboxMessage`, where it is an ordinary optional column.
- **Row details.** `CreatedAt`, `CreatedByUserId`, `UpdatedAt`, `UpdatedByUserId` and `Version` exist on every table and are not drawn. The user trail has the full history. `Version` is a whole number that goes up by one with each save. An edit updates the row only `WHERE Version = @opened`, so an old copy changes nothing and the API answers `409`.
- **IDs.** `uuid` is a `uniqueidentifier` made by `EntityId.New()` in the API, which puts the time in the last bytes. Do not use `Guid.CreateVersion7()`: SQL Server sorts GUIDs by their last bytes first, so those values would arrive in effectively random order and fragment the index.
- **Types.** `date` is `date`, `datetime` is `datetime2` in UTC, `money` is `decimal(19,4)`, `rate` is `decimal(9,6)`, `number` is `decimal(18,4)`, and `enum` is a short text code with a `CHECK` constraint.
- **Optional.** A column is required unless its note says "optional".
- **Schemas.** One for each feature area: `platform`, `identity`, `party`, `property`, `leasing`, `billing`.
- **Changes to the tables** are numbered SQL scripts kept with the code and run in order, each one once. There is no Entity Framework to generate them.
- **Indexes.** Every one starts with `OrganizationId`. Besides the unique ones in section 8, foreign keys and the columns lists are filtered by (property, lease, tenant, month, date paid) get one.

## 2. Overview

Only the main tables, to show how the areas connect.

```mermaid
erDiagram
    Organization ||--o{ Property : owns
    Organization ||--o{ Party : "deals with"
    Property ||--o{ UnitCategory : has
    UnitCategory ||--o{ Unit : classifies
    Unit ||--o{ UnitSpace : "may be split into"
    Unit ||--o{ LeasedUnit : "is let through"
    Unit ||--o{ UtilityBill : "is billed for"
    Lease ||--|{ LeasedUnit : covers
    Lease ||--|{ LeaseTerms : "agreed as versions"
    Lease ||--o{ UtilityBill : "is billed for"
    LeaseTerms ||--|{ LeaseTenant : binds
    LeaseTerms ||--|{ LeaseCharge : sets
    Party ||--o{ LeaseTenant : "rents as"
    LeaseCharge ||--o{ RentSchedule : produces
    RentSchedule ||--o| InvoiceLine : "billed once as"
    Invoice ||--|{ InvoiceLine : contains
    InvoiceLine ||--o{ Allocation : "settled by"
    Payment ||--o{ Allocation : "spent through"
    Lease ||--o| DepositAccount : holds
```

## 3. Platform and identity

```mermaid
erDiagram
    Organization ||--|| OrganizationSettings : configures
    Organization ||--o{ ChargeType : defines
    Organization ||--o{ PaymentMethod : accepts
    ChargeType ||--o{ UtilityBill : "billed as"
    Organization ||--o{ Document : stores
    Organization ||--o{ Membership : admits
    User ||--o{ Membership : joins
    User ||--o{ UserSession : "signs in with"
    User ||--o{ SupportSession : opens
    User ||--o{ Invitation : sends
    User ||--o{ VoidedTeamPlace : had
    Invitation ||--o{ InvitationRole : offers
    Organization ||--o{ PlatformInvoice : pays
    PlatformInvoice ||--|{ PlatformInvoiceLine : lists
    Membership ||--o{ MembershipRole : has
    Role ||--o{ MembershipRole : "given through"
    Role ||--o{ RolePermission : allows

    Organization {
        int Id PK
        string Name
        string Slug UK
        enum Type "Landlord, Agency, PropertyManager"
        enum Status "Active, Suspended, Closed"
        string TimeZone
        string CurrencyCode "used when a price states none, starts as KES"
    }
    OrganizationSettings {
        int OrganizationId PK, FK "to Organization"
        bool SecondApproverRequired
        bool EscalationApprovalRequired "default for new escalation clauses"
        int EscalationProposalDays "how early to propose, default 60"
        enum LateEscalation "NextPeriod, BillDifference"
        int InvoiceLeadDays "days before the due date to issue"
        enum AllocationOrder "OldestFirst, PriorityFirst"
    }
    UtilityBill {
        uuid Id PK
        uuid PropertyId FK "to Property"
        uuid UnitId FK "to Unit"
        string UnitNumber "copied"
        uuid LeaseId FK "to Lease, optional, empty for an empty room or a shared meter"
        uuid ChargeTypeId FK "to ChargeType"
        string ChargeName "copied"
        date Month "the first day of it"
        number PreviousReading "optional, empty for a set amount"
        number Reading "optional, empty for a set amount"
        string UnitOfMeasure "optional, copied"
        money Price "copied, for each unit used or the whole amount"
        string CurrencyCode
        datetime CreatedAt
    }
    PaymentMethod {
        uuid Id PK
        string Code UK
        string Name
        enum Kind "Cash, BankTransfer, MobileMoney, Card, Cheque, Other"
        string Instructions "optional, what tenants are told"
        bool RequiresReference
        uuid LedgerAccountId FK "to LedgerAccount, where its money goes. Comes with Billing"
        bool IsActive
    }
    ChargeType {
        uuid Id PK
        string Code UK
        string Name
        enum Category "BaseRent, SecurityDeposit, ServiceCharge, Utility, Parking, Maintenance, Other"
        enum BillingTiming "Advance, Arrears"
        enum Calculation "Fixed, PerArea, Usage"
        string UnitOfMeasure "optional, set for Usage"
        bool IsActive
    }
    Document {
        uuid Id PK
        enum OwnerType "Party, User, Property, Unit, later Payment"
        uuid OwnerId "checked by the API, not a foreign key"
        string FileName
        string ContentType
        long SizeBytes
        string Description "optional"
        uuid UploadedByUserId FK "to User"
        datetime UploadedAt
    }
    OutboxMessage {
        uuid Id PK
        int OrganizationId "optional"
        string Type
        text Payload
        datetime OccurredAt
        datetime SentAt "optional"
    }
    TrailEntry {
        long Id PK
        int OrganizationId "optional"
        uuid UserId "optional, empty if nobody was signed in"
        uuid SupportSessionId "optional"
        enum Action "Added, Changed, Voided, SignedIn, SignInFailed, SignedOut"
        string RecordType
        string RecordId
        string RecordName "optional"
        text ChangesJson "field, before, after. Sensitive values hidden"
        datetime OccurredAt
    }
    User {
        uuid Id PK
        string FirstName
        string MiddleName "optional"
        string LastName
        string Email UK "lower case"
        string MobileNumber UK "with country code"
        string PasswordHash
        bool MustChangePassword
        bool IsEmailConfirmed
        bool IsMobileConfirmed
        enum PlatformRole "optional, SuperAdmin or TeamMember"
        int FailedSignIns
        datetime LockedUntil "optional"
    }
    VoidedTeamPlace {
        uuid Id PK
        uuid UserId FK "to User"
    }
    Invitation {
        uuid Id PK
        enum Kind "Client, Staff, TeamMember"
        enum Channel "Email, Sms"
        string SentTo
        int OrganizationId FK "optional, set for staff"
        string TokenHash
        uuid InvitedByUserId FK "to User"
        datetime SentAt
        datetime ExpiresAt
        datetime ClosedAt "optional"
    }
    PlatformInvoice {
        uuid Id PK
        int Number UK "optional, given when sent"
        int OrganizationId FK "the client who pays"
        string ClientName "copied when sent"
        enum Status "Draft, Sent, Paid, Void"
        string CurrencyCode
        int PaymentDays
        string Note "optional"
        datetime CreatedAt
        date IssuedOn "optional"
        date DueOn "optional"
        date PaidOn "optional"
    }
    PlatformInvoiceLine {
        uuid PlatformInvoiceId PK, FK "to PlatformInvoice"
        int Position PK
        string Description
        decimal Quantity
        decimal UnitPrice
    }
    InvitationRole {
        uuid InvitationId PK, FK "to Invitation"
        uuid RoleId PK, FK "to Role"
    }
    UserSession {
        uuid Id PK
        uuid UserId FK "to User"
        int OrganizationId FK "optional, the one being worked in"
        string RefreshTokenHash
        string PreviousRefreshTokenHash "optional, detects reuse"
        datetime RefreshedAt
        datetime ExpiresAt
        datetime RevokedAt "optional"
    }
    SupportSession {
        uuid Id PK
        uuid UserId FK "to User"
        string Reason
        enum Access "ReadOnly, ReadWrite"
        datetime StartedAt
        datetime ExpiresAt
        datetime EndedAt "optional"
    }
    Membership {
        uuid Id PK
        uuid UserId FK "to User"
        enum Status "Invited, Active, Removed"
        bool AllProperties "false means only those in PropertyAccess"
    }
    Role {
        uuid Id PK
        string Name UK
        bool IsSystem
    }
    RolePermission {
        uuid RoleId PK, FK "to Role"
        string PermissionCode PK "such as leases.sign"
    }
    MembershipRole {
        uuid MembershipId PK, FK "to Membership"
        uuid RoleId PK, FK "to Role"
    }
```

## 4. Parties

One table for everyone an organization deals with. A person who rents a flat and also signs for a company exists once.

```mermaid
erDiagram
    Party ||--o| PartyIndividual : "is a person"
    Party ||--o| PartyCompany : "is a company"
    Party ||--o{ PartyRole : "acts as"
    PartyCompany ||--o{ CompanyRepresentative : authorizes
    PartyIndividual ||--o{ CompanyRepresentative : represents

    Party {
        uuid Id PK
        enum PartyType "Individual, Company"
        string DisplayName
        string Email "optional, required for tenants"
        string MobileNumber "optional, required for tenants, with country code"
        string TaxNumber "optional"
        string IdentityKey "optional, finds duplicates"
        enum Status "Active, Archived"
    }
    PartyRole {
        uuid Id PK
        uuid PartyId FK "to Party"
        enum Role "Tenant, Owner, Guarantor. One of each that is not void"
    }
    PartyIndividual {
        uuid PartyId PK, FK "to Party"
        string FirstName
        string MiddleName "optional"
        string LastName
        string NationalityCode "required for tenants"
        enum Gender "required for tenants. Male, Female, Other"
        date DateOfBirth "required for tenants"
        enum IdDocumentType "required for tenants. NationalId, Passport, AlienId, MilitaryId, Other"
        string IdDocumentNumber "required for tenants, encrypted"
    }
    PartyCompany {
        uuid PartyId PK, FK "to Party"
        string LegalName
        string RegistrationNumber "optional"
        string RegisteredAddress "optional"
        string NatureOfBusiness "optional"
    }
    CompanyRepresentative {
        uuid Id PK
        uuid CompanyPartyId FK "to PartyCompany"
        uuid PersonPartyId FK "to PartyIndividual"
        string JobTitle "optional"
        bool CanSign
        bool CanReceiveNotices
        date AuthorizedFrom
        date AuthorizedTo "optional"
        uuid AuthorityFileId FK "to Document, optional"
    }
```

## 5. Properties and units

```mermaid
erDiagram
    Party ||--o{ Property : "owns, for agencies"
    Property ||--o{ PropertyAccess : "visible to"
    Membership ||--o{ PropertyAccess : "limited to"
    Property ||--o{ UnitCategory : has
    UnitKind ||--o{ UnitCategory : "describes"
    UnitCategory ||--o{ Unit : classifies
    Unit ||--o{ UnitSpace : "may be split into"
    UnitCategory ||--o{ ListPrice : "default price"
    Unit ||--o{ ListPrice : "price override"
    ChargeType ||--o{ ListPrice : "priced as"
    AttributeDefinition ||--o{ UnitCategoryAttribute : "default value"
    AttributeDefinition ||--o{ UnitAttribute : "unit value"
    UnitCategory ||--o{ UnitCategoryAttribute : has
    Unit ||--o{ UnitAttribute : has

    Property {
        uuid Id PK
        string Code UK
        string Name
        enum PropertyType "Residential, Commercial, MixedUse. A label only"
        uuid OwnerPartyId FK "to Party, optional"
        string AddressLine
        string City
        string CountryCode
        enum Status "Active, Archived"
    }
    PropertyAccess {
        uuid MembershipId PK, FK "to Membership"
        uuid PropertyId PK, FK "to Property"
    }
    UnitKind {
        uuid Id PK
        string Code UK "Bedsitter, Shop, Office, Warehouse and so on"
        string Name
        enum UsageClass "Residential, Commercial"
        bool IsSystem
    }
    UnitCategory {
        uuid Id PK
        uuid PropertyId FK "to Property"
        uuid UnitKindId FK "to UnitKind"
        string Name
        enum LettingMode "WholeUnit, BySpace. Default for its units"
        bool IsActive
    }
    Unit {
        uuid Id PK
        uuid PropertyId FK "to Property"
        uuid UnitCategoryId FK "to UnitCategory"
        string UnitNumber
        string Block "optional"
        string Floor "optional"
        number AreaSqm "optional"
        int MaxOccupants "optional"
        enum LettingMode "WholeUnit, BySpace"
        enum OperationalStatus "Available, OutOfService, Retired"
    }
    UnitSpace {
        uuid Id PK
        uuid UnitId FK "to Unit"
        string Label "Bed A, Desk 4 and so on"
        enum OperationalStatus "Available, OutOfService, Retired"
    }
    AttributeDefinition {
        uuid Id PK
        string Code UK "such as floor_load or has_balcony"
        string Name
        enum DataType "Text, Number, Date, YesNo"
        string UnitOfMeasure "optional"
        enum UsageClass "optional, limits where it is offered"
    }
    UnitCategoryAttribute {
        uuid UnitCategoryId PK, FK "to UnitCategory"
        uuid AttributeDefinitionId PK, FK "to AttributeDefinition"
        string ValueText "optional"
        number ValueNumber "optional"
        date ValueDate "optional"
        bool ValueYesNo "optional"
    }
    UnitAttribute {
        uuid UnitId PK, FK "to Unit"
        uuid AttributeDefinitionId PK, FK "to AttributeDefinition"
        string ValueText "optional"
        number ValueNumber "optional"
        date ValueDate "optional"
        bool ValueYesNo "optional"
    }
    ListPrice {
        uuid Id PK
        uuid UnitCategoryId FK "to UnitCategory, optional"
        uuid UnitId FK "to Unit, optional"
        uuid ChargeTypeId FK "to ChargeType"
        enum LettingMode "WholeUnit, BySpace"
        money Amount
        string CurrencyCode
        int IntervalCount "optional, empty means one-off"
        enum IntervalUnit "optional, Week, Month, Year"
        date EffectiveFrom
        date EffectiveTo "optional"
    }
```

- **Vacant and occupied are not stored.** They come from leases and occupancy, so they cannot disagree with them. Only facts nobody can derive, such as "out of service", are stored.
- **A list price is only a starting value for a draft lease.** Each row belongs to a category or a unit, never both. The unit's price wins.
- **The latest price that has started applies.** `EffectiveTo` is only for ending a price early, and an older price does not come back when a newer one ends.
- **Attributes describe; they never price.** Anything that affects money has a proper column.

## 6. Leasing

### Templates

**Not built.** A draft lease is filled in from the price list instead. Keep this only if clients need it.

```mermaid
erDiagram
    LeaseTemplate ||--o{ LeaseTemplateCharge : suggests
    LeaseTemplateCharge ||--o{ LeaseTemplateEscalation : suggests
    LeaseTemplate ||--o{ CategoryTemplate : "used for"
    UnitCategory ||--o| CategoryTemplate : "usual template"
    ChargeType ||--o{ LeaseTemplateCharge : "typed as"

    LeaseTemplate {
        uuid Id PK
        string Name UK
        enum UsageClass "optional, for filtering the list"
        int TermMonths "optional, empty means open-ended"
        enum PeriodStart "CalendarMonth, LeaseStart"
        int GraceDays
        int NoticeDays
        enum ProrationMethod "ActualDays, ThirtyDayMonth, None"
        enum ExpiryAction "End, ContinueMonthly"
        bool IsActive
    }
    LeaseTemplateCharge {
        uuid Id PK
        uuid LeaseTemplateId FK "to LeaseTemplate"
        uuid ChargeTypeId FK "to ChargeType"
        enum Calculation "Fixed, PerArea, Usage"
        int IntervalCount "optional"
        enum IntervalUnit "optional, Week, Month, Year"
        enum BillingTiming "Advance, Arrears"
        int DueOffsetDays
        rate TaxRate
    }
    LeaseTemplateEscalation {
        uuid Id PK
        uuid LeaseTemplateChargeId FK "to LeaseTemplateCharge"
        enum Method "Percentage, FixedAmount"
        number Value
        enum Basis "Current, Original"
        int FirstAfterMonths
        int IntervalMonths "optional"
        bool ApprovalRequired
    }
    CategoryTemplate {
        uuid UnitCategoryId PK, FK "to UnitCategory"
        uuid LeaseTemplateId FK "to LeaseTemplate"
    }
```

### Lease and signed terms

This matches what is built. `LeaseTerms` is the contractual snapshot. It is frozen once the lease is recorded as signed.

```mermaid
erDiagram
    Property ||--o{ Lease : "let under"
    Lease ||--|{ LeasedUnit : covers
    Lease ||--|{ LeaseTerms : "agreed as versions"
    LeaseTerms ||--|{ LeaseTenant : binds
    LeaseTerms ||--|{ LeaseCharge : sets
    Unit ||--o{ LeasedUnit : "let as"
    UnitSpace ||--o{ LeasedUnit : "let as"
    Party ||--o{ LeaseTenant : "rents as"
    ChargeType ||--o{ LeaseCharge : "charged as"
    Lease ||--o{ UtilityBill : "billed for"

    Lease {
        uuid Id PK
        int Number UK "optional, given when signed, shown as LSE-00001"
        uuid PropertyId FK "to Property"
        date StartsOn
        string CurrencyCode
        date SignedOn "optional, empty while a draft"
        date LastDay "optional, set when the tenant leaves or gives notice"
        string EndReason "optional"
        datetime CreatedAt
    }
    LeasedUnit {
        uuid LeaseId PK, FK "to Lease"
        uuid UnitId PK, FK "to Unit"
        uuid UnitSpaceId FK "to UnitSpace, optional"
        string Name "copied"
    }
    LeaseTerms {
        uuid LeaseId PK, FK "to Lease"
        int Version PK
        date EffectiveFrom "applies until the next version starts"
        date SignedOn "optional"
        string Reason "optional, why the terms changed"
        date EndsOn "optional, the agreed end"
        int DueDay "1 to 28"
        enum PenaltyKind "optional, Percentage, Amount"
        number PenaltyValue "optional"
        int PenaltyGraceDays "optional"
        enum IncreaseKind "optional, Percentage, Amount"
        number IncreaseValue "optional"
        date IncreaseNextOn "optional"
        int IncreaseEveryMonths "optional, empty means it happens once"
        text Notes "optional"
    }
    LeaseTenant {
        uuid LeaseId PK, FK "to LeaseTerms"
        int Version PK, FK "to LeaseTerms"
        uuid PartyId PK, FK "to Party"
        int Position "1 receives the invoices"
        string Name "copied"
    }
    LeaseCharge {
        uuid LeaseId PK, FK "to LeaseTerms"
        int Version PK, FK "to LeaseTerms"
        uuid ChargeTypeId PK, FK "to ChargeType"
        string Name "copied"
        enum BillingTiming "copied, Advance, Arrears"
        money Amount "for each payment, or for each unit used"
        int EveryMonths "optional, empty if paid once or by meter"
        string UnitOfMeasure "optional, copied, set if by meter"
    }
```

- **Status is worked out, not stored:** Draft, Upcoming, Active, Ended or Void, from the dates.
- **Occupancy is worked out from `LeasedUnit` and the lease's dates.** There is no table for it.
- Scans of the signed lease are ordinary documents that belong to the lease.

### Rates, escalations and schedule

**Not built this way.** The increase is part of `LeaseTerms`, and approving one adds a version. `RentSchedule` was not needed either: invoices are worked out from the signed terms.

```mermaid
erDiagram
    LeaseCharge ||--|{ LeaseChargeRate : "costs, over time"
    LeaseCharge ||--o{ LeaseEscalation : "increases by"
    LeaseEscalation ||--o{ EscalationChange : proposes
    EscalationChange ||--o| LeaseChargeRate : "adds when approved"
    LeaseCharge ||--o{ RentSchedule : produces
    Lease ||--o{ RentSchedule : "falls due as"

    LeaseChargeRate {
        uuid Id PK
        uuid LeaseChargeId FK "to LeaseCharge"
        date EffectiveFrom
        money Amount "per billing period, per square metre or per usage unit"
        uuid EscalationChangeId FK "to EscalationChange, optional, empty for the signed rate"
    }
    LeaseEscalation {
        uuid Id PK
        uuid LeaseChargeId FK "to LeaseCharge"
        enum Method "Percentage, FixedAmount"
        number Value
        enum Basis "Current, Original"
        money OriginalAmount "used when the basis is Original"
        date FirstEffectiveDate
        int IntervalMonths "optional, empty means it happens once"
        date LastEffectiveDate "optional"
        bool ApprovalRequired
    }
    EscalationChange {
        uuid Id PK
        uuid LeaseEscalationId FK "to LeaseEscalation"
        date EffectiveDate "from the contract"
        date AppliesFrom "optional, later if approved late"
        money PreviousAmount
        money NewAmount
        enum Status "Proposed, Applied, Rejected, Cancelled"
        uuid DecidedByUserId FK "to User, optional, empty if automatic"
        datetime DecidedAt "optional"
        string DecisionNote "optional"
    }
    RentSchedule {
        uuid Id PK
        uuid LeaseId FK "to Lease"
        uuid LeaseChargeId FK "to LeaseCharge"
        date PeriodStart
        date PeriodEnd
        date SegmentStart "same as the period unless the rate or waiver changes"
        date SegmentEnd
        date DueDate
        money Rate
        number Quantity "optional, area or usage"
        rate WaiverPercent
        money GrossAmount "optional until usage is entered"
        money NetAmount "optional until usage is entered"
        enum Status "AwaitingUsage, Planned, Invoiced, Superseded, Reversed"
    }
```

## 7. Billing

### Built: invoices, payments and write-offs

Invoices, payments, arrears and write-offs work today with these records. When this document is corrected at stage 5, the larger diagram below is reduced to match.

```mermaid
erDiagram
    Lease ||--o{ Invoice : "billed by"
    Invoice ||--|{ InvoiceLine : contains
    UtilityBill |o--o| InvoiceLine : "charged as"
    Lease ||--o{ Payment : "paid by"
    PaymentMethod ||--o{ Payment : "used for"
    Payment ||--o{ Document : "receipt or screenshot"
    Lease ||--o{ WriteOff : "not collected"
    WriteOff ||--|{ WriteOffLine : contains
    Invoice ||--o{ WriteOffLine : "lowered by"

    Invoice {
        uuid Id PK
        long Number UK "shown as INV-00001"
        uuid LeaseId FK "to Lease"
        uuid PropertyId FK "to Property"
        string Rooms "copied"
        string Tenants "copied"
        date Month "first day"
        date IssuedOn
        date DueOn
        string CurrencyCode
        datetime VoidedAt "optional, with who and why"
    }
    InvoiceLine {
        uuid InvoiceId PK, FK "to Invoice"
        int Position PK
        uuid ChargeTypeId FK "to ChargeType"
        string Name "copied"
        date From
        date To
        money Amount
        uuid UtilityBillId FK "to UtilityBill, optional"
        string Room "optional, for a utility bill"
        number Used "optional"
        string UnitOfMeasure "optional"
        money PricePerUnit "optional"
    }
    Payment {
        uuid Id PK
        long Number UK "shown as PAY-00001"
        uuid LeaseId FK "to Lease"
        uuid PropertyId FK "to Property"
        uuid PaymentMethodId FK "to PaymentMethod"
        string MethodName "copied"
        string TransactionCode "optional"
        money Amount
        date PaidOn
        string Note "optional"
        datetime VoidedAt "optional, with who and why"
    }
    WriteOff {
        uuid Id PK
        long Number UK "shown as WOF-00001"
        uuid LeaseId FK "to Lease"
        uuid PropertyId FK "to Property"
        string CurrencyCode
        date WrittenOffOn
        string Reason
        datetime VoidedAt "optional, with who and why"
    }
    WriteOffLine {
        uuid WriteOffId PK, FK "to WriteOff"
        uuid InvoiceId PK, FK "to Invoice"
        money Amount
    }
```

`SavedAnswer` is not drawn. It keeps the answer to each request that had an `Idempotency-Key` for a day, by user and key, and is saved in the same transaction as the record it is about.

- **Which payment paid which charge is worked out, not stored:** oldest charge first. Totals, balances and arrears are worked out too, so they cannot drift from the records.
- `Document` can belong to a payment.

### Full design, not built

This adds deposits, credit notes, refunds and tax. Whether `Allocation` is still needed depends on how those are agreed.

```mermaid
erDiagram
    Lease ||--o{ Invoice : "billed by"
    Party ||--o{ Invoice : "billed to"
    Invoice ||--|{ InvoiceLine : contains
    RentSchedule ||--o| InvoiceLine : "billed once as"
    Invoice ||--o{ CreditNote : "corrected by"
    CreditNote ||--|{ CreditNoteLine : contains
    InvoiceLine ||--o{ CreditNoteLine : "reduced by"
    Party ||--o{ Payment : pays
    PaymentMethod ||--o{ Payment : "paid by"
    InvoiceLine ||--o{ Allocation : "settled by"
    Payment ||--o{ Allocation : funds
    CreditNoteLine ||--o{ Allocation : funds
    DepositTransaction ||--o{ Allocation : funds
    Lease ||--o| DepositAccount : holds
    DepositAccount ||--o{ DepositTransaction : records
    Refund ||--o| DepositTransaction : "taken from"

    Invoice {
        uuid Id PK
        string InvoiceNumber UK
        enum Kind "Standard, Supplementary"
        uuid LeaseId FK "to Lease"
        uuid BillToPartyId FK "to Party"
        string BillToName "copied"
        date IssueDate
        date DueDate
        string CurrencyCode
        money NetTotal
        money TaxTotal
        money GrossTotal
    }
    InvoiceLine {
        uuid Id PK
        uuid InvoiceId FK "to Invoice"
        uuid RentScheduleId FK "to RentSchedule, optional"
        uuid ChargeTypeId FK "to ChargeType"
        string Description
        date PeriodStart "optional"
        date PeriodEnd "optional"
        money NetAmount
        rate TaxRate
        money TaxAmount
        money GrossAmount
    }
    CreditNote {
        uuid Id PK
        string CreditNoteNumber UK
        uuid InvoiceId FK "to Invoice"
        date IssueDate
        string Reason
        money GrossTotal
    }
    CreditNoteLine {
        uuid Id PK
        uuid CreditNoteId FK "to CreditNote"
        uuid InvoiceLineId FK "to InvoiceLine"
        money NetAmount
        money TaxAmount
        money GrossAmount
    }
    Payment {
        uuid Id PK
        string ReceiptNumber UK
        uuid PayerPartyId FK "to Party"
        uuid LeaseId FK "to Lease, optional"
        uuid PaymentMethodId FK "to PaymentMethod"
        string ExternalReference "optional, unique for each method unless void"
        money Amount
        string CurrencyCode
        date PaidOn
        uuid RecordedByUserId FK "to User"
        datetime RecordedAt
        string IdempotencyKey UK
    }
    Allocation {
        uuid Id PK
        uuid InvoiceLineId FK "to InvoiceLine"
        uuid PaymentId FK "to Payment, optional"
        uuid CreditNoteLineId FK "to CreditNoteLine, optional"
        uuid DepositTransactionId FK "to DepositTransaction, optional"
        money Amount "negative when it undoes another"
        uuid ReversesAllocationId FK "to Allocation, optional"
        date AllocatedOn
    }
    DepositAccount {
        uuid Id PK
        uuid LeaseId FK "to Lease"
        string CurrencyCode
        money RequiredAmount
    }
    DepositTransaction {
        uuid Id PK
        uuid DepositAccountId FK "to DepositAccount"
        enum Kind "Received, Deduction, Refund, Reversal"
        money Amount "signed; the balance is the sum"
        uuid RefundId FK "to Refund, optional"
        date OccurredOn
        string Reason "optional"
    }
    Refund {
        uuid Id PK
        uuid PartyId FK "to Party"
        uuid LeaseId FK "to Lease"
        enum Source "Deposit, TenantCredit"
        uuid PaymentMethodId FK "to PaymentMethod"
        money Amount
        date PaidOn
        string ExternalReference "optional"
        uuid ApprovedByUserId FK "to User"
    }
```

An invoice line's balance is its gross amount minus its allocations. It is always calculated, never stored, so it cannot drift from the records behind it.

### Journal

```mermaid
erDiagram
    JournalEntry ||--|{ JournalLine : contains
    LedgerAccount ||--o{ JournalLine : "posted to"
    LedgerAccount ||--o{ PostingRule : "income goes to"
    LedgerAccount ||--o{ PaymentMethod : "receives money from"
    ChargeType ||--o| PostingRule : "posted by"

    LedgerAccount {
        uuid Id PK
        string Code UK
        string Name
        enum Type "Asset, Liability, Income, Expense"
        enum Purpose "optional, marks accounts the system posts to"
    }
    PostingRule {
        uuid ChargeTypeId PK, FK "to ChargeType"
        uuid CreditAccountId FK "to LedgerAccount"
        int SettlementPriority "lower is paid first"
    }
    NumberSequence {
        string Name PK "Invoice, Receipt, CreditNote, Lease, Journal"
        string Prefix
        long NextNumber
    }
    JournalEntry {
        uuid Id PK
        long EntryNumber
        date PostingDate
        string SourceType
        uuid SourceId
        string Description
        uuid ReversesEntryId FK "to JournalEntry, optional"
    }
    JournalLine {
        uuid Id PK
        uuid JournalEntryId FK "to JournalEntry"
        uuid LedgerAccountId FK "to LedgerAccount"
        money Debit
        money Credit
        uuid PropertyId FK "to Property, optional"
        uuid UnitId FK "to Unit, optional"
        uuid LeaseId FK "to Lease, optional"
        uuid PartyId FK "to Party, optional"
    }
```

## 8. Guards beyond ordinary keys

Every guard below starts with `OrganizationId`, which is left out here for space.

### Keys that keep children with the right parent

| Foreign key | Points to | Prevents |
|---|---|---|
| `Unit (PropertyId, UnitCategoryId)` | `UnitCategory (PropertyId, Id)` | A unit using another building's category |
| `LeasedUnit (UnitId, UnitSpaceId)` | `UnitSpace (UnitId, Id)` | Letting a bed that is in a different room |

### Unique indexes

| Table | Columns | Only where | Prevents |
|---|---|---|---|
| `Membership` | `UserId` | | Joining the same organization twice |
| `User` | `Email`, and separately `MobileNumber` | Across all organizations | Two accounts with one sign-in |
| `ListPrice` | `UnitCategoryId` or `UnitId`, with `ChargeTypeId, LettingMode, EffectiveFrom` | `VoidedAt IS NULL` | Two prices starting on one day |
| `Unit` | `PropertyId, UnitNumber` | | Duplicate unit numbers in a property |
| `UnitSpace` | `UnitId, Label` | | Duplicate beds |
| `Lease` | `Number` | `Number IS NOT NULL` | Two leases with one number |
| `LeaseTerms` | `LeaseId, EffectiveFrom` | `VoidedAt IS NULL` | Two versions starting on one day, or approving one increase twice |
| `LeaseTenant` | `LeaseId, Version, Position` | | Two people receiving the same invoice |
| `RentSchedule` | `LeaseChargeId, SegmentStart` | `Status IN ('AwaitingUsage','Planned','Invoiced')` | Scheduling the same days twice |
| `Invoice` | `LeaseId, Month` | `VoidedAt IS NULL` | Charging a month twice |
| `Invoice`, `Payment`, `WriteOff` | `Number` | | Two records with one number |
| `Payment` | `PaymentMethodId, TransactionCode` | `TransactionCode IS NOT NULL AND VoidedAt IS NULL` | Recording one bank or mobile payment twice |
| `SavedAnswer` | `UserId, Key` | | Doing a repeated request twice |
| `UtilityBill` | `LeaseId, UnitId, ChargeTypeId, Month` | `Reading IS NULL AND VoidedAt IS NULL` | Charging a set amount twice in a month |
| `DepositAccount` | `LeaseId` | | Two deposit balances for a lease |

### Checks

| Table | Rule |
|---|---|
| `ListPrice` | Exactly one of `UnitCategoryId` and `UnitId` is set |
| `Allocation` | Exactly one of `PaymentId`, `CreditNoteLineId` and `DepositTransactionId` is set |
| `JournalLine` | One of `Debit` and `Credit` is above zero and the other is zero |
| Every date range | The end is not before the start |
| Every frequency | `IntervalCount` and `IntervalUnit` are both set or both empty |

### Guards that need a transaction

SQL Server cannot express "these date ranges must not overlap" as a constraint, so recording a lease as signed does it in one transaction:

1. Lock the unit's row (`UPDLOCK, HOLDLOCK`). A second signing for the same unit waits here.
2. Look for signed leases on that unit with overlapping dates. A whole-unit lease conflicts with everything. A space conflicts with the same space and with a whole-unit lease.
3. Refuse if any are found. Otherwise give the lease its number, save and commit.

Moving a lease's last day, or taking it back, repeats the same steps.

Allocating money works the same way: lock the invoice lines, recalculate their balances, then insert the allocations. This stops two payments settling the same line at once.

Writing off also works this way: lock the lease's row, work out what is still owed, then insert the write-off. This stops two write-offs adding up to more than the debt.

Entering a meter reading also works this way: lock the unit's row, find its last bill for that charge, then insert the new one. This stops two people billing the same usage at once.

A journal entry must balance. Billing checks this before saving, and a nightly job compares journal totals with invoices, allocations and deposits and reports any difference.

## 9. How section 26 is covered

| Requirement | Where |
|---|---|
| Residential, commercial and mixed-use properties | `Property.PropertyType`, a label with no effect on calculations |
| Apartments, bedsitters, rooms, houses, shops, offices, warehouses, industrial | `UnitKind`, which each organization can extend |
| Shopping complexes | A `Property` with many commercial units |
| Hostels and shared accommodation | `LettingMode = BySpace` with a `UnitSpace` per bed |
| Joint and individual leases | Joint: one lease, several `LeaseTenant` rows. Individual: one lease per `UnitSpace` |
| Weekly, monthly, quarterly, annual and custom frequency | `LeaseCharge.EveryMonths`. Weekly is not built |
| Due dates and grace periods | `LeaseTerms.DueDay`, `LeaseTerms.PenaltyGraceDays` |
| Security deposits, including negotiated ones | A one-off `LeaseCharge`, then `DepositAccount` |
| Service charges, utilities, parking, maintenance, other | `ChargeType.Category` |
| Amount, frequency, effective dates and lease for each charge | `LeaseCharge`, dated by its `LeaseTerms` version |
| Rent-free and fit-out periods | Not built |
| Rent escalation | The increase in `LeaseTerms`. The next one is worked out from it and waits for approval |
| Escalations never alter financial records | An approved increase adds a `LeaseTerms` version. Nothing billed is touched |
| Rent adjustments, renewal | A new `LeaseTerms` version |
| Termination conditions | `LeaseTerms.Notes` for what was agreed, `Lease.LastDay` and `EndReason` for what happened |
| Company tenants with several representatives | `PartyCompany`, `CompanyRepresentative` |
| Configurable unit attributes and pricing | `AttributeDefinition` and its values, `ListPrice` |
| Contractual snapshots | Signed `LeaseTerms` and its children hold copies and are frozen |
| Classification at unit or lease level | `UnitKind.UsageClass` |
| One engine for both categories | Architecture specification, section 4 |

One lease can also cover several units, which commercial tenants often need for adjoining offices or a shop with a store room.
