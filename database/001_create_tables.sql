-- 001: creates the property management tables.
--
-- The design is docs/architecture/02-database-erd.md. Run this once, on a new and empty database:
--
--     sqlcmd -E -S <server> -Q "CREATE DATABASE PropertyManagement"
--     sqlcmd -E -S <server> -d PropertyManagement -b -i database\001_create_tables.sql
--
-- Or open it in SQL Server Management Studio, choose the empty database and run it.
-- It needs SQL Server 2016 or later. The tables are created in one transaction, so a failure leaves none behind.
--
-- Foreign keys join only a child to its parent. Every other ID is checked by the API.
-- Not in this script: row-level security, login permissions and triggers (section 12 of the design).

SET ANSI_NULLS, QUOTED_IDENTIFIER, ANSI_PADDING, ANSI_WARNINGS, ARITHABORT, CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT, NOCOUNT ON;
GO

-- One batch from here to the end, so that a refusal or an error stops everything after it.
IF CAST(PARSENAME(CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), 4) AS int) < 13
    THROW 50000, 'SQL Server 2016 or later is needed.', 1;
IF DB_ID() <= 4
    THROW 50001, 'This is a system database. Create a new, empty database and run the script there.', 1;
IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)
    THROW 50002, 'This database already has tables. Run the script on a new, empty database.', 1;
IF CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128)) NOT LIKE N'%[_]CI[_]%'
    THROW 50003, 'The database must compare text without case. Create it with a case-insensitive collation.', 1;

-- Reading never waits for a change. For MAXDOP, see section 5 of the architecture specification.
ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
EXEC (N'ALTER DATABASE SCOPED CONFIGURATION SET MAXDOP = 1;');

BEGIN TRANSACTION;

EXEC (N'CREATE SCHEMA platform;');
EXEC (N'CREATE SCHEMA auth;');
EXEC (N'CREATE SCHEMA party;');
EXEC (N'CREATE SCHEMA property;');
EXEC (N'CREATE SCHEMA billing;');
EXEC (N'CREATE SCHEMA leasing;');
EXEC (N'CREATE SCHEMA messaging;');
EXEC (N'CREATE SCHEMA files;');

-- ----------------------------------------------------------------------------------------------------
-- platform
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE platform.Organization
(
    Id               int IDENTITY(1, 1)  NOT NULL,
    Name             nvarchar(200)       NOT NULL,
    Type             nvarchar(30)        NOT NULL,
    TimeZone         nvarchar(100)       NOT NULL,
    CurrencyCode     nchar(3)            NOT NULL,
    IsActive         bit                 NOT NULL,
    Version          int                 NOT NULL,
    CreatedAt        datetime2(7)        NOT NULL,
    CreatedByUserId  uniqueidentifier    NULL,
    UpdatedAt        datetime2(7)        NOT NULL,
    UpdatedByUserId  uniqueidentifier    NULL,
    CONSTRAINT PK_Organization PRIMARY KEY (Id),
    CONSTRAINT CK_Organization_Type CHECK (Type IN (N'Landlord', N'Agency', N'PropertyManager'))
);

