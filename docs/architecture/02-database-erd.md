# 2. Database design

Status: **written from the finished backend, for review.** It covers every record the API keeps today. The tables, keys, checks and indexes are created by [001_create_tables.sql](../../database/001_create_tables.sql). It has been run on a new database only, and nothing reads or writes these tables yet. Read [the architecture specification](01-architecture-specification.md) first for the vocabulary.

## 1. Conventions

These apply to every table.

- **Organization key.** A table with `OrganizationId` in its primary key belongs to one client. Its key is `(OrganizationId, Id)`, and a child table without its own `Id` has `OrganizationId` first in its key in the same way. Platform and sign-in tables are keyed by `Id` alone.
- **Foreign keys only from a child to its parent**, where the two are saved and read together, such as an invoice and its lines. Every other ID is a link that the database does not enforce, to keep it flexible (agreed on 2026-12-31). Section 10 lists the foreign keys.
- **The Key column** says: `PK` primary key, `FK` foreign key to the parent, `Link` the ID of another record with no foreign key, `Unique` no two alike.
- **Lines in the diagrams.** Solid is a foreign key. Dashed is a link.
- **Lengths** are the ones the API accepts. Text that can pass 4000 characters is `nvarchar(max)`.
- **Types.** Money is `decimal(19,4)` and other numbers `decimal(18,4)`. A calendar day is `date`, and a moment is `datetime2(7)` in UTC. A fixed-length code is `nchar`. A list of allowed values is `nvarchar(30)` holding the name used in the code, with a `CHECK` that lists the names. A SHA-256 value is `char(64)` in hexadecimal.
- **IDs** are `uniqueidentifier`, made by `EntityId.New()` in the API, which puts the time in the last bytes. Do not use `Guid.CreateVersion7()`: SQL Server sorts GUIDs by their last bytes first, so those values would arrive in effectively random order and fragment the index. Only `Organization` has a number for an ID.
- **Voiding.** Nothing a user entered is deleted. A table marked *Voidable* also has the three void columns below, all empty or all filled in.
- **Version.** A table with a `Version` column can be edited, and the number goes up by one with each save. A save updates the row only `WHERE Version = @opened`, so an old copy changes nothing and the API answers `409`. Child rows have no version of their own: saving them raises their parent's.
- **Capital letters.** The database uses a case-insensitive collation, matching how the API compares codes, names, emails and transaction codes.
- **Names.** `User` is a reserved word, so the table is `UserAccount`. `From`, `To`, `Key` and `Text` are written `FromDate`, `ToDate`, `SentTo`, `IdempotencyKey` and `Body`.
- **Schemas.** One for each area, shown in each table's heading.
- **Changes to the tables** are numbered SQL scripts in `database/`, run in order, each one once. There is no Entity Framework to generate them.
- **Database settings.** SQL Server 2016 or later. `READ_COMMITTED_SNAPSHOT` on, so reading never waits for a change. `MAXDOP = 1`, for the reason in section 5 of the architecture specification.

### Columns not repeated in each table

| Column | Type | Null | On |
|---|---|---|---|
| `VoidedByUserId` | `uniqueidentifier` | NULL | Voidable tables |
| `VoidedAt` | `datetime2(7)` | NULL | Voidable tables |
| `VoidReason` | `nvarchar(300)` | NULL | Voidable tables |
| `CreatedAt` | `datetime2(7)` | NOT NULL | Tables with their own `Id`, except `TrailEntry`. Listed again where the API reads it |
| `CreatedByUserId` | `uniqueidentifier` | NULL | The same tables. Empty when nobody was signed in |
| `UpdatedAt` | `datetime2(7)` | NOT NULL | The same tables |
| `UpdatedByUserId` | `uniqueidentifier` | NULL | The same tables |

On `VoidedTeamPlace` the three void columns are NOT NULL, because a row exists only once someone is taken off the team.

## 2. Overview

Only the main tables, to show how the areas connect.

```mermaid
erDiagram
    Organization ||..o{ Property : manages
    Organization ||..o{ Party : "deals with"
    Property ||..o{ UnitCategory : has
    UnitCategory ||..o{ Unit : classifies
    Unit ||--o{ UnitSpace : "may be split into"
    Unit ||..o{ LeasedUnit : "is let through"
    Unit ||..o{ UtilityBill : "is billed for"
    Lease ||--|{ LeasedUnit : covers
    Lease ||--|{ LeaseTerms : "agreed as versions"
    LeaseTerms ||--|{ LeaseTenant : binds
    LeaseTerms ||--|{ LeaseCharge : sets
    Party ||..o{ LeaseTenant : "rents as"
    Lease ||..o{ Invoice : "billed by"
    Lease ||..o{ Payment : "paid by"
    Lease ||..o{ WriteOff : "not collected"
    Invoice ||--|{ InvoiceLine : contains
    Invoice ||..o{ WriteOffLine : "lowered by"
    WriteOff ||--|{ WriteOffLine : contains
```

## 3. Platform, sign-in and access

`Organization`, `UserAccount`, `UserSession`, `Invitation`, `PlatformInvoice`, `TrailEntry` and `SavedAnswer` belong to the platform. Roles and memberships belong to a client.

```mermaid
erDiagram
    UserAccount ||..o{ Membership : joins
    Organization ||..o{ Membership : admits
    Organization ||..o{ Role : defines
    Membership ||--o{ MembershipRole : has
    Role ||..o{ MembershipRole : "given through"
    Role ||--o{ RolePermission : allows
    UserAccount ||..o{ UserSession : "signs in with"
    UserAccount ||--o{ VoidedTeamPlace : had
    UserAccount ||..o{ Invitation : sends
    Invitation ||--o{ InvitationRole : offers
    Role ||..o{ InvitationRole : "offered by"
```

#### platform.Organization

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Id` | `int` | NOT NULL | PK |  |
| `Name` | `nvarchar(200)` | NOT NULL |  |  |
| `Type` | `nvarchar(30)` | NOT NULL |  | Landlord, Agency, PropertyManager |
| `TimeZone` | `nvarchar(100)` | NOT NULL |  |  |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  | used when a price states none, starts as KES |
| `IsActive` | `bit` | NOT NULL |  | false while suspended |
| `Version` | `int` | NOT NULL |  |  |

#### auth.UserAccount

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Email` | `nvarchar(254)` | NOT NULL | Unique | lower case |
| `MobileNumber` | `nvarchar(16)` | NOT NULL | Unique | with country code |
| `FirstName` | `nvarchar(100)` | NOT NULL |  |  |
| `MiddleName` | `nvarchar(100)` | NULL |  |  |
| `LastName` | `nvarchar(100)` | NOT NULL |  |  |
| `IsEmailConfirmed` | `bit` | NOT NULL |  |  |
| `IsMobileConfirmed` | `bit` | NOT NULL |  |  |
| `PasswordHash` | `nvarchar(200)` | NOT NULL |  |  |
| `MustChangePassword` | `bit` | NOT NULL |  |  |
| `PlatformRole` | `nvarchar(30)` | NULL |  | SuperAdmin or TeamMember |
| `FailedSignIns` | `int` | NOT NULL |  |  |
| `LockedUntil` | `datetime2(7)` | NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### auth.VoidedTeamPlace