CREATE TABLE platform.PlatformInvoice
(
    Id               uniqueidentifier  NOT NULL,
    Number           int               NULL,
    OrganizationId   int               NOT NULL,
    ClientName       nvarchar(200)     NOT NULL,
    Status           nvarchar(30)      NOT NULL,
    CurrencyCode     nchar(3)          NOT NULL,
    PaymentDays      int               NOT NULL,
    Note             nvarchar(1000)    NULL,
    IssuedOn         date              NULL,
    DueOn            date              NULL,
    PaidOn           date              NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_PlatformInvoice PRIMARY KEY (Id),
    CONSTRAINT CK_PlatformInvoice_Status CHECK (Status IN (N'Draft', N'Sent', N'Paid', N'Void')),
    CONSTRAINT CK_PlatformInvoice_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_PlatformInvoice_Number
    ON platform.PlatformInvoice (Number)
    WHERE Number IS NOT NULL;
CREATE INDEX IX_PlatformInvoice_OrganizationId
    ON platform.PlatformInvoice (OrganizationId);

CREATE TABLE platform.PlatformInvoiceLine
(
    PlatformInvoiceId  uniqueidentifier  NOT NULL,
    Position           int               NOT NULL,
    Description        nvarchar(200)     NOT NULL,
    Quantity           decimal(18,4)     NOT NULL,
    UnitPrice          decimal(19,4)     NOT NULL,
    CONSTRAINT PK_PlatformInvoiceLine PRIMARY KEY (PlatformInvoiceId, Position),
    CONSTRAINT FK_PlatformInvoiceLine_PlatformInvoice FOREIGN KEY (PlatformInvoiceId)
        REFERENCES platform.PlatformInvoice (Id),
    CONSTRAINT CK_PlatformInvoiceLine_Amounts CHECK (Quantity > 0 AND UnitPrice > 0)
);

CREATE TABLE platform.NumberSequence
(
    Name        nvarchar(30)  NOT NULL,
    LastNumber  int           NOT NULL,
    CONSTRAINT PK_NumberSequence PRIMARY KEY (Name)
);

CREATE TABLE platform.TrailEntry
(
    Id              uniqueidentifier  NOT NULL,
    OccurredAt      datetime2(7)      NOT NULL,
    OrganizationId  int               NULL,
    UserId          uniqueidentifier  NULL,
    Action          nvarchar(30)      NOT NULL,
    RecordType      nvarchar(100)     NOT NULL,
    RecordId        nvarchar(100)     NOT NULL,
    RecordName      nvarchar(max)     NULL,
    Changes         nvarchar(max)     NOT NULL,
    CONSTRAINT PK_TrailEntry PRIMARY KEY (Id),
    CONSTRAINT CK_TrailEntry_Action CHECK (Action IN (N'Added', N'Changed', N'Voided', N'SignedIn', N'SignInFailed', N'SignedOut'))
);
CREATE INDEX IX_TrailEntry_OrganizationId_OccurredAt
    ON platform.TrailEntry (OrganizationId, OccurredAt);
CREATE INDEX IX_TrailEntry_RecordType_RecordId
    ON platform.TrailEntry (RecordType, RecordId);

CREATE TABLE platform.SavedAnswer
(
    UserId          uniqueidentifier  NOT NULL,
    IdempotencyKey  nvarchar(100)     NOT NULL,
    Fingerprint     char(64)          NOT NULL,
    Status          int               NOT NULL,
    Body            nvarchar(max)     NOT NULL,
    Location        nvarchar(2000)    NULL,
    SavedAt         datetime2(7)      NOT NULL,
    CONSTRAINT PK_SavedAnswer PRIMARY KEY (UserId, IdempotencyKey)
);

-- ----------------------------------------------------------------------------------------------------
-- auth
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE auth.UserAccount
(
    Id                  uniqueidentifier  NOT NULL,
    Email               nvarchar(254)     NOT NULL,
    MobileNumber        nvarchar(16)      NOT NULL,
    FirstName           nvarchar(100)     NOT NULL,
    MiddleName          nvarchar(100)     NULL,
    LastName            nvarchar(100)     NOT NULL,
    IsEmailConfirmed    bit               NOT NULL,
    IsMobileConfirmed   bit               NOT NULL,
    PasswordHash        nvarchar(200)     NOT NULL,
    MustChangePassword  bit               NOT NULL,
    PlatformRole        nvarchar(30)      NULL,
    FailedSignIns       int               NOT NULL,
    LockedUntil         datetime2(7)      NULL,
    Version             int               NOT NULL,
    CreatedAt           datetime2(7)      NOT NULL,
    CreatedByUserId     uniqueidentifier  NULL,
    UpdatedAt           datetime2(7)      NOT NULL,
    UpdatedByUserId     uniqueidentifier  NULL,
    CONSTRAINT PK_UserAccount PRIMARY KEY (Id),
    CONSTRAINT CK_UserAccount_PlatformRole CHECK (PlatformRole IN (N'SuperAdmin', N'TeamMember'))
);
CREATE UNIQUE INDEX UX_UserAccount_Email
    ON auth.UserAccount (Email);
CREATE UNIQUE INDEX UX_UserAccount_MobileNumber
    ON auth.UserAccount (MobileNumber);

CREATE TABLE auth.VoidedTeamPlace
(
    Id               uniqueidentifier  NOT NULL,
    UserId           uniqueidentifier  NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NOT NULL,
    VoidedAt         datetime2(7)      NOT NULL,
    VoidReason       nvarchar(300)     NOT NULL,
    CONSTRAINT PK_VoidedTeamPlace PRIMARY KEY (Id),
    CONSTRAINT FK_VoidedTeamPlace_UserAccount FOREIGN KEY (UserId)
        REFERENCES auth.UserAccount (Id)
);
CREATE INDEX IX_VoidedTeamPlace_UserId
    ON auth.VoidedTeamPlace (UserId);

CREATE TABLE auth.UserSession
(
    Id                        uniqueidentifier  NOT NULL,
    UserId                    uniqueidentifier  NOT NULL,
    OrganizationId            int               NULL,
    RefreshTokenHash          char(64)          NOT NULL,
    PreviousRefreshTokenHash  char(64)          NULL,
    RefreshedAt               datetime2(7)      NOT NULL,
    ExpiresAt                 datetime2(7)      NOT NULL,
    RevokedAt                 datetime2(7)      NULL,
    CreatedAt                 datetime2(7)      NOT NULL,
    CreatedByUserId           uniqueidentifier  NULL,
    UpdatedAt                 datetime2(7)      NOT NULL,
    UpdatedByUserId           uniqueidentifier  NULL,
    CONSTRAINT PK_UserSession PRIMARY KEY (Id)
);
CREATE INDEX IX_UserSession_UserId
    ON auth.UserSession (UserId);

CREATE TABLE auth.Role
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Name             nvarchar(50)      NOT NULL,
    IsAdministrator  bit               NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_Role PRIMARY KEY (OrganizationId, Id)
);
CREATE UNIQUE INDEX UX_Role_Name
    ON auth.Role (OrganizationId, Name);

CREATE TABLE auth.RolePermission
(
    OrganizationId  int               NOT NULL,
    RoleId          uniqueidentifier  NOT NULL,
    PermissionCode  nvarchar(50)      NOT NULL,
    CONSTRAINT PK_RolePermission PRIMARY KEY (OrganizationId, RoleId, PermissionCode),
    CONSTRAINT FK_RolePermission_Role FOREIGN KEY (OrganizationId, RoleId)
        REFERENCES auth.Role (OrganizationId, Id)
);

CREATE TABLE auth.Membership
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    UserId           uniqueidentifier  NOT NULL,
    IsActive         bit               NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_Membership PRIMARY KEY (OrganizationId, Id)
);
CREATE UNIQUE INDEX UX_Membership_UserId
    ON auth.Membership (OrganizationId, UserId);
CREATE INDEX IX_Membership_UserId
    ON auth.Membership (UserId);

CREATE TABLE auth.MembershipRole
(
    OrganizationId  int               NOT NULL,
    MembershipId    uniqueidentifier  NOT NULL,
    RoleId          uniqueidentifier  NOT NULL,
    CONSTRAINT PK_MembershipRole PRIMARY KEY (OrganizationId, MembershipId, RoleId),
    CONSTRAINT FK_MembershipRole_Membership FOREIGN KEY (OrganizationId, MembershipId)
        REFERENCES auth.Membership (OrganizationId, Id)
);

CREATE TABLE auth.Invitation
(
    Id               uniqueidentifier  NOT NULL,
    Kind             nvarchar(30)      NOT NULL,
    Channel          nvarchar(30)      NOT NULL,
    SentTo           nvarchar(254)     NOT NULL,
    OrganizationId   int               NULL,
    TokenHash        char(64)          NOT NULL,
    InvitedByUserId  uniqueidentifier  NOT NULL,
    SentAt           datetime2(7)      NOT NULL,
    ExpiresAt        datetime2(7)      NOT NULL,
    ClosedAt         datetime2(7)      NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_Invitation PRIMARY KEY (Id),
    CONSTRAINT CK_Invitation_Kind CHECK (Kind IN (N'Client', N'Staff', N'TeamMember')),
    CONSTRAINT CK_Invitation_Channel CHECK (Channel IN (N'Email', N'Sms')),
    CONSTRAINT CK_Invitation_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE INDEX IX_Invitation_OrganizationId_Kind
    ON auth.Invitation (OrganizationId, Kind);

CREATE TABLE auth.InvitationRole
(
    InvitationId    uniqueidentifier  NOT NULL,
    RoleId          uniqueidentifier  NOT NULL,
    OrganizationId  int               NOT NULL,
    CONSTRAINT PK_InvitationRole PRIMARY KEY (InvitationId, RoleId),
    CONSTRAINT FK_InvitationRole_Invitation FOREIGN KEY (InvitationId)
        REFERENCES auth.Invitation (Id)
);

-- ----------------------------------------------------------------------------------------------------
-- party
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE party.Party
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    PartyType        nvarchar(30)      NOT NULL,
    DisplayName      nvarchar(302)     NOT NULL,
    Email            nvarchar(254)     NULL,
    MobileNumber     nvarchar(16)      NULL,
    TaxNumber        nvarchar(50)      NULL,
    IdentityKey      char(64)          NULL,
    Status           nvarchar(30)      NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_Party PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Party_PartyType CHECK (PartyType IN (N'Individual', N'Company')),
    CONSTRAINT CK_Party_Status CHECK (Status IN (N'Active', N'Archived'))
);
CREATE INDEX IX_Party_DisplayName
    ON party.Party (OrganizationId, DisplayName);
CREATE INDEX IX_Party_IdentityKey
    ON party.Party (OrganizationId, IdentityKey);

CREATE TABLE party.PartyRole
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    PartyId          uniqueidentifier  NOT NULL,
    Role             nvarchar(30)      NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_PartyRole PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT FK_PartyRole_Party FOREIGN KEY (OrganizationId, PartyId)
        REFERENCES party.Party (OrganizationId, Id),
    CONSTRAINT CK_PartyRole_Role CHECK (Role IN (N'Tenant', N'Owner', N'Guarantor')),
    CONSTRAINT CK_PartyRole_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_PartyRole_PartyId_Role
    ON party.PartyRole (OrganizationId, PartyId, Role)
    WHERE VoidedAt IS NULL;
CREATE INDEX IX_PartyRole_PartyId
    ON party.PartyRole (OrganizationId, PartyId);

CREATE TABLE party.PartyIndividual
(
    OrganizationId    int               NOT NULL,
    PartyId           uniqueidentifier  NOT NULL,
    FirstName         nvarchar(100)     NOT NULL,
    MiddleName        nvarchar(100)     NULL,
    LastName          nvarchar(100)     NOT NULL,
    NationalityCode   nchar(2)          NULL,
    Gender            nvarchar(30)      NULL,
    DateOfBirth       date              NULL,
    IdDocumentType    nvarchar(30)      NULL,
    IdDocumentNumber  nvarchar(50)      NULL,
    CONSTRAINT PK_PartyIndividual PRIMARY KEY (OrganizationId, PartyId),
    CONSTRAINT FK_PartyIndividual_Party FOREIGN KEY (OrganizationId, PartyId)
        REFERENCES party.Party (OrganizationId, Id),
    CONSTRAINT CK_PartyIndividual_Gender CHECK (Gender IN (N'Male', N'Female', N'Other')),
    CONSTRAINT CK_PartyIndividual_IdDocumentType CHECK (IdDocumentType IN (N'NationalId', N'Passport', N'AlienId', N'MilitaryId', N'Other'))
);

CREATE TABLE party.PartyCompany
(
    OrganizationId      int               NOT NULL,
    PartyId             uniqueidentifier  NOT NULL,
    LegalName           nvarchar(200)     NOT NULL,
    RegistrationNumber  nvarchar(50)      NULL,
    RegisteredAddress   nvarchar(300)     NULL,
    NatureOfBusiness    nvarchar(200)     NULL,
    CONSTRAINT PK_PartyCompany PRIMARY KEY (OrganizationId, PartyId),
    CONSTRAINT FK_PartyCompany_Party FOREIGN KEY (OrganizationId, PartyId)
        REFERENCES party.Party (OrganizationId, Id)
);

CREATE TABLE party.CompanyRepresentative
(
    OrganizationId     int               NOT NULL,
    Id                 uniqueidentifier  NOT NULL,
    CompanyPartyId     uniqueidentifier  NOT NULL,
    PersonPartyId      uniqueidentifier  NOT NULL,
    JobTitle           nvarchar(100)     NULL,
    CanSign            bit               NOT NULL,
    CanReceiveNotices  bit               NOT NULL,
    AuthorizedFrom     date              NOT NULL,
    AuthorizedTo       date              NULL,
    CreatedAt          datetime2(7)      NOT NULL,
    CreatedByUserId    uniqueidentifier  NULL,
    UpdatedAt          datetime2(7)      NOT NULL,
    UpdatedByUserId    uniqueidentifier  NULL,
    CONSTRAINT PK_CompanyRepresentative PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT FK_CompanyRepresentative_PartyCompany FOREIGN KEY (OrganizationId, CompanyPartyId)
        REFERENCES party.PartyCompany (OrganizationId, PartyId),
    CONSTRAINT CK_CompanyRepresentative_Dates CHECK (AuthorizedTo >= AuthorizedFrom)
);
CREATE INDEX IX_CompanyRepresentative_CompanyPartyId
    ON party.CompanyRepresentative (OrganizationId, CompanyPartyId);
CREATE INDEX IX_CompanyRepresentative_PersonPartyId
    ON party.CompanyRepresentative (OrganizationId, PersonPartyId);

-- ----------------------------------------------------------------------------------------------------
-- property
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE property.Property
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Code             nvarchar(20)      NOT NULL,
    Name             nvarchar(200)     NOT NULL,
    PropertyType     nvarchar(30)      NOT NULL,
    OwnerPartyId     uniqueidentifier  NULL,
    AddressLine      nvarchar(300)     NOT NULL,
    City             nvarchar(100)     NOT NULL,
    CountryCode      nchar(2)          NOT NULL,
    Status           nvarchar(30)      NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_Property PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Property_PropertyType CHECK (PropertyType IN (N'Residential', N'Commercial', N'MixedUse')),
    CONSTRAINT CK_Property_Status CHECK (Status IN (N'Active', N'Archived'))
);
CREATE UNIQUE INDEX UX_Property_Code
    ON property.Property (OrganizationId, Code);
CREATE INDEX IX_Property_OwnerPartyId
    ON property.Property (OrganizationId, OwnerPartyId);

CREATE TABLE property.UnitKind
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Code             nvarchar(50)      NOT NULL,
    Name             nvarchar(100)     NOT NULL,
    UsageClass       nvarchar(30)      NOT NULL,
    IsSystem         bit               NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_UnitKind PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_UnitKind_UsageClass CHECK (UsageClass IN (N'Residential', N'Commercial'))
);
CREATE UNIQUE INDEX UX_UnitKind_Code
    ON property.UnitKind (OrganizationId, Code);