Voidable, always filled in.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `UserId` | `uniqueidentifier` | NOT NULL | FK | to UserAccount |

#### auth.UserSession

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `UserId` | `uniqueidentifier` | NOT NULL | Link | to UserAccount |
| `OrganizationId` | `int` | NULL | Link | the one being worked in |
| `RefreshTokenHash` | `char(64)` | NOT NULL |  |  |
| `PreviousRefreshTokenHash` | `char(64)` | NULL |  | detects reuse |
| `RefreshedAt` | `datetime2(7)` | NOT NULL |  |  |
| `ExpiresAt` | `datetime2(7)` | NOT NULL |  |  |
| `RevokedAt` | `datetime2(7)` | NULL |  |  |

#### auth.Role

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, Link | to Organization |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Name` | `nvarchar(50)` | NOT NULL |  |  |
| `IsAdministrator` | `bit` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### auth.RolePermission

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK | to Role |
| `RoleId` | `uniqueidentifier` | NOT NULL | PK, FK | to Role |
| `PermissionCode` | `nvarchar(50)` | NOT NULL | PK | such as leases.sign |

#### auth.Membership

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, Link | to Organization |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `UserId` | `uniqueidentifier` | NOT NULL | Link | to UserAccount |
| `IsActive` | `bit` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### auth.MembershipRole

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK | to Membership and Role |
| `MembershipId` | `uniqueidentifier` | NOT NULL | PK, FK | to Membership |
| `RoleId` | `uniqueidentifier` | NOT NULL | PK, Link | to Role |

#### auth.Invitation

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Kind` | `nvarchar(30)` | NOT NULL |  | Client, Staff, TeamMember |
| `Channel` | `nvarchar(30)` | NOT NULL |  | Email, Sms |
| `SentTo` | `nvarchar(254)` | NOT NULL |  |  |
| `OrganizationId` | `int` | NULL | Link | set for staff |
| `TokenHash` | `char(64)` | NOT NULL |  |  |
| `InvitedByUserId` | `uniqueidentifier` | NOT NULL | Link | to UserAccount |
| `SentAt` | `datetime2(7)` | NOT NULL |  |  |
| `ExpiresAt` | `datetime2(7)` | NOT NULL |  |  |
| `ClosedAt` | `datetime2(7)` | NULL |  |  |

#### auth.InvitationRole

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `InvitationId` | `uniqueidentifier` | NOT NULL | PK, FK | to Invitation |
| `RoleId` | `uniqueidentifier` | NOT NULL | PK, Link | to Role |
| `OrganizationId` | `int` | NOT NULL | Link | to Role |

```mermaid
erDiagram
    Organization ||..o{ PlatformInvoice : pays
    PlatformInvoice ||--|{ PlatformInvoiceLine : lists
    UserAccount |o..o{ TrailEntry : "acted in"
    UserAccount ||..o{ SavedAnswer : "was given"
```

#### platform.PlatformInvoice

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Number` | `int` | NULL | Unique | given when sent, shown as INV-00001 |
| `OrganizationId` | `int` | NOT NULL | Link | the client who pays |
| `ClientName` | `nvarchar(200)` | NOT NULL |  | copied when sent |
| `Status` | `nvarchar(30)` | NOT NULL |  | Draft, Sent, Paid, Void |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  |  |
| `PaymentDays` | `int` | NOT NULL |  |  |
| `Note` | `nvarchar(1000)` | NULL |  |  |
| `CreatedAt` | `datetime2(7)` | NOT NULL |  |  |
| `IssuedOn` | `date` | NULL |  |  |
| `DueOn` | `date` | NULL |  |  |
| `PaidOn` | `date` | NULL |  |  |

#### platform.PlatformInvoiceLine

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `PlatformInvoiceId` | `uniqueidentifier` | NOT NULL | PK, FK | to PlatformInvoice |
| `Position` | `int` | NOT NULL | PK |  |
| `Description` | `nvarchar(200)` | NOT NULL |  |  |
| `Quantity` | `decimal(18,4)` | NOT NULL |  |  |
| `UnitPrice` | `decimal(19,4)` | NOT NULL |  |  |

#### platform.NumberSequence

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Name` | `nvarchar(30)` | NOT NULL | PK | platform invoices |
| `LastNumber` | `int` | NOT NULL |  |  |

#### platform.TrailEntry

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `OccurredAt` | `datetime2(7)` | NOT NULL |  |  |
| `OrganizationId` | `int` | NULL | Link | empty for the platform's own |
| `UserId` | `uniqueidentifier` | NULL | Link | empty if nobody was signed in |
| `Action` | `nvarchar(30)` | NOT NULL |  | Added, Changed, Voided, SignedIn, SignInFailed, SignedOut |
| `RecordType` | `nvarchar(100)` | NOT NULL |  |  |
| `RecordId` | `nvarchar(100)` | NOT NULL |  |  |
| `RecordName` | `nvarchar(max)` | NULL |  |  |
| `Changes` | `nvarchar(max)` | NOT NULL |  | JSON: field, before, after. Sensitive values hidden |

#### platform.SavedAnswer

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `UserId` | `uniqueidentifier` | NOT NULL | PK, Link | to UserAccount |
| `IdempotencyKey` | `nvarchar(100)` | NOT NULL | PK |  |
| `Fingerprint` | `char(64)` | NOT NULL |  | of the request, so a key cannot be reused for another |
| `Status` | `int` | NOT NULL |  |  |
| `Body` | `nvarchar(max)` | NOT NULL |  | the JSON that was answered |
| `Location` | `nvarchar(2000)` | NULL |  |  |
| `SavedAt` | `datetime2(7)` | NOT NULL |  | kept for one day |

## 4. Parties

One table for everyone a client deals with. A person who rents a flat and also signs for a company exists once.

```mermaid
erDiagram
    Party ||--o| PartyIndividual : "is a person"
    Party ||--o| PartyCompany : "is a company"
    Party ||--o{ PartyRole : "acts as"
    PartyCompany ||--o{ CompanyRepresentative : authorizes
    PartyIndividual ||..o{ CompanyRepresentative : represents
```