CREATE TABLE property.UnitCategory
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    PropertyId       uniqueidentifier  NOT NULL,
    UnitKindId       uniqueidentifier  NOT NULL,
    Name             nvarchar(100)     NOT NULL,
    LettingMode      nvarchar(30)      NOT NULL,
    IsActive         bit               NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_UnitCategory PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_UnitCategory_LettingMode CHECK (LettingMode IN (N'WholeUnit', N'BySpace'))
);
CREATE UNIQUE INDEX UX_UnitCategory_PropertyId_Name
    ON property.UnitCategory (OrganizationId, PropertyId, Name);

CREATE TABLE property.Unit
(
    OrganizationId     int               NOT NULL,
    Id                 uniqueidentifier  NOT NULL,
    PropertyId         uniqueidentifier  NOT NULL,
    UnitCategoryId     uniqueidentifier  NOT NULL,
    UnitNumber         nvarchar(100)     NOT NULL,
    Block              nvarchar(50)      NULL,
    Floor              nvarchar(20)      NULL,
    AreaSqm            decimal(18,4)     NULL,
    MaxOccupants       int               NULL,
    LettingMode        nvarchar(30)      NOT NULL,
    OperationalStatus  nvarchar(30)      NOT NULL,
    Version            int               NOT NULL,
    CreatedAt          datetime2(7)      NOT NULL,
    CreatedByUserId    uniqueidentifier  NULL,
    UpdatedAt          datetime2(7)      NOT NULL,
    UpdatedByUserId    uniqueidentifier  NULL,
    CONSTRAINT PK_Unit PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Unit_LettingMode CHECK (LettingMode IN (N'WholeUnit', N'BySpace')),
    CONSTRAINT CK_Unit_OperationalStatus CHECK (OperationalStatus IN (N'Available', N'OutOfService', N'Retired'))
);
CREATE UNIQUE INDEX UX_Unit_PropertyId_UnitNumber
    ON property.Unit (OrganizationId, PropertyId, UnitNumber);
CREATE INDEX IX_Unit_UnitCategoryId
    ON property.Unit (OrganizationId, UnitCategoryId);

CREATE TABLE property.UnitSpace
(
    OrganizationId     int               NOT NULL,
    Id                 uniqueidentifier  NOT NULL,
    UnitId             uniqueidentifier  NOT NULL,
    Label              nvarchar(50)      NOT NULL,
    OperationalStatus  nvarchar(30)      NOT NULL,
    CreatedAt          datetime2(7)      NOT NULL,
    CreatedByUserId    uniqueidentifier  NULL,
    UpdatedAt          datetime2(7)      NOT NULL,
    UpdatedByUserId    uniqueidentifier  NULL,
    CONSTRAINT PK_UnitSpace PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT FK_UnitSpace_Unit FOREIGN KEY (OrganizationId, UnitId)
        REFERENCES property.Unit (OrganizationId, Id),
    CONSTRAINT CK_UnitSpace_OperationalStatus CHECK (OperationalStatus IN (N'Available', N'OutOfService', N'Retired'))
);
CREATE UNIQUE INDEX UX_UnitSpace_UnitId_Label
    ON property.UnitSpace (OrganizationId, UnitId, Label);

CREATE TABLE property.AttributeDefinition
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Code             nvarchar(50)      NOT NULL,
    Name             nvarchar(100)     NOT NULL,
    DataType         nvarchar(30)      NOT NULL,
    UnitOfMeasure    nvarchar(20)      NULL,
    UsageClass       nvarchar(30)      NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_AttributeDefinition PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_AttributeDefinition_DataType CHECK (DataType IN (N'Text', N'Number', N'Date', N'YesNo')),
    CONSTRAINT CK_AttributeDefinition_UsageClass CHECK (UsageClass IN (N'Residential', N'Commercial'))
);
CREATE UNIQUE INDEX UX_AttributeDefinition_Code
    ON property.AttributeDefinition (OrganizationId, Code);

CREATE TABLE property.UnitCategoryAttribute
(
    OrganizationId         int               NOT NULL,
    UnitCategoryId         uniqueidentifier  NOT NULL,
    AttributeDefinitionId  uniqueidentifier  NOT NULL,
    ValueText              nvarchar(500)     NULL,
    ValueNumber            decimal(18,4)     NULL,
    ValueDate              date              NULL,
    ValueYesNo             bit               NULL,
    CONSTRAINT PK_UnitCategoryAttribute PRIMARY KEY (OrganizationId, UnitCategoryId, AttributeDefinitionId),
    CONSTRAINT FK_UnitCategoryAttribute_UnitCategory FOREIGN KEY (OrganizationId, UnitCategoryId)
        REFERENCES property.UnitCategory (OrganizationId, Id)
);

CREATE TABLE property.UnitAttribute
(
    OrganizationId         int               NOT NULL,
    UnitId                 uniqueidentifier  NOT NULL,
    AttributeDefinitionId  uniqueidentifier  NOT NULL,
    ValueText              nvarchar(500)     NULL,
    ValueNumber            decimal(18,4)     NULL,
    ValueDate              date              NULL,
    ValueYesNo             bit               NULL,
    CONSTRAINT PK_UnitAttribute PRIMARY KEY (OrganizationId, UnitId, AttributeDefinitionId),
    CONSTRAINT FK_UnitAttribute_Unit FOREIGN KEY (OrganizationId, UnitId)
        REFERENCES property.Unit (OrganizationId, Id)
);

-- ----------------------------------------------------------------------------------------------------
-- billing
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE billing.ChargeType
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Code             nvarchar(50)      NOT NULL,
    Name             nvarchar(100)     NOT NULL,
    Category         nvarchar(30)      NOT NULL,
    BillingTiming    nvarchar(30)      NOT NULL,
    Calculation      nvarchar(30)      NOT NULL,
    UnitOfMeasure    nvarchar(20)      NULL,
    IsActive         bit               NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    CONSTRAINT PK_ChargeType PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_ChargeType_Category CHECK (Category IN (N'BaseRent', N'SecurityDeposit', N'ServiceCharge', N'Utility', N'Parking', N'Maintenance', N'Other')),
    CONSTRAINT CK_ChargeType_BillingTiming CHECK (BillingTiming IN (N'Advance', N'Arrears')),
    CONSTRAINT CK_ChargeType_Calculation CHECK (Calculation IN (N'Fixed', N'PerArea', N'Usage'))
);
CREATE UNIQUE INDEX UX_ChargeType_Code
    ON billing.ChargeType (OrganizationId, Code);