#### party.Party

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `PartyType` | `nvarchar(30)` | NOT NULL |  | Individual, Company |
| `DisplayName` | `nvarchar(302)` | NOT NULL |  |  |
| `Email` | `nvarchar(254)` | NULL |  | required for tenants |
| `MobileNumber` | `nvarchar(16)` | NULL |  | required for tenants |
| `TaxNumber` | `nvarchar(50)` | NULL |  |  |
| `IdentityKey` | `char(64)` | NULL |  | finds duplicates |
| `Status` | `nvarchar(30)` | NOT NULL |  | Active, Archived |
| `Version` | `int` | NOT NULL |  |  |

#### party.PartyRole

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `PartyId` | `uniqueidentifier` | NOT NULL | FK | to Party |
| `Role` | `nvarchar(30)` | NOT NULL |  | Tenant, Owner, Guarantor |

#### party.PartyIndividual

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `PartyId` | `uniqueidentifier` | NOT NULL | PK, FK | to Party |
| `FirstName` | `nvarchar(100)` | NOT NULL |  |  |
| `MiddleName` | `nvarchar(100)` | NULL |  |  |
| `LastName` | `nvarchar(100)` | NOT NULL |  |  |
| `NationalityCode` | `nchar(2)` | NULL |  | required for tenants |
| `Gender` | `nvarchar(30)` | NULL |  | required for tenants. Male, Female, Other |
| `DateOfBirth` | `date` | NULL |  | required for tenants |
| `IdDocumentType` | `nvarchar(30)` | NULL |  | required for tenants. NationalId, Passport, AlienId, MilitaryId, Other |
| `IdDocumentNumber` | `nvarchar(50)` | NULL |  | required for tenants. Encrypted |

#### party.PartyCompany

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `PartyId` | `uniqueidentifier` | NOT NULL | PK, FK | to Party |
| `LegalName` | `nvarchar(200)` | NOT NULL |  |  |
| `RegistrationNumber` | `nvarchar(50)` | NULL |  |  |
| `RegisteredAddress` | `nvarchar(300)` | NULL |  |  |
| `NatureOfBusiness` | `nvarchar(200)` | NULL |  |  |

#### party.CompanyRepresentative

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `CompanyPartyId` | `uniqueidentifier` | NOT NULL | FK | to PartyCompany |
| `PersonPartyId` | `uniqueidentifier` | NOT NULL | Link | to PartyIndividual |
| `JobTitle` | `nvarchar(100)` | NULL |  |  |
| `CanSign` | `bit` | NOT NULL |  |  |
| `CanReceiveNotices` | `bit` | NOT NULL |  |  |
| `AuthorizedFrom` | `date` | NOT NULL |  |  |
| `AuthorizedTo` | `date` | NULL |  |  |

- **`IdentityKey` is stored as a keyed hash (HMAC).** The API builds it from the ID or registration number, so saving it as it is would leave the number readable. It is only ever compared for equality. It is not unique, because a user can confirm that a repeat is intended.
- **Encrypting `IdDocumentNumber`** does not affect search, which looks at name, email and mobile number only. How it is encrypted is chosen with data access. The type shown holds with SQL Server's Always Encrypted. If the API encrypts it instead, the column becomes `varbinary(256)`.

## 5. Properties and units

```mermaid
erDiagram
    Party |o..o{ Property : "owns, for agencies"
    Property ||..o{ UnitCategory : has
    UnitKind ||..o{ UnitCategory : describes
    UnitCategory ||..o{ Unit : classifies
    Unit ||--o{ UnitSpace : "may be split into"
    AttributeDefinition ||..o{ UnitCategoryAttribute : "default value"
    AttributeDefinition ||..o{ UnitAttribute : "unit value"
    UnitCategory ||--o{ UnitCategoryAttribute : has
    Unit ||--o{ UnitAttribute : has
```

#### property.Property

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Code` | `nvarchar(20)` | NOT NULL | Unique |  |
| `Name` | `nvarchar(200)` | NOT NULL |  |  |
| `PropertyType` | `nvarchar(30)` | NOT NULL |  | Residential, Commercial, MixedUse. A label only |
| `OwnerPartyId` | `uniqueidentifier` | NULL | Link | to Party |
| `AddressLine` | `nvarchar(300)` | NOT NULL |  |  |
| `City` | `nvarchar(100)` | NOT NULL |  |  |
| `CountryCode` | `nchar(2)` | NOT NULL |  |  |
| `Status` | `nvarchar(30)` | NOT NULL |  | Active, Archived |
| `Version` | `int` | NOT NULL |  |  |

#### property.UnitKind

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Code` | `nvarchar(50)` | NOT NULL | Unique | Bedsitter, Shop, Office, Warehouse and so on |
| `Name` | `nvarchar(100)` | NOT NULL |  |  |
| `UsageClass` | `nvarchar(30)` | NOT NULL |  | Residential, Commercial |
| `IsSystem` | `bit` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### property.UnitCategory

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `PropertyId` | `uniqueidentifier` | NOT NULL | Link | to Property |
| `UnitKindId` | `uniqueidentifier` | NOT NULL | Link | to UnitKind |
| `Name` | `nvarchar(100)` | NOT NULL |  |  |
| `LettingMode` | `nvarchar(30)` | NOT NULL |  | WholeUnit, BySpace. Default for its units |
| `IsActive` | `bit` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### property.Unit

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `PropertyId` | `uniqueidentifier` | NOT NULL | Link | to Property |
| `UnitCategoryId` | `uniqueidentifier` | NOT NULL | Link | to UnitCategory |
| `UnitNumber` | `nvarchar(100)` | NOT NULL |  | the client's own name for the room |
| `Block` | `nvarchar(50)` | NULL |  |  |
| `Floor` | `nvarchar(20)` | NULL |  |  |
| `AreaSqm` | `decimal(18,4)` | NULL |  |  |
| `MaxOccupants` | `int` | NULL |  |  |
| `LettingMode` | `nvarchar(30)` | NOT NULL |  | WholeUnit, BySpace |
| `OperationalStatus` | `nvarchar(30)` | NOT NULL |  | Available, OutOfService, Retired |
| `Version` | `int` | NOT NULL |  |  |

#### property.UnitSpace

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `UnitId` | `uniqueidentifier` | NOT NULL | FK | to Unit |
| `Label` | `nvarchar(50)` | NOT NULL |  | Bed A, Desk 4 and so on |
| `OperationalStatus` | `nvarchar(30)` | NOT NULL |  | Available, OutOfService, Retired |