CREATE TABLE billing.ListPrice
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    UnitCategoryId   uniqueidentifier  NULL,
    UnitId           uniqueidentifier  NULL,
    ChargeTypeId     uniqueidentifier  NOT NULL,
    LettingMode      nvarchar(30)      NOT NULL,
    Amount           decimal(19,4)     NOT NULL,
    CurrencyCode     nchar(3)          NOT NULL,
    IntervalCount    int               NULL,
    IntervalUnit     nvarchar(30)      NULL,
    EffectiveFrom    date              NOT NULL,
    EffectiveTo      date              NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_ListPrice PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_ListPrice_LettingMode CHECK (LettingMode IN (N'WholeUnit', N'BySpace')),
    CONSTRAINT CK_ListPrice_IntervalUnit CHECK (IntervalUnit IN (N'Week', N'Month', N'Year')),
    CONSTRAINT CK_ListPrice_OneOwner CHECK (
        (UnitCategoryId IS NULL AND UnitId IS NOT NULL)
        OR (UnitCategoryId IS NOT NULL AND UnitId IS NULL)),
    CONSTRAINT CK_ListPrice_Amount CHECK (Amount >= 0),
    CONSTRAINT CK_ListPrice_Interval CHECK (
        (IntervalCount IS NULL AND IntervalUnit IS NULL)
        OR (IntervalCount IS NOT NULL AND IntervalUnit IS NOT NULL)),
    CONSTRAINT CK_ListPrice_Dates CHECK (EffectiveTo >= EffectiveFrom),
    CONSTRAINT CK_ListPrice_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_ListPrice_UnitCategoryId_ChargeTypeId_LettingMode_EffectiveFrom
    ON billing.ListPrice (OrganizationId, UnitCategoryId, ChargeTypeId, LettingMode, EffectiveFrom)
    WHERE UnitCategoryId IS NOT NULL AND VoidedAt IS NULL;
CREATE UNIQUE INDEX UX_ListPrice_UnitId_ChargeTypeId_LettingMode_EffectiveFrom
    ON billing.ListPrice (OrganizationId, UnitId, ChargeTypeId, LettingMode, EffectiveFrom)
    WHERE UnitId IS NOT NULL AND VoidedAt IS NULL;
CREATE INDEX IX_ListPrice_UnitCategoryId
    ON billing.ListPrice (OrganizationId, UnitCategoryId);
CREATE INDEX IX_ListPrice_UnitId
    ON billing.ListPrice (OrganizationId, UnitId);
CREATE INDEX IX_ListPrice_ChargeTypeId
    ON billing.ListPrice (OrganizationId, ChargeTypeId);

CREATE TABLE billing.PaymentMethod
(
    OrganizationId     int               NOT NULL,
    Id                 uniqueidentifier  NOT NULL,
    Code               nvarchar(50)      NOT NULL,
    Name               nvarchar(100)     NOT NULL,
    Kind               nvarchar(30)      NOT NULL,
    Instructions       nvarchar(500)     NULL,
    RequiresReference  bit               NOT NULL,
    IsActive           bit               NOT NULL,
    Version            int               NOT NULL,
    CreatedAt          datetime2(7)      NOT NULL,
    CreatedByUserId    uniqueidentifier  NULL,
    UpdatedAt          datetime2(7)      NOT NULL,
    UpdatedByUserId    uniqueidentifier  NULL,
    CONSTRAINT PK_PaymentMethod PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_PaymentMethod_Kind CHECK (Kind IN (N'Cash', N'BankTransfer', N'MobileMoney', N'Card', N'Cheque', N'Other'))
);
CREATE UNIQUE INDEX UX_PaymentMethod_Code
    ON billing.PaymentMethod (OrganizationId, Code);

CREATE TABLE billing.Invoice
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Number           int               NOT NULL,
    LeaseId          uniqueidentifier  NOT NULL,
    LeaseReference   nvarchar(20)      NOT NULL,
    PropertyId       uniqueidentifier  NOT NULL,
    Rooms            nvarchar(max)     NOT NULL,
    [Month]          date              NOT NULL,
    IssuedOn         date              NOT NULL,
    DueOn            date              NOT NULL,
    CurrencyCode     nchar(3)          NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_Invoice PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Invoice_Month CHECK (DAY([Month]) = 1),
    CONSTRAINT CK_Invoice_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_Invoice_Number
    ON billing.Invoice (OrganizationId, Number);
CREATE UNIQUE INDEX UX_Invoice_LeaseId_Month
    ON billing.Invoice (OrganizationId, LeaseId, [Month])
    WHERE VoidedAt IS NULL;
CREATE INDEX IX_Invoice_PropertyId_Month
    ON billing.Invoice (OrganizationId, PropertyId, [Month]);
CREATE INDEX IX_Invoice_LeaseId
    ON billing.Invoice (OrganizationId, LeaseId);

CREATE TABLE billing.InvoiceTenant
(
    OrganizationId  int               NOT NULL,
    InvoiceId       uniqueidentifier  NOT NULL,
    PartyId         uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    Name            nvarchar(302)     NOT NULL,
    CONSTRAINT PK_InvoiceTenant PRIMARY KEY (OrganizationId, InvoiceId, PartyId),
    CONSTRAINT FK_InvoiceTenant_Invoice FOREIGN KEY (OrganizationId, InvoiceId)
        REFERENCES billing.Invoice (OrganizationId, Id)
);
CREATE INDEX IX_InvoiceTenant_PartyId
    ON billing.InvoiceTenant (OrganizationId, PartyId);

CREATE TABLE billing.InvoiceLine
(
    OrganizationId  int               NOT NULL,
    InvoiceId       uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    ChargeTypeId    uniqueidentifier  NOT NULL,
    Name            nvarchar(100)     NOT NULL,
    FromDate        date              NOT NULL,
    ToDate          date              NOT NULL,
    Amount          decimal(19,4)     NOT NULL,
    UtilityBillId   uniqueidentifier  NULL,
    Room            nvarchar(100)     NULL,
    Used            decimal(18,4)     NULL,
    UnitOfMeasure   nvarchar(20)      NULL,
    PricePerUnit    decimal(19,4)     NULL,
    CONSTRAINT PK_InvoiceLine PRIMARY KEY (OrganizationId, InvoiceId, Position),
    CONSTRAINT FK_InvoiceLine_Invoice FOREIGN KEY (OrganizationId, InvoiceId)
        REFERENCES billing.Invoice (OrganizationId, Id)
);
CREATE INDEX IX_InvoiceLine_UtilityBillId
    ON billing.InvoiceLine (OrganizationId, UtilityBillId);