#### property.AttributeDefinition

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Code` | `nvarchar(50)` | NOT NULL | Unique | such as floor_load or has_balcony |
| `Name` | `nvarchar(100)` | NOT NULL |  |  |
| `DataType` | `nvarchar(30)` | NOT NULL |  | Text, Number, Date, YesNo |
| `UnitOfMeasure` | `nvarchar(20)` | NULL |  |  |
| `UsageClass` | `nvarchar(30)` | NULL |  | limits where it is offered, Residential, Commercial |
| `Version` | `int` | NOT NULL |  |  |

#### property.UnitCategoryAttribute

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `UnitCategoryId` | `uniqueidentifier` | NOT NULL | PK, FK | to UnitCategory |
| `AttributeDefinitionId` | `uniqueidentifier` | NOT NULL | PK, Link | to AttributeDefinition |
| `ValueText` | `nvarchar(500)` | NULL |  |  |
| `ValueNumber` | `decimal(18,4)` | NULL |  |  |
| `ValueDate` | `date` | NULL |  |  |
| `ValueYesNo` | `bit` | NULL |  |  |

#### property.UnitAttribute

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `UnitId` | `uniqueidentifier` | NOT NULL | PK, FK | to Unit |
| `AttributeDefinitionId` | `uniqueidentifier` | NOT NULL | PK, Link | to AttributeDefinition |
| `ValueText` | `nvarchar(500)` | NULL |  |  |
| `ValueNumber` | `decimal(18,4)` | NULL |  |  |
| `ValueDate` | `date` | NULL |  |  |
| `ValueYesNo` | `bit` | NULL |  |  |

- **Vacant and occupied are not stored.** They come from leases, so they cannot disagree with them. Only facts nobody can derive, such as "out of service", are stored.
- **Attributes describe; they never price.** Anything that affects money has a proper column.

## 6. Charges, price list and payment methods

```mermaid
erDiagram
    UnitCategory |o..o{ ListPrice : "default price"
    Unit |o..o{ ListPrice : "price override"
    ChargeType ||..o{ ListPrice : "priced as"
```

#### billing.ChargeType

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Code` | `nvarchar(50)` | NOT NULL | Unique |  |
| `Name` | `nvarchar(100)` | NOT NULL |  |  |
| `Category` | `nvarchar(30)` | NOT NULL |  | BaseRent, SecurityDeposit, ServiceCharge, Utility, Parking, Maintenance, Other |
| `BillingTiming` | `nvarchar(30)` | NOT NULL |  | Advance, Arrears |
| `Calculation` | `nvarchar(30)` | NOT NULL |  | Fixed, PerArea, Usage |
| `UnitOfMeasure` | `nvarchar(20)` | NULL |  | set for Usage |
| `IsActive` | `bit` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### billing.ListPrice

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `UnitCategoryId` | `uniqueidentifier` | NULL | Link | to UnitCategory |
| `UnitId` | `uniqueidentifier` | NULL | Link | to Unit |
| `ChargeTypeId` | `uniqueidentifier` | NOT NULL | Link | to ChargeType |
| `LettingMode` | `nvarchar(30)` | NOT NULL |  | WholeUnit, BySpace |
| `Amount` | `decimal(19,4)` | NOT NULL |  |  |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  |  |
| `IntervalCount` | `int` | NULL |  | empty means one-off |
| `IntervalUnit` | `nvarchar(30)` | NULL |  | Week, Month, Year |
| `EffectiveFrom` | `date` | NOT NULL |  |  |
| `EffectiveTo` | `date` | NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### billing.PaymentMethod

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Code` | `nvarchar(50)` | NOT NULL | Unique |  |
| `Name` | `nvarchar(100)` | NOT NULL |  |  |
| `Kind` | `nvarchar(30)` | NOT NULL |  | Cash, BankTransfer, MobileMoney, Card, Cheque, Other |
| `Instructions` | `nvarchar(500)` | NULL |  | what tenants are told |
| `RequiresReference` | `bit` | NOT NULL |  |  |
| `IsActive` | `bit` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

- **A list price is only a starting value for a draft lease.** Each row belongs to a category or a unit, never both. The unit's price wins.
- **The latest price that has started applies.** `EffectiveTo` is only for ending a price early, and an older price does not come back when a newer one ends.

## 7. Leases and utility bills

`LeaseTerms` is the contractual snapshot. It is frozen once the lease is recorded as signed, and a change after that adds a version.

```mermaid
erDiagram
    Property ||..o{ Lease : "let under"
    Lease ||--|{ LeasedUnit : covers
    Lease ||--|{ LeaseTerms : "agreed as versions"
    LeaseTerms ||--|{ LeaseTenant : binds
    LeaseTerms ||--|{ LeaseCharge : sets
    Unit ||..o{ LeasedUnit : "let as"
    UnitSpace |o..o{ LeasedUnit : "let as"
    Party ||..o{ LeaseTenant : "rents as"
    ChargeType ||..o{ LeaseCharge : "charged as"
    Unit ||..o{ UtilityBill : "billed for"
    Lease |o..o{ UtilityBill : "billed to"
    ChargeType ||..o{ UtilityBill : "billed as"
```

#### leasing.Lease

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Number` | `int` | NULL | Unique | given when signed, shown as LSE-00001 |
| `PropertyId` | `uniqueidentifier` | NOT NULL | Link | to Property |
| `StartsOn` | `date` | NOT NULL |  |  |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  |  |
| `SignedOn` | `date` | NULL |  | empty while a draft |
| `LastDay` | `date` | NULL |  | set when the tenant leaves or gives notice |
| `EndReason` | `nvarchar(300)` | NULL |  |  |
| `CreatedAt` | `datetime2(7)` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### leasing.LeasedUnit

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `LeaseId` | `uniqueidentifier` | NOT NULL | PK, FK | to Lease |
| `Position` | `int` | NOT NULL | PK |  |
| `UnitId` | `uniqueidentifier` | NOT NULL | Link | to Unit |
| `UnitSpaceId` | `uniqueidentifier` | NULL | Link | to UnitSpace |
| `Name` | `nvarchar(160)` | NOT NULL |  | copied |

#### leasing.LeaseTerms

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `LeaseId` | `uniqueidentifier` | NOT NULL | PK, FK | to Lease |
| `TermsVersion` | `int` | NOT NULL | PK | 1 for the first terms |
| `EffectiveFrom` | `date` | NOT NULL |  | applies until the next version starts |
| `SignedOn` | `date` | NULL |  | empty while a draft |
| `Reason` | `nvarchar(300)` | NULL |  | why the terms changed |
| `EndsOn` | `date` | NULL |  | the agreed end |
| `DueDay` | `int` | NOT NULL |  | 1 to 28 |
| `ChargePartMonthsInFull` | `bit` | NOT NULL |  | false charges part months by the day |
| `PenaltyKind` | `nvarchar(30)` | NULL |  | Percentage, Amount |
| `PenaltyValue` | `decimal(19,4)` | NULL |  | a percentage or an amount |
| `PenaltyGraceDays` | `int` | NULL |  |  |
| `IncreaseKind` | `nvarchar(30)` | NULL |  | Percentage, Amount |
| `IncreaseValue` | `decimal(19,4)` | NULL |  | a percentage or an amount |
| `IncreaseNextOn` | `date` | NULL |  |  |
| `IncreaseEveryMonths` | `int` | NULL |  | empty means it happens once |
| `Notes` | `nvarchar(2000)` | NULL |  |  |

#### leasing.LeaseTenant

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `LeaseId` | `uniqueidentifier` | NOT NULL | PK, FK | to LeaseTerms |
| `TermsVersion` | `int` | NOT NULL | PK, FK | to LeaseTerms |
| `PartyId` | `uniqueidentifier` | NOT NULL | PK, Link | to Party |
| `Position` | `int` | NOT NULL |  | 1 is named first |
| `Name` | `nvarchar(302)` | NOT NULL |  | copied |

#### leasing.LeaseCharge

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `LeaseId` | `uniqueidentifier` | NOT NULL | PK, FK | to LeaseTerms |
| `TermsVersion` | `int` | NOT NULL | PK, FK | to LeaseTerms |
| `ChargeTypeId` | `uniqueidentifier` | NOT NULL | PK, Link | to ChargeType |
| `Position` | `int` | NOT NULL |  |  |
| `Name` | `nvarchar(100)` | NOT NULL |  | copied |
| `Category` | `nvarchar(30)` | NOT NULL |  | copied, BaseRent, SecurityDeposit, ServiceCharge, Utility, Parking, Maintenance, Other |
| `BillingTiming` | `nvarchar(30)` | NOT NULL |  | copied, Advance, Arrears, Advance, Arrears |
| `Amount` | `decimal(19,4)` | NOT NULL |  | for each payment, or for each unit used |
| `EveryMonths` | `int` | NULL |  | empty if paid once or by meter |
| `UnitOfMeasure` | `nvarchar(20)` | NULL |  | copied, set if by meter |

#### leasing.UtilityBill

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `PropertyId` | `uniqueidentifier` | NOT NULL | Link | to Property |
| `UnitId` | `uniqueidentifier` | NOT NULL | Link | to Unit |
| `UnitNumber` | `nvarchar(100)` | NOT NULL |  | copied |
| `LeaseId` | `uniqueidentifier` | NULL | Link | to Lease, empty for an empty room |
| `ChargeTypeId` | `uniqueidentifier` | NOT NULL | Link | to ChargeType |
| `ChargeName` | `nvarchar(100)` | NOT NULL |  | copied |
| `Month` | `date` | NOT NULL |  | the first day of it |
| `PreviousReading` | `decimal(18,4)` | NULL |  | empty for a set amount |
| `Reading` | `decimal(18,4)` | NULL |  | empty for a set amount |
| `UnitOfMeasure` | `nvarchar(20)` | NULL |  | copied |
| `Price` | `decimal(19,4)` | NOT NULL |  | for each unit used, or the whole amount |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  |  |
| `CreatedAt` | `datetime2(7)` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

- **Status is worked out, not stored:** Draft, Upcoming, Active, Ended or Void, from the dates.
- **Occupancy is worked out from `LeasedUnit` and the lease's dates.** There is no table for it.
- **Two beds of one room can be on one lease**, so `LeasedUnit` is keyed by position and not by room.

## 8. Invoices, payments and write-offs

```mermaid
erDiagram
    Lease ||..o{ Invoice : "billed by"
    Invoice ||--|{ InvoiceLine : contains
    Invoice ||--|{ InvoiceTenant : "addressed to"
    UtilityBill |o..o{ InvoiceLine : "charged as"
    Lease ||..o{ Payment : "paid by"
    Payment ||--|{ PaymentTenant : "received from"
    PaymentMethod ||..o{ Payment : "used for"
    Lease ||..o{ WriteOff : "not collected"
    WriteOff ||--|{ WriteOffTenant : "owed by"
    WriteOff ||--|{ WriteOffLine : contains
    Invoice ||..o{ WriteOffLine : "lowered by"
```

#### billing.Invoice

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Number` | `int` | NOT NULL | Unique | shown as INV-00001 |
| `LeaseId` | `uniqueidentifier` | NOT NULL | Link | to Lease |
| `LeaseReference` | `nvarchar(20)` | NOT NULL |  | copied |
| `PropertyId` | `uniqueidentifier` | NOT NULL | Link | to Property |
| `Rooms` | `nvarchar(max)` | NOT NULL |  | copied, a JSON list of names |
| `Month` | `date` | NOT NULL |  | the first day of it |
| `IssuedOn` | `date` | NOT NULL |  |  |
| `DueOn` | `date` | NOT NULL |  |  |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  |  |
| `CreatedAt` | `datetime2(7)` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### billing.InvoiceTenant

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `InvoiceId` | `uniqueidentifier` | NOT NULL | PK, FK | to Invoice |
| `PartyId` | `uniqueidentifier` | NOT NULL | PK, Link | to Party |
| `Position` | `int` | NOT NULL |  |  |
| `Name` | `nvarchar(302)` | NOT NULL |  | copied |

#### billing.InvoiceLine

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `InvoiceId` | `uniqueidentifier` | NOT NULL | PK, FK | to Invoice |
| `Position` | `int` | NOT NULL | PK |  |
| `ChargeTypeId` | `uniqueidentifier` | NOT NULL | Link | to ChargeType |
| `Name` | `nvarchar(100)` | NOT NULL |  | copied |
| `FromDate` | `date` | NOT NULL |  |  |
| `ToDate` | `date` | NOT NULL |  |  |
| `Amount` | `decimal(19,4)` | NOT NULL |  |  |
| `UtilityBillId` | `uniqueidentifier` | NULL | Link | to UtilityBill |
| `Room` | `nvarchar(100)` | NULL |  | for a utility bill |
| `Used` | `decimal(18,4)` | NULL |  |  |
| `UnitOfMeasure` | `nvarchar(20)` | NULL |  |  |
| `PricePerUnit` | `decimal(19,4)` | NULL |  |  |

#### billing.Payment

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Number` | `int` | NOT NULL | Unique | shown as PAY-00001 |
| `LeaseId` | `uniqueidentifier` | NOT NULL | Link | to Lease |
| `LeaseReference` | `nvarchar(20)` | NOT NULL |  | copied |
| `PropertyId` | `uniqueidentifier` | NOT NULL | Link | to Property |
| `Rooms` | `nvarchar(max)` | NOT NULL |  | copied, a JSON list of names |
| `PaymentMethodId` | `uniqueidentifier` | NOT NULL | Link | to PaymentMethod |
| `MethodName` | `nvarchar(100)` | NOT NULL |  | copied |
| `TransactionCode` | `nvarchar(100)` | NULL |  |  |
| `Amount` | `decimal(19,4)` | NOT NULL |  |  |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  |  |
| `PaidOn` | `date` | NOT NULL |  |  |
| `Note` | `nvarchar(500)` | NULL |  |  |
| `CreatedAt` | `datetime2(7)` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### billing.PaymentTenant

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `PaymentId` | `uniqueidentifier` | NOT NULL | PK, FK | to Payment |
| `PartyId` | `uniqueidentifier` | NOT NULL | PK, Link | to Party |
| `Position` | `int` | NOT NULL |  |  |
| `Name` | `nvarchar(302)` | NOT NULL |  | copied |

#### billing.WriteOff

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Number` | `int` | NOT NULL | Unique | shown as WOF-00001 |
| `LeaseId` | `uniqueidentifier` | NOT NULL | Link | to Lease |
| `LeaseReference` | `nvarchar(20)` | NOT NULL |  | copied |
| `PropertyId` | `uniqueidentifier` | NOT NULL | Link | to Property |
| `Rooms` | `nvarchar(max)` | NOT NULL |  | copied, a JSON list of names |
| `CurrencyCode` | `nchar(3)` | NOT NULL |  |  |
| `WrittenOffOn` | `date` | NOT NULL |  |  |
| `Reason` | `nvarchar(300)` | NOT NULL |  |  |
| `CreatedAt` | `datetime2(7)` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### billing.WriteOffTenant

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `WriteOffId` | `uniqueidentifier` | NOT NULL | PK, FK | to WriteOff |
| `PartyId` | `uniqueidentifier` | NOT NULL | PK, Link | to Party |
| `Position` | `int` | NOT NULL |  |  |
| `Name` | `nvarchar(302)` | NOT NULL |  | copied |

#### billing.WriteOffLine

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `WriteOffId` | `uniqueidentifier` | NOT NULL | PK, FK | to WriteOff |
| `InvoiceId` | `uniqueidentifier` | NOT NULL | PK, Link | to Invoice |
| `Position` | `int` | NOT NULL |  |  |
| `InvoiceReference` | `nvarchar(20)` | NOT NULL |  | copied |
| `Month` | `date` | NOT NULL |  | copied |
| `Amount` | `decimal(19,4)` | NOT NULL |  |  |

#### billing.NumberSequence

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Name` | `nvarchar(30)` | NOT NULL | PK | Lease, Invoice, Payment, WriteOff |
| `LastNumber` | `int` | NOT NULL |  |  |

- **Which payment paid which charge is worked out, not stored:** oldest charge first. Totals, balances, arrears and invoice status are worked out too, so they cannot drift from the records.
- **Tenants are a table, not text**, because invoices, payments and write-offs are searched by tenant. Rooms are only ever shown, so they stay a list in one column.
- **Numbers have no gaps.** Each client has its own `NumberSequence`. The next number is taken in the same transaction as the record, so a failed save gives it back. A SQL Server `SEQUENCE` would leave gaps.

## 9. Documents and messages

```mermaid
erDiagram
    MessageTemplate ||..o{ Notification : "written from"
    Notification ||--|{ NotificationDelivery : "sent as"
    Party ||..o{ NotificationDelivery : receives
```

#### files.Document

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `OwnerType` | `nvarchar(30)` | NOT NULL |  | Party, User, Property, Unit, Lease, Payment |
| `OwnerId` | `uniqueidentifier` | NOT NULL | Link | checked by the API, not a foreign key |
| `FileName` | `nvarchar(200)` | NOT NULL |  |  |
| `ContentType` | `nvarchar(100)` | NOT NULL |  |  |
| `SizeBytes` | `bigint` | NOT NULL |  |  |
| `Description` | `nvarchar(200)` | NULL |  |  |
| `UploadedByUserId` | `uniqueidentifier` | NOT NULL | Link | to UserAccount |
| `UploadedAt` | `datetime2(7)` | NOT NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### messaging.MessageTemplate

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `Name` | `nvarchar(100)` | NOT NULL |  |  |
| `Kind` | `nvarchar(30)` | NOT NULL |  | Welcome, GeneralNotice, PaymentMethodChange |
| `Subject` | `nvarchar(150)` | NULL |  |  |
| `EmailText` | `nvarchar(max)` | NULL |  | up to 5000 characters |
| `SmsText` | `nvarchar(1000)` | NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### messaging.Notification

Voidable.

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK |  |
| `Id` | `uniqueidentifier` | NOT NULL | PK |  |
| `TemplateId` | `uniqueidentifier` | NOT NULL | Link | to MessageTemplate |
| `TemplateName` | `nvarchar(100)` | NOT NULL |  | copied |
| `Kind` | `nvarchar(30)` | NOT NULL |  | copied, Welcome, GeneralNotice, PaymentMethodChange |
| `Audience` | `nvarchar(30)` | NOT NULL |  | Party, Property, AllTenants |
| `CreatedByUserId` | `uniqueidentifier` | NOT NULL | Link | to UserAccount |
| `CreatedAt` | `datetime2(7)` | NOT NULL |  |  |
| `ApprovedByUserId` | `uniqueidentifier` | NULL | Link | to UserAccount |
| `ApprovedAt` | `datetime2(7)` | NULL |  |  |
| `Version` | `int` | NOT NULL |  |  |

#### messaging.NotificationDelivery

| Column | Type | Null | Key | Notes |
|---|---|---|---|---|
| `OrganizationId` | `int` | NOT NULL | PK, FK |  |
| `NotificationId` | `uniqueidentifier` | NOT NULL | PK, FK | to Notification |
| `Position` | `int` | NOT NULL | PK |  |
| `PartyId` | `uniqueidentifier` | NOT NULL | Link | to Party |
| `Name` | `nvarchar(302)` | NOT NULL |  | copied |
| `Channel` | `nvarchar(30)` | NOT NULL |  | Email, Sms |
| `SentTo` | `nvarchar(254)` | NOT NULL |  | email or mobile number used |
| `Subject` | `nvarchar(max)` | NULL |  | email only |
| `Body` | `nvarchar(max)` | NOT NULL |  | as it was written for this person |
| `Status` | `nvarchar(30)` | NOT NULL |  | Waiting, Recorded, Failed |

- **The files themselves are not in the database.** `IFileStore` keeps them, found by organization and document ID.
- **A notification's status is worked out:** awaiting approval, released or void.
- **When real email and SMS providers are added**, deliveries are saved as `Waiting` and sent after the transaction commits, so a slow provider does not hold up other changes. Today they are recorded during the request.

## 10. Keys, unique indexes and checks

For client tables, every unique and other index below starts with `OrganizationId`, left out here for space.

### Foreign keys

| Child | Parent |
|---|---|
| `VoidedTeamPlace (UserId)` | `UserAccount (Id)` |
| `RolePermission (OrganizationId, RoleId)` | `Role (OrganizationId, Id)` |
| `MembershipRole (OrganizationId, MembershipId)` | `Membership (OrganizationId, Id)` |
| `InvitationRole (InvitationId)` | `Invitation (Id)` |
| `PlatformInvoiceLine (PlatformInvoiceId)` | `PlatformInvoice (Id)` |
| `PartyRole (OrganizationId, PartyId)` | `Party (OrganizationId, Id)` |
| `PartyIndividual (OrganizationId, PartyId)` | `Party (OrganizationId, Id)` |
| `PartyCompany (OrganizationId, PartyId)` | `Party (OrganizationId, Id)` |
| `CompanyRepresentative (OrganizationId, CompanyPartyId)` | `PartyCompany (OrganizationId, PartyId)` |
| `UnitSpace (OrganizationId, UnitId)` | `Unit (OrganizationId, Id)` |
| `UnitAttribute (OrganizationId, UnitId)` | `Unit (OrganizationId, Id)` |
| `UnitCategoryAttribute (OrganizationId, UnitCategoryId)` | `UnitCategory (OrganizationId, Id)` |
| `LeasedUnit (OrganizationId, LeaseId)` | `Lease (OrganizationId, Id)` |
| `LeaseTerms (OrganizationId, LeaseId)` | `Lease (OrganizationId, Id)` |
| `LeaseTenant (OrganizationId, LeaseId, TermsVersion)` | `LeaseTerms (OrganizationId, LeaseId, TermsVersion)` |
| `LeaseCharge (OrganizationId, LeaseId, TermsVersion)` | `LeaseTerms (OrganizationId, LeaseId, TermsVersion)` |
| `InvoiceTenant (OrganizationId, InvoiceId)` | `Invoice (OrganizationId, Id)` |
| `InvoiceLine (OrganizationId, InvoiceId)` | `Invoice (OrganizationId, Id)` |
| `PaymentTenant (OrganizationId, PaymentId)` | `Payment (OrganizationId, Id)` |
| `WriteOffTenant (OrganizationId, WriteOffId)` | `WriteOff (OrganizationId, Id)` |
| `WriteOffLine (OrganizationId, WriteOffId)` | `WriteOff (OrganizationId, Id)` |
| `NotificationDelivery (OrganizationId, NotificationId)` | `Notification (OrganizationId, Id)` |

These are all of them. The API checks every other link before saving: the record exists, it belongs to the client, and it fits, for example a room's category is in the same property. Nothing a user entered is ever deleted, so a link cannot be left pointing at a removed record. What the database cannot catch is a faulty write that stores a wrong ID.

### Unique indexes

| Table | Columns | Only where | Prevents |
|---|---|---|---|
| `UserAccount` | `Email`, and separately `MobileNumber` | Across all clients | Two accounts with one sign-in |
| `Membership` | `UserId` | | Joining the same client twice |
| `Role` | `Name` | | Two roles with one name |
| `Property`, `UnitKind`, `ChargeType`, `PaymentMethod`, `AttributeDefinition` | `Code` | | Two records with one code |
| `UnitCategory` | `PropertyId, Name` | | Two categories with one name in a property |
| `Unit` | `PropertyId, UnitNumber` | | Two rooms with one name in a property |
| `UnitSpace` | `UnitId, Label` | | Two beds with one label |
| `PartyRole` | `PartyId, Role` | `VoidedAt IS NULL` | Holding one role twice |
| `ListPrice` | `UnitCategoryId, ChargeTypeId, LettingMode, EffectiveFrom` | `UnitCategoryId IS NOT NULL AND VoidedAt IS NULL` | Two prices starting on one day |
| `ListPrice` | `UnitId, ChargeTypeId, LettingMode, EffectiveFrom` | `UnitId IS NOT NULL AND VoidedAt IS NULL` | The same, for a unit's own price |
| `Lease` | `Number` | `Number IS NOT NULL` | Two leases with one number |
| `LeasedUnit` | `LeaseId, UnitId, UnitSpaceId` | | Listing a room or bed twice |
| `LeaseTerms` | `LeaseId, EffectiveFrom` | `VoidedAt IS NULL` | Two versions starting on one day, or approving one increase twice |
| `LeaseTenant` | `LeaseId, TermsVersion, Position` | | Two tenants in one place in the list |
| `Invoice` | `LeaseId, Month` | `VoidedAt IS NULL` | Charging a month twice |
| `Invoice`, `Payment`, `WriteOff` | `Number` | | Two records with one number |
| `Payment` | `PaymentMethodId, TransactionCode` | `TransactionCode IS NOT NULL AND VoidedAt IS NULL` | Recording one bank or mobile payment twice |
| `UtilityBill` | `LeaseId, UnitId, ChargeTypeId, Month` | `Reading IS NULL AND VoidedAt IS NULL` | Charging a set amount twice in a month |
| `MessageTemplate` | `Name` | `VoidedAt IS NULL` | Two templates with one name |
| `PlatformInvoice` | `Number` | `Number IS NOT NULL` | Two platform invoices with one number |

`SavedAnswer (UserId, IdempotencyKey)` is its primary key, so a repeated request cannot be done twice.

### Other indexes

For the links that are followed, and for what lists are searched or sorted by:

| Table | Columns |
|---|---|
| `Lease` | `PropertyId, StartsOn`, and `SignedOn` |
| `LeasedUnit` | `UnitId` |
| `LeaseTenant`, `InvoiceTenant`, `PaymentTenant`, `WriteOffTenant` | `PartyId` |
| `Invoice` | `PropertyId, Month`, and `LeaseId` |
| `Payment` | `PaidOn`, `PropertyId, PaidOn`, `LeaseId`, and `TransactionCode` |
| `WriteOff` | `WrittenOffOn`, and `LeaseId` |
| `UtilityBill` | `UnitId, ChargeTypeId, Month`, and `LeaseId` |
| `Party` | `DisplayName`, and `IdentityKey` |
| `Document` | `OwnerType, OwnerId` |
| `Notification` | `CreatedAt` |
| `TrailEntry` | `OrganizationId, OccurredAt`, and `RecordType, RecordId` |
| `Membership` | `UserId` alone, for signing in |
| `UserSession` | `UserId` |
| `Invitation` | `OrganizationId, Kind` |
| `Property` | `OwnerPartyId` |
| `Unit` | `UnitCategoryId` |
| `CompanyRepresentative` | `CompanyPartyId`, and `PersonPartyId` |
| `ListPrice` | `UnitCategoryId`, `UnitId`, and `ChargeTypeId` |
| `PartyRole` | `PartyId` |
| `VoidedTeamPlace` | `UserId` |
| `PlatformInvoice` | `OrganizationId` |
| `InvoiceLine` | `UtilityBillId` |
| `WriteOffLine` | `InvoiceId` |
| `NotificationDelivery` | `PartyId` |

### Checks

| Table | Rule |
|---|---|
| Voidable tables | The three void columns are all empty or all filled in |
| `ListPrice` | Exactly one of `UnitCategoryId` and `UnitId`. `Amount` is not negative. `IntervalCount` and `IntervalUnit` are both set or both empty |
| `ListPrice`, `CompanyRepresentative`, `Lease` | The end (`EffectiveTo`, `AuthorizedTo`, `LastDay`) is not before the start |
| `Invoice`, `UtilityBill`, `WriteOffLine` | `Month` is the first day of a month |
| `Lease` | `Number` and `SignedOn` are both set or both empty |
| `LeaseTerms` | `DueDay` is 1 to 28. The penalty columns are all set or all empty. `IncreaseKind`, `IncreaseValue` and `IncreaseNextOn` likewise, and `IncreaseEveryMonths` only with them |
| `UtilityBill` | `PreviousReading` and `Reading` are both set or both empty, and `Reading` is not lower |
| `Payment`, `WriteOffLine`, `PlatformInvoiceLine` | Money and quantities are above zero |

`LeaseTerms.EndsOn` has no check. An approved rent increase keeps the agreed end, which can then be before the day the new terms start.

## 11. Changes that need a transaction

**Each request that changes something is one transaction.** It first takes a lock named for what it changes (`sp_getapplock`, owned by the transaction, waiting at most 30 seconds, then `503`):

| Lock | Taken for |
|---|---|
| `client 12` | Any change to client 12's records |
| `platform` | Any change to the platform's own records |
| `new accounts` | Adding a person, because an email or mobile number is used once across all clients |
| `account {user}` | One person's password and sessions |

A change needing several takes them in that order, so two changes cannot wait for each other forever. This is the `ITurns` interface the API already uses, so the services do not change.

Because a client's changes then run one at a time, each can check and then save safely. That covers the rules no constraint can express:

- Two signed leases never hold the same room or bed on the same day. A whole-room lease conflicts with every bed in it.
- A person is not authorized twice for one company in overlapping periods.
- A meter reading follows on from the last one.
- A utility bill is on only one invoice that is not void.
- Write-offs never add up to more than what is owed.
- A payment without a transaction code, or a write-off, that matches an earlier one is refused until the user confirms it.

In the same transaction:

- The trail entry and the saved answer are written, so there is never a change without them, or them without a change.
- Adding a client saves the organization, its roles, first administrator, unit kinds, charges and payment methods together.

One exception: **a refused sign-in still commits** its count of failed attempts and its trail entry.

## 12. Separation, permissions and triggers

**Keeping clients apart.** `OrganizationId` leads every client table's key, and SQL Server row-level security filters and blocks on it, as in section 5 of the architecture specification. A link holding another client's ID would find nothing when read. Three cases need care:

- The organization is put on the connection as soon as it is known. Onboarding and accepting an invitation learn it part-way through.
- Sign-in happens before an organization is chosen, so a user can also read their own memberships and those roles.
- The platform overview counts across clients. It is one stored procedure, run as a database user the policy lets through, that returns counts and property names only.

**What the API's login may do.** It cannot change tables or the security policy.

| Tables | Allowed |
|---|---|
| `TrailEntry` | Read and add. Never update or delete |
| `Invoice`, `Payment`, `WriteOff`, `UtilityBill` and their child tables | Read and add. Update only the void columns, `Version` and the row details |
| `NotificationDelivery` | Read and add. Update only `Status` |
| `RolePermission`, `MembershipRole`, `UnitCategoryAttribute`, `UnitAttribute` | Also delete, because editing replaces the rows |
| `LeasedUnit`, `LeaseTerms`, `LeaseTenant`, `LeaseCharge` | Also delete, for a draft lease only |
| `SavedAnswer` | Also delete, to clear answers older than a day |
| Everything else | Read, add and update. No delete |

**Triggers**, for what permissions cannot say:

- Once a lease is signed, its rooms, terms, tenants and charges cannot be updated or deleted. The exception is voiding a change that has not started. When signing, the rooms and tenants are written before the signing date.
- A platform invoice that has been sent can only be marked paid or voided.

## 13. Not built, so no tables

| Feature | Waiting for |
|---|---|
| Deposits held, deducted and refunded | Document 3, the calculation rules |
| Late penalties charged. The agreed penalty is already in `LeaseTerms` | Document 3 |
| Refunds, credit notes and tax | Decisions in section 11 of the architecture specification |
| Accounts that each payment method pays into, and a journal | The billing accounts stage |
| Lease templates | Only if clients need them |
| Limiting a team member to some properties | A later decision |
| Support access for the Super Admin | A later stage |
| Forgot password | A later stage |
| A queue for email and SMS, and background jobs | Real providers. Hangfire keeps its own tables |

## 14. How section 26 is covered

| Requirement | Where |
|---|---|
| Residential, commercial and mixed-use properties | `Property.PropertyType`, a label with no effect on calculations |
| Apartments, bedsitters, rooms, houses, shops, offices, warehouses, industrial | `UnitKind`, which each client can extend |
| Shopping complexes | A `Property` with many commercial units |
| Hostels and shared accommodation | `LettingMode = BySpace` with a `UnitSpace` per bed |
| Joint and individual leases | Joint: one lease, several `LeaseTenant` rows. Individual: one lease per `UnitSpace` |
| Weekly, monthly, quarterly, annual and custom frequency | `LeaseCharge.EveryMonths`. Weekly is not built |
| Due dates, grace periods and proration | `LeaseTerms.DueDay`, `PenaltyGraceDays`, `ChargePartMonthsInFull` |
| Security deposits, including negotiated ones | A one-off `LeaseCharge`. Holding and refunding it is not built |
| Service charges, utilities, parking, maintenance, other | `ChargeType.Category` |
| Amount, frequency, effective dates and lease for each charge | `LeaseCharge`, dated by its `LeaseTerms` version |
| Rent-free and fit-out periods | Not built |
| Rent escalation | The increase in `LeaseTerms`, approved before it applies |
| Escalations never alter financial records | An approved increase adds a `LeaseTerms` version. Nothing billed is touched |
| Rent adjustments, renewal | A new `LeaseTerms` version |
| Termination conditions | `LeaseTerms.Notes` for what was agreed, `Lease.LastDay` and `EndReason` for what happened |
| Company tenants with several representatives | `PartyCompany`, `CompanyRepresentative` |
| Configurable unit attributes and pricing | `AttributeDefinition` and its values, `ListPrice` |
| Contractual snapshots | Signed `LeaseTerms` and its children hold copies and are frozen |
| Classification at unit or lease level | `UnitKind.UsageClass` |
| One engine for both categories | Architecture specification, section 4 |

One lease can also cover several units, which commercial tenants often need for adjoining offices or a shop with a store room.