CREATE TABLE billing.Payment
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Number           int               NOT NULL,
    LeaseId          uniqueidentifier  NOT NULL,
    LeaseReference   nvarchar(20)      NOT NULL,
    PropertyId       uniqueidentifier  NOT NULL,
    Rooms            nvarchar(max)     NOT NULL,
    PaymentMethodId  uniqueidentifier  NOT NULL,
    MethodName       nvarchar(100)     NOT NULL,
    TransactionCode  nvarchar(100)     NULL,
    Amount           decimal(19,4)     NOT NULL,
    CurrencyCode     nchar(3)          NOT NULL,
    PaidOn           date              NOT NULL,
    Note             nvarchar(500)     NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_Payment PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Payment_Amount CHECK (Amount > 0),
    CONSTRAINT CK_Payment_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_Payment_Number
    ON billing.Payment (OrganizationId, Number);
CREATE UNIQUE INDEX UX_Payment_PaymentMethodId_TransactionCode
    ON billing.Payment (OrganizationId, PaymentMethodId, TransactionCode)
    WHERE TransactionCode IS NOT NULL AND VoidedAt IS NULL;
CREATE INDEX IX_Payment_PaidOn
    ON billing.Payment (OrganizationId, PaidOn);
CREATE INDEX IX_Payment_PropertyId_PaidOn
    ON billing.Payment (OrganizationId, PropertyId, PaidOn);
CREATE INDEX IX_Payment_LeaseId
    ON billing.Payment (OrganizationId, LeaseId);
CREATE INDEX IX_Payment_TransactionCode
    ON billing.Payment (OrganizationId, TransactionCode);

CREATE TABLE billing.PaymentTenant
(
    OrganizationId  int               NOT NULL,
    PaymentId       uniqueidentifier  NOT NULL,
    PartyId         uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    Name            nvarchar(302)     NOT NULL,
    CONSTRAINT PK_PaymentTenant PRIMARY KEY (OrganizationId, PaymentId, PartyId),
    CONSTRAINT FK_PaymentTenant_Payment FOREIGN KEY (OrganizationId, PaymentId)
        REFERENCES billing.Payment (OrganizationId, Id)
);
CREATE INDEX IX_PaymentTenant_PartyId
    ON billing.PaymentTenant (OrganizationId, PartyId);

CREATE TABLE billing.WriteOff
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Number           int               NOT NULL,
    LeaseId          uniqueidentifier  NOT NULL,
    LeaseReference   nvarchar(20)      NOT NULL,
    PropertyId       uniqueidentifier  NOT NULL,
    Rooms            nvarchar(max)     NOT NULL,
    CurrencyCode     nchar(3)          NOT NULL,
    WrittenOffOn     date              NOT NULL,
    Reason           nvarchar(300)     NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_WriteOff PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_WriteOff_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_WriteOff_Number
    ON billing.WriteOff (OrganizationId, Number);
CREATE INDEX IX_WriteOff_WrittenOffOn
    ON billing.WriteOff (OrganizationId, WrittenOffOn);
CREATE INDEX IX_WriteOff_LeaseId
    ON billing.WriteOff (OrganizationId, LeaseId);

CREATE TABLE billing.WriteOffTenant
(
    OrganizationId  int               NOT NULL,
    WriteOffId      uniqueidentifier  NOT NULL,
    PartyId         uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    Name            nvarchar(302)     NOT NULL,
    CONSTRAINT PK_WriteOffTenant PRIMARY KEY (OrganizationId, WriteOffId, PartyId),
    CONSTRAINT FK_WriteOffTenant_WriteOff FOREIGN KEY (OrganizationId, WriteOffId)
        REFERENCES billing.WriteOff (OrganizationId, Id)
);
CREATE INDEX IX_WriteOffTenant_PartyId
    ON billing.WriteOffTenant (OrganizationId, PartyId);

CREATE TABLE billing.WriteOffLine
(
    OrganizationId    int               NOT NULL,
    WriteOffId        uniqueidentifier  NOT NULL,
    InvoiceId         uniqueidentifier  NOT NULL,
    Position          int               NOT NULL,
    InvoiceReference  nvarchar(20)      NOT NULL,
    [Month]           date              NOT NULL,
    Amount            decimal(19,4)     NOT NULL,
    CONSTRAINT PK_WriteOffLine PRIMARY KEY (OrganizationId, WriteOffId, InvoiceId),
    CONSTRAINT FK_WriteOffLine_WriteOff FOREIGN KEY (OrganizationId, WriteOffId)
        REFERENCES billing.WriteOff (OrganizationId, Id),
    CONSTRAINT CK_WriteOffLine_Month CHECK (DAY([Month]) = 1),
    CONSTRAINT CK_WriteOffLine_Amount CHECK (Amount > 0)
);
CREATE INDEX IX_WriteOffLine_InvoiceId
    ON billing.WriteOffLine (OrganizationId, InvoiceId);

CREATE TABLE billing.NumberSequence
(
    OrganizationId  int           NOT NULL,
    Name            nvarchar(30)  NOT NULL,
    LastNumber      int           NOT NULL,
    CONSTRAINT PK_NumberSequence PRIMARY KEY (OrganizationId, Name)
);

-- ----------------------------------------------------------------------------------------------------
-- leasing
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE leasing.Lease
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Number           int               NULL,
    PropertyId       uniqueidentifier  NOT NULL,
    StartsOn         date              NOT NULL,
    CurrencyCode     nchar(3)          NOT NULL,
    SignedOn         date              NULL,
    LastDay          date              NULL,
    EndReason        nvarchar(300)     NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_Lease PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Lease_Dates CHECK (LastDay >= StartsOn),
    CONSTRAINT CK_Lease_Numbered CHECK (
        (Number IS NULL AND SignedOn IS NULL)
        OR (Number IS NOT NULL AND SignedOn IS NOT NULL)),
    CONSTRAINT CK_Lease_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_Lease_Number
    ON leasing.Lease (OrganizationId, Number)
    WHERE Number IS NOT NULL;
CREATE INDEX IX_Lease_PropertyId_StartsOn
    ON leasing.Lease (OrganizationId, PropertyId, StartsOn);
CREATE INDEX IX_Lease_SignedOn
    ON leasing.Lease (OrganizationId, SignedOn);

CREATE TABLE leasing.LeasedUnit
(
    OrganizationId  int               NOT NULL,
    LeaseId         uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    UnitId          uniqueidentifier  NOT NULL,
    UnitSpaceId     uniqueidentifier  NULL,
    Name            nvarchar(160)     NOT NULL,
    CONSTRAINT PK_LeasedUnit PRIMARY KEY (OrganizationId, LeaseId, Position),
    CONSTRAINT FK_LeasedUnit_Lease FOREIGN KEY (OrganizationId, LeaseId)
        REFERENCES leasing.Lease (OrganizationId, Id)
);
CREATE UNIQUE INDEX UX_LeasedUnit_LeaseId_UnitId_UnitSpaceId
    ON leasing.LeasedUnit (OrganizationId, LeaseId, UnitId, UnitSpaceId);
CREATE INDEX IX_LeasedUnit_UnitId
    ON leasing.LeasedUnit (OrganizationId, UnitId);

CREATE TABLE leasing.LeaseTerms
(
    OrganizationId          int               NOT NULL,
    LeaseId                 uniqueidentifier  NOT NULL,
    TermsVersion            int               NOT NULL,
    EffectiveFrom           date              NOT NULL,
    SignedOn                date              NULL,
    Reason                  nvarchar(300)     NULL,
    EndsOn                  date              NULL,
    DueDay                  int               NOT NULL,
    ChargePartMonthsInFull  bit               NOT NULL,
    PenaltyKind             nvarchar(30)      NULL,
    PenaltyValue            decimal(19,4)     NULL,
    PenaltyGraceDays        int               NULL,
    IncreaseKind            nvarchar(30)      NULL,
    IncreaseValue           decimal(19,4)     NULL,
    IncreaseNextOn          date              NULL,
    IncreaseEveryMonths     int               NULL,
    Notes                   nvarchar(2000)    NULL,
    VoidedByUserId          uniqueidentifier  NULL,
    VoidedAt                datetime2(7)      NULL,
    VoidReason              nvarchar(300)     NULL,
    CONSTRAINT PK_LeaseTerms PRIMARY KEY (OrganizationId, LeaseId, TermsVersion),
    CONSTRAINT FK_LeaseTerms_Lease FOREIGN KEY (OrganizationId, LeaseId)
        REFERENCES leasing.Lease (OrganizationId, Id),
    CONSTRAINT CK_LeaseTerms_PenaltyKind CHECK (PenaltyKind IN (N'Percentage', N'Amount')),
    CONSTRAINT CK_LeaseTerms_IncreaseKind CHECK (IncreaseKind IN (N'Percentage', N'Amount')),
    CONSTRAINT CK_LeaseTerms_DueDay CHECK (DueDay BETWEEN 1 AND 28),
    CONSTRAINT CK_LeaseTerms_Penalty CHECK (
        (PenaltyKind IS NULL AND PenaltyValue IS NULL AND PenaltyGraceDays IS NULL)
        OR (PenaltyKind IS NOT NULL AND PenaltyValue IS NOT NULL AND PenaltyGraceDays IS NOT NULL)),
    CONSTRAINT CK_LeaseTerms_Increase CHECK (
        (IncreaseKind IS NULL AND IncreaseValue IS NULL AND IncreaseNextOn IS NULL AND IncreaseEveryMonths IS NULL)
        OR (IncreaseKind IS NOT NULL AND IncreaseValue IS NOT NULL AND IncreaseNextOn IS NOT NULL)),
    CONSTRAINT CK_LeaseTerms_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_LeaseTerms_LeaseId_EffectiveFrom
    ON leasing.LeaseTerms (OrganizationId, LeaseId, EffectiveFrom)
    WHERE VoidedAt IS NULL;

CREATE TABLE leasing.LeaseTenant
(
    OrganizationId  int               NOT NULL,
    LeaseId         uniqueidentifier  NOT NULL,
    TermsVersion    int               NOT NULL,
    PartyId         uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    Name            nvarchar(302)     NOT NULL,
    CONSTRAINT PK_LeaseTenant PRIMARY KEY (OrganizationId, LeaseId, TermsVersion, PartyId),
    CONSTRAINT FK_LeaseTenant_LeaseTerms FOREIGN KEY (OrganizationId, LeaseId, TermsVersion)
        REFERENCES leasing.LeaseTerms (OrganizationId, LeaseId, TermsVersion)
);
CREATE UNIQUE INDEX UX_LeaseTenant_LeaseId_TermsVersion_Position
    ON leasing.LeaseTenant (OrganizationId, LeaseId, TermsVersion, Position);
CREATE INDEX IX_LeaseTenant_PartyId
    ON leasing.LeaseTenant (OrganizationId, PartyId);

CREATE TABLE leasing.LeaseCharge
(
    OrganizationId  int               NOT NULL,
    LeaseId         uniqueidentifier  NOT NULL,
    TermsVersion    int               NOT NULL,
    ChargeTypeId    uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    Name            nvarchar(100)     NOT NULL,
    Category        nvarchar(30)      NOT NULL,
    BillingTiming   nvarchar(30)      NOT NULL,
    Amount          decimal(19,4)     NOT NULL,
    EveryMonths     int               NULL,
    UnitOfMeasure   nvarchar(20)      NULL,
    CONSTRAINT PK_LeaseCharge PRIMARY KEY (OrganizationId, LeaseId, TermsVersion, ChargeTypeId),
    CONSTRAINT FK_LeaseCharge_LeaseTerms FOREIGN KEY (OrganizationId, LeaseId, TermsVersion)
        REFERENCES leasing.LeaseTerms (OrganizationId, LeaseId, TermsVersion),
    CONSTRAINT CK_LeaseCharge_Category CHECK (Category IN (N'BaseRent', N'SecurityDeposit', N'ServiceCharge', N'Utility', N'Parking', N'Maintenance', N'Other')),
    CONSTRAINT CK_LeaseCharge_BillingTiming CHECK (BillingTiming IN (N'Advance', N'Arrears'))
);

CREATE TABLE leasing.UtilityBill
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    PropertyId       uniqueidentifier  NOT NULL,
    UnitId           uniqueidentifier  NOT NULL,
    UnitNumber       nvarchar(100)     NOT NULL,
    LeaseId          uniqueidentifier  NULL,
    ChargeTypeId     uniqueidentifier  NOT NULL,
    ChargeName       nvarchar(100)     NOT NULL,
    [Month]          date              NOT NULL,
    PreviousReading  decimal(18,4)     NULL,
    Reading          decimal(18,4)     NULL,
    UnitOfMeasure    nvarchar(20)      NULL,
    Price            decimal(19,4)     NOT NULL,
    CurrencyCode     nchar(3)          NOT NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_UtilityBill PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_UtilityBill_Month CHECK (DAY([Month]) = 1),
    CONSTRAINT CK_UtilityBill_Readings CHECK (
        (PreviousReading IS NULL AND Reading IS NULL)
        OR (PreviousReading IS NOT NULL AND Reading IS NOT NULL AND Reading >= PreviousReading)),
    CONSTRAINT CK_UtilityBill_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_UtilityBill_LeaseId_UnitId_ChargeTypeId_Month
    ON leasing.UtilityBill (OrganizationId, LeaseId, UnitId, ChargeTypeId, [Month])
    WHERE Reading IS NULL AND VoidedAt IS NULL;
CREATE INDEX IX_UtilityBill_UnitId_ChargeTypeId_Month
    ON leasing.UtilityBill (OrganizationId, UnitId, ChargeTypeId, [Month]);
CREATE INDEX IX_UtilityBill_LeaseId
    ON leasing.UtilityBill (OrganizationId, LeaseId);

-- ----------------------------------------------------------------------------------------------------
-- messaging
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE messaging.MessageTemplate
(
    OrganizationId   int               NOT NULL,
    Id               uniqueidentifier  NOT NULL,
    Name             nvarchar(100)     NOT NULL,
    Kind             nvarchar(30)      NOT NULL,
    Subject          nvarchar(150)     NULL,
    EmailText        nvarchar(max)     NULL,
    SmsText          nvarchar(1000)    NULL,
    Version          int               NOT NULL,
    CreatedAt        datetime2(7)      NOT NULL,
    CreatedByUserId  uniqueidentifier  NULL,
    UpdatedAt        datetime2(7)      NOT NULL,
    UpdatedByUserId  uniqueidentifier  NULL,
    VoidedByUserId   uniqueidentifier  NULL,
    VoidedAt         datetime2(7)      NULL,
    VoidReason       nvarchar(300)     NULL,
    CONSTRAINT PK_MessageTemplate PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_MessageTemplate_Kind CHECK (Kind IN (N'Welcome', N'GeneralNotice', N'PaymentMethodChange')),
    CONSTRAINT CK_MessageTemplate_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE UNIQUE INDEX UX_MessageTemplate_Name
    ON messaging.MessageTemplate (OrganizationId, Name)
    WHERE VoidedAt IS NULL;

CREATE TABLE messaging.Notification
(
    OrganizationId    int               NOT NULL,
    Id                uniqueidentifier  NOT NULL,
    TemplateId        uniqueidentifier  NOT NULL,
    TemplateName      nvarchar(100)     NOT NULL,
    Kind              nvarchar(30)      NOT NULL,
    Audience          nvarchar(30)      NOT NULL,
    ApprovedByUserId  uniqueidentifier  NULL,
    ApprovedAt        datetime2(7)      NULL,
    Version           int               NOT NULL,
    CreatedAt         datetime2(7)      NOT NULL,
    CreatedByUserId   uniqueidentifier  NOT NULL,
    UpdatedAt         datetime2(7)      NOT NULL,
    UpdatedByUserId   uniqueidentifier  NULL,
    VoidedByUserId    uniqueidentifier  NULL,
    VoidedAt          datetime2(7)      NULL,
    VoidReason        nvarchar(300)     NULL,
    CONSTRAINT PK_Notification PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Notification_Kind CHECK (Kind IN (N'Welcome', N'GeneralNotice', N'PaymentMethodChange')),
    CONSTRAINT CK_Notification_Audience CHECK (Audience IN (N'Party', N'Property', N'AllTenants')),
    CONSTRAINT CK_Notification_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE INDEX IX_Notification_CreatedAt
    ON messaging.Notification (OrganizationId, CreatedAt);

CREATE TABLE messaging.NotificationDelivery
(
    OrganizationId  int               NOT NULL,
    NotificationId  uniqueidentifier  NOT NULL,
    Position        int               NOT NULL,
    PartyId         uniqueidentifier  NOT NULL,
    Name            nvarchar(302)     NOT NULL,
    Channel         nvarchar(30)      NOT NULL,
    SentTo          nvarchar(254)     NOT NULL,
    Subject         nvarchar(max)     NULL,
    Body            nvarchar(max)     NOT NULL,
    Status          nvarchar(30)      NOT NULL,
    CONSTRAINT PK_NotificationDelivery PRIMARY KEY (OrganizationId, NotificationId, Position),
    CONSTRAINT FK_NotificationDelivery_Notification FOREIGN KEY (OrganizationId, NotificationId)
        REFERENCES messaging.Notification (OrganizationId, Id),
    CONSTRAINT CK_NotificationDelivery_Channel CHECK (Channel IN (N'Email', N'Sms')),
    CONSTRAINT CK_NotificationDelivery_Status CHECK (Status IN (N'Waiting', N'Recorded', N'Failed'))
);
CREATE INDEX IX_NotificationDelivery_PartyId
    ON messaging.NotificationDelivery (OrganizationId, PartyId);

-- ----------------------------------------------------------------------------------------------------
-- files
-- ----------------------------------------------------------------------------------------------------

CREATE TABLE files.Document
(
    OrganizationId    int               NOT NULL,
    Id                uniqueidentifier  NOT NULL,
    OwnerType         nvarchar(30)      NOT NULL,
    OwnerId           uniqueidentifier  NOT NULL,
    FileName          nvarchar(200)     NOT NULL,
    ContentType       nvarchar(100)     NOT NULL,
    SizeBytes         bigint            NOT NULL,
    Description       nvarchar(200)     NULL,
    UploadedByUserId  uniqueidentifier  NOT NULL,
    UploadedAt        datetime2(7)      NOT NULL,
    Version           int               NOT NULL,
    CreatedAt         datetime2(7)      NOT NULL,
    CreatedByUserId   uniqueidentifier  NULL,
    UpdatedAt         datetime2(7)      NOT NULL,
    UpdatedByUserId   uniqueidentifier  NULL,
    VoidedByUserId    uniqueidentifier  NULL,
    VoidedAt          datetime2(7)      NULL,
    VoidReason        nvarchar(300)     NULL,
    CONSTRAINT PK_Document PRIMARY KEY (OrganizationId, Id),
    CONSTRAINT CK_Document_OwnerType CHECK (OwnerType IN (N'Party', N'User', N'Property', N'Unit', N'Lease', N'Payment')),
    CONSTRAINT CK_Document_Voided CHECK (
        (VoidedByUserId IS NULL AND VoidedAt IS NULL AND VoidReason IS NULL)
        OR (VoidedByUserId IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL))
);
CREATE INDEX IX_Document_OwnerType_OwnerId
    ON files.Document (OrganizationId, OwnerType, OwnerId);

COMMIT TRANSACTION;
GO
