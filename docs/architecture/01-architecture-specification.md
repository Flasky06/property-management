# 1. Architecture specification

Status: **draft for review**. Date: 2026-12-29.

| Document | Covers |
|---|---|
| 1. Architecture specification (this file) | Stack, layers, organization isolation, security, build order |
| [2. Database design](02-database-erd.md) | Tables, column types, keys, database guards, section 26 coverage. **Written, for review** |
| 3. Remaining financial rules | How deposits, late penalties, refunds and journals are calculated. **Not written yet.** Invoices, payments and arrears are in section 4 here |

This design is based on section 26 of the requirements and the decisions agreed on 2026-12-29. Sections 1–25 have not been seen. Section 11 lists the points they could change.

## 1. Words with one meaning

"Tenant" normally means two things in a system like this. Here each idea has its own name, in the code and in the database.

| Term | Meaning |
|---|---|
| **Organization** | A client of the platform: a landlord, agency or property manager. This is the SaaS "tenant". Data never crosses between organizations. |
| **Party** | Any person or company an organization deals with: renter, guarantor, property owner, company representative. |
| **Tenant** | A party who rents. Screens say "Tenant"; the database stores a `Party` with the role `Tenant`. |
| **Lease** | One continuing agreement, from first signing until the renter leaves. |
| **Lease terms** | One signed version of that agreement. Never edited after signing. |
| **Rent schedule** | What the contract says will fall due. It is a calculation, not money owed. |
| **Invoice** | Money actually owed. Never edited after posting. |

## 2. Technology

| Area | Choice | Reason |
|---|---|---|
| API | .NET 10, ASP.NET Core Web API, C# | Agreed. Long-term support release. |
| Database | SQL Server, one database | Agreed. A lease change and its financial effect can share one transaction. |
| Data access | No Entity Framework. Dapper with SQL, or stored procedures | Agreed. Which of the two is chosen at the database stage |
| Web client | React and TypeScript, with an API client generated from OpenAPI | Agreed. Starts only after the API is stable. |
| Mobile | Nothing yet. Web only | Agreed. Mobile endpoints can be added later if needed |
| Background work | Hangfire, stored in SQL Server | Jobs survive restarts without another server to run. Not added yet |
| Files | An `IFileStore` interface: in memory for now, object storage in production | Uploaded documents stay out of the database |
| Tests | xUnit. In-memory storage for now, then the same rules against a real SQL Server | In-memory storage does not enforce database guards |

There is no mediator or object-mapping library.

### Standards

From the list agreed on 2026-12-29. API conventions are in section 9.

**Backend**

| Area | Standard | State |
|---|---|---|
| Architecture | One simple MVC project, grouped by feature. The list says modular monolith, which was tried and was too much | Built |
| Data access | SQL without Entity Framework, although the list names EF Core | Database stage |
| Input checks | One shared `Validation` helper that gives a message for each field. It does what FluentValidation would, without another library | Built |
| Passwords | ASP.NET Core Identity's hashing. The rest of Identity is not used, because its ready-made storage needs Entity Framework | Built |
| Permissions | Roles made of permissions. The Super Admin is separate from every client's roles | Built |
| API description | OpenAPI, shown in Swagger | Built |
| Logging | JSON, with a correlation ID. Serilog is added once it is known where the logs will be sent | Built without Serilog |
| Background jobs | Hangfire | Needs the database |
| Mapping | By hand | Built |

**Security**

| Standard | State |
|---|---|
| Access tokens of 15 minutes, and refresh tokens replaced at every use | Built |
| Each client's records kept apart, checked in the API | Built. The database adds two more layers (section 5) |
| Limits: 600 requests a minute for each user, 10 sign-ins a minute for each address | Built. Both are settings |
| HTTPS only outside development | Built |
| Every input checked. The API returns JSON, never HTML, and React escapes what it shows | Built, React at its stage |
| Trail of sensitive actions | Built (section 8) |
| No personal details, passwords or tokens in the log | Built. Do not turn on detailed request logging in production, because it includes search words |

**Money**

| Standard | State |
|---|---|
| Billing schedule set in each lease, dated lease changes, and history that never changes with them | Built |
| Payments are never edited. A mistake is voided and entered again | Built |
| Opposite entries for voids | With the journal (section 8) |
| Which payment paid which invoice | Shown on every payment and invoice, but **worked out, not stored**. If a payment is voided, later payments move up to the oldest charge. Whether to store it is decided with the journal |
| Arrears worked out from what is unpaid, exact decimals, currency codes, `Idempotency-Key` | Built |
| Deposits as money owed back to the tenant, apart from income | Waiting for document 3 |

**Tests**

| Kind | State |
|---|---|
| Rules (xUnit) and the whole API, including separation of clients, permissions and competing requests | Built |
| Against a real SQL Server (Testcontainers) | Database stage |
| Screens (Vitest, React Testing Library) and whole workflows (Playwright) | Frontend stage |

**Frontend**, when its stage comes:

| Area | Choice |
|---|---|
| Base | React, TypeScript, Vite, React Router |
| Data from the API | TanStack Query, over a client generated from OpenAPI that uses `fetch` |
| Other state | Zustand, only where needed. No Redux |
| Forms | React Hook Form with Zod. The backend still checks everything |
| Look | Tailwind CSS, shadcn/ui, Lucide icons, Sonner for notices |
| Tables and charts | TanStack Table, Recharts |

## 3. Layers

One API project in layered MVC, as in Spring Boot, Rails or Laravel. React is the View, so the API returns JSON.

```mermaid
flowchart LR
    V["React<br/>(View)"] -->|JSON| C[Controllers]
    C --> S[Services]
    S --> R["Repositories<br/>(interfaces)"]
    R --> D["Storage<br/>in memory now, SQL Server later"]
```

| Folder | Holds | May use |
|---|---|---|
| **Controllers** | HTTP only: read the request, call a service, return the result | Service interfaces, models |
| **Services** | Business rules, each behind an interface | Repository interfaces, entities, models |
| **Repositories** | Loading and saving, behind interfaces | Entities, models |
| **Models** | What the API accepts and returns | Entities, only to copy from them |
| **Entities** | The records themselves | Nothing |
| **Security** | Token signing, password hashing, permission checks at the door | Service interfaces |

Entities never leave the API, so a new column cannot leak into a response by accident. Architecture tests enforce this table.

Features are grouped by name within each layer, not split into separate projects:

| Feature | Owns | State |
|---|---|---|
| **Users and organizations** | Clients, platform team, users, roles, sessions, invitations, Super Admin overview | Built |
| **Documents** | Files for parties, users, properties and units | Built |
| **Platform invoices** | What the Super Admin charges clients for the platform | Built |
| **User trail** | Who did what and when | Built |
| **Parties** | People, companies, authorized representatives | Built |
| **Properties** | Properties, unit categories, units, spaces, attributes, list prices, charges, payment methods | Built |
| **Utility bills** | A line for each charge, room and month, from a meter reading or a set price | Built. Goes onto the tenant's next invoice |
| **Leases** | Drafts, signed terms, changes, rent increases, ending, and which rooms are occupied | Built |
| **Billing** | Rent invoices, payments, arrears, history of rooms and tenants | Built |
| | Deposits, penalties, credit notes, refunds, journal | Waiting for document 3 |
| **Notifications** | Message templates, sending by email and SMS, delivery history | Built, except real sending |

The line between Leasing and Billing matters most. **Leasing works out what the contract says is due. Billing turns that into money owed and records what was paid.** Billing never sees an escalation or a rent-free period, only a schedule row with an amount.

## 4. Where rental rules live

Section 26 forbids hardcoding residential or commercial rules in controllers. This design goes further: **the calculation engines cannot tell residential from commercial at all.** The differences are data.

```mermaid
flowchart LR
    T["Lease template<br/>e.g. Residential monthly"] --> D
    P["List prices<br/>category, then unit"] --> D
    D["Draft lease<br/>every value editable"] -->|sign| S["Signed terms<br/>frozen copy"]
    S --> R["Rent schedule"]
    R --> I["Invoices"]
```

Lease templates and the rent schedule are not built. A draft is filled in from the price list instead, which may be enough.

1. A **lease template** holds the default due day, grace period, frequency, proration, charges and escalations. Every organization starts with editable templates for residential monthly, hostel bed and commercial quarterly leases.
2. A unit category points to its usual template and has list prices. A unit can override those prices.
3. Creating a draft copies the template and prices into it. Staff can then negotiate any value.
4. Signing freezes the draft. From then on, the engines read only the signed terms, so changes to templates or prices cannot reach an existing lease.

The behaviour itself sits in services inside Leasing and Billing:

| Service | Chosen by |
|---|---|
| `RentScheduleGenerator` | One implementation for every lease |
| `IChargeCalculator` | The charge: fixed, per area, or usage |
| `IProrationMethod` | The signed terms: actual days, 30-day month, or none |
| `EscalationCalculator` | The escalation clause: percentage or fixed amount, on current or original rent |
| `PenaltyCalculator` | The signed terms: a percentage or a fixed amount |
| `AllocationPolicy` | Organization settings: order in which a payment settles charges |

`UsageClass` (residential or commercial) exists for defaults, search and reports. When these services are built, an architecture test will fail if any of them refers to it, or to `PropertyType`.

### Leases

Built. **The system records leases. It does not write the document or collect signatures.** The lease is signed on paper, staff enter the date on it, and a scan can be uploaded.

**Example:** Jane rents "Mango House, upstairs" from 1 December 2026. The client chooses the room's name (up to 100 characters, used once in a property).

| A lease holds | Example |
|---|---|
| Tenants. The first receives the invoices | Jane, or several people or a company |
| Rooms or beds, all in one property | Mango House, upstairs |
| Start, and the agreed end if there is one | 1 December 2026 to 30 November 2027 |
| Day of the month payment is due (1 to 28) | 5 |
| Charges, from the price list or typed | Rent 15,000 monthly, deposit 15,000 once, garbage 300 monthly, water 150 per m³ |
| Late payment penalty, as a percentage or an amount, and the days allowed first | 10% after 5 days |
| Rent increase, as a percentage or an amount | 5% every 12 months from 1 December 2027 |

| Step | What happens |
|---|---|
| **Draft** | Everything can be changed. It does not hold the room |
| **Recorded as signed** | It gets a number (LSE-00001), the terms are fixed and the room is taken. A second lease for any of the same days is refused. Beds in one room are let separately |
| **Changed or renewed** | A new version starts on a chosen day, this month or later. Old versions are kept. The latest change can be voided until it starts |
| **Rent increase** | The system works out the new rent: 15,000 + 5% = 15,750, then 16,537.50 a year later. It applies only when someone approves it, up to 3 months ahead. It can also be declined |
| **Ended** | Staff set the last day, now or ahead of time. The room is free from the next day. The last day can be moved or taken back until it passes, unless someone else has taken the room |
| **Voided** | Only for a lease entered by mistake, and not while it has bills |

- **A tenant who stays past the agreed end keeps the room,** on the same terms, until the lease is ended. The list marks these, so staff can renew or end them.
- **An increase approved late** starts the next month. The months in between are not charged.
- **Names and prices are copies.** Renaming a room or changing the price list does not alter a lease.
- **Several rooms:** their prices are added together. A price per square metre is multiplied by the area once, in the draft.
- `leases.view` shows who rents each room. Administrators, property managers, accountants and viewers start with it. Caretakers do not. Only administrators and property managers start with `leases.manage`.

Not built: guarantors on a lease, rent-free periods, rent paid weekly, and charging for part of a month. The last one comes with invoices.

### Utilities and other charges

Agreed on 2026-12-29: each organization sets up its own utilities and charges. Built.

| Setting | Choices |
|---|---|
| When it is paid | **Advance**, before the period, like rent. **Arrears**, after it, like water |
| How it is worked out | **Fixed**, the same amount each time. **Per area**, a price per square metre. **Usage**, a price per unit on a meter, such as kWh |
| On or off | Turning a charge off stops new prices for it. Existing prices keep it |

Every organization starts with these and can change or add to them:

| Charge | Paid | Worked out |
|---|---|---|
| Rent, service charge, garbage collection, sewer, parking, other | Advance | Fixed |
| Security deposit | Advance, once | Fixed |
| Water, electricity | Arrears | Usage, in m³ and kWh |
| Maintenance | Arrears | Fixed |

- Rent and the security deposit always exist, and neither can follow a meter. Rent can be set to arrears.
- Once a charge has prices, it cannot switch between fixed, area and usage, because 500 a month and 500 per kWh are different prices. Voiding those prices or adding a new charge gets round this.
- A lease copies these settings when it is signed, so later changes reach new leases only.

### Utility bills

Built. One line for each charge, room and month:

| Charge | Room | Used | Price per unit | Total |
|---|---|---|---|---|
| Electricity | A | 10 kWh | 20 | **200** |
| Water | A | 5.5 m³ | 150 | **825** |
| Garbage collection | A | | | **300** |
| Sewer | A | | | **200** |
| Parking | A | | | **1,000** |

- **With a meter** (water, electricity): total = used × price per unit. Staff type only the new reading, and used = new reading − last reading. In the example, 110 − 100 = 10. A room's first bill also needs the old reading.
- **Without a meter** (garbage, sewer, parking): total = the set monthly price, once a month for each room.

| Situation | What happens |
|---|---|
| The lease's price changes | A bill uses the price on the first day of its month. Older bills keep their price |
| No reading was taken one month | The next bill covers both months, because it starts from the last reading |
| The new reading is lower than the last | Refused, unless the meter was replaced. Then staff also enter what the new meter started at. Bill the old meter's last reading first |
| A bill is wrong | Void it with a reason and enter it again. It stays visible and counts as zero. If a later bill of the same meter exists, void that one first |
| There is no price for it | Refused, with what to add |

Entering and voiding bills needs `utilities.manage`, which administrators, property managers, accountants and caretakers start with.

**Who pays:**

- The bill belongs to the lease that covered the room that month, and uses the price in that lease. A charge that is not in the lease is refused.
- **An empty room** has nobody to charge, so set amounts are refused. Its meter can still be read, at the list price, and that bill belongs to nobody.
- **When tenants change during a month,** staff choose whose bill it is. The one leaving gets a last reading. The new tenant's first bill can start from the reading when they moved in, so they do not pay for usage before that.
- **Beds in one room share its meter,** so that bill belongs to no single tenant.

**On invoices:**

- Each metered bill goes onto the tenant's invoice for the month after, together with the rent. A bill on an invoice cannot be voided until the invoice is.
- Set amounts are added every month from the lease, so nobody has to enter them. If someone does bill one by hand, it replaces the one from the lease, so the tenant never pays twice.

Still to decide: how to share one meter between several rooms or beds.

### Rent invoices

Built. One invoice for each lease and month. `POST /api/v1/invoices/run` makes them for every lease at once, and is safe to repeat: leases that already have one are left alone.

Example: a lease from 10 December at 15,000 a month, due on the 5th, with garbage at 300 and water at 150 per m³.

| Invoice | Due | Lines | Total |
|---|---|---|---|
| December | 10 December | Rent for 22 of 31 days 10,645.16, garbage for 22 of 31 days 212.90 | **10,858.06** |
| January | 5 January | January's rent 15,000, January's garbage 300, December's water 5.5 × 150 = 825 | **16,125.00** |

| Situation | What happens |
|---|---|
| Rent, garbage, parking and other charges paid in advance | On the invoice of the month they start in |
| Water, electricity and other charges paid afterwards | On the next month's invoice, even if the tenant has left |
| Moving in, leaving or a new price in the middle of a month | Charged by the day. A lease can be set to charge part months in full (`chargePartMonthsInFull`), and then prices change only on the 1st |
| Rent paid every three months | One line every three months, counted from when that charge started |
| A charge paid once | On the first invoice it falls in, and never again. **Deposits are left out for now** |
| The month starts before the due day of a new lease | Due on the day the lease starts |
| Nothing is due that month | No invoice is made |
| An invoice for a later month | Next month at most |
| An invoice is wrong | Void it with a reason and make it again. It keeps its number |
| A lease change would make an existing invoice wrong | Refused until that invoice is voided. For example, leaving on 20 January after a full January was invoiced |

An invoice keeps the names and prices it was made with. It is **unpaid**, **partly paid**, **overdue** (something is left after the due day), **paid**, **written off** (nothing is left, and at least part of it was written off) or **void**.

Seeing invoices, payments, arrears and history needs `billing.view`: administrators, property managers, accountants and viewers start with it. Making, recording and voiding needs `billing.manage`: administrators, property managers and accountants. Caretakers have neither.

### Leaving with arrears, and write-offs

Agreed on 2026-12-29 and built. A tenant can leave while still owing. The lease ends, the room is free, and what they owe stays in the arrears list until it is paid or written off.

A **write-off** is what the landlord decides not to collect: some or all of it. Example, with 15,000 owed for December and 15,000 for January:

| Write-off | December | January | Still owed |
|---|---|---|---|
| 5,000 | 10,000 left | 15,000 left | 25,000 |
| 25,000 more | 0 | 0 | 0 |

- It starts with the oldest unpaid invoice, or with the one that is chosen.
- It can never be more than is owed, and it is not money, so it never becomes an overpayment. History shows it apart from payments.
- A reason is required.
- A second one of the same amount for the same lease on the same day has to be confirmed with `allowSimilar`.
- If the tenant pays after all, void the write-off and record the payment.
- An invoice with a write-off cannot be voided until the write-off is.
- It needs `billing.write_off`, which only administrators start with.

### Payment methods

Agreed on 2026-12-29 and built. Each organization keeps its own list and can turn methods on and off. It starts with M-Pesa, bank transfer, cheque and cash.

- **Instructions** are what tenants are told, such as the paybill number and which account number to use.
- **A transaction code** can be required, so that a payment by M-Pesa or bank cannot be recorded without one.
- Only people with `settings.manage` can change a method, and the user trail keeps the old and new instructions. Telling tenants about the change needs a second person (section 7).

**What each payment records.** Built:

| Detail | Rule |
|---|---|
| Who paid, and for which lease | Required |
| Amount | Required, above zero, in the lease's currency |
| Date paid | Required, not in the future. Decides the month it appears in |
| Payment method | Required, from the organization's own list |
| Transaction reference code | Required if the method asks for one, such as the M-Pesa code |
| Receipt or screenshot | Optional |
| Who entered it, and when | Filled in by the system. Kept apart from the date paid, so a late entry still counts in the right month |

**How a payment is used.** It belongs to the lease, and pays the oldest charge first. Anything left waits for the next invoice. Example, with two invoices of 15,000:

| Payment | Pays | Left over |
|---|---|---|
| 20,000 | All of December's 15,000 and 5,000 of January's | 0 |
| 12,500 | The other 10,000 of January's | **2,500**, used by February's invoice |

This is worked out each time and never stored, so it is always right after something is voided.

- The same transaction code cannot be recorded twice for one method, unless the first payment was voided. The message names the payment that already has it.
- A payment without a code that matches another in lease, method, day and amount has to be confirmed with `allowSimilar`.
- **Do not record a deposit as a payment yet.** It would show as overpaid rent and be used for the next invoice.

**Arrears** (`GET /api/v1/arrears`) lists every lease with something unpaid after its due day, longest overdue first, with a total for each currency. It includes tenants who have left.

**In the accounts:**

- Every payment records its method, and keeps it even after that method is turned off. The history of a tenant or room shows which one was used.

The rest is not built yet:

- Each method is linked to the account its money goes into, such as the M-Pesa till, a bank account or cash in hand. Recording a payment adds to that account and takes the same amount off what the tenant owes.
- A report totals the money received by each method for any period, to compare with the M-Pesa or bank statement. Voided payments count as zero.
- Refunds record their method too.

### History of a tenant or a room

Agreed on 2026-12-29 and built. Nothing extra is stored: it is worked out from the leases, invoices, payments and write-offs. It goes back ten years at most.

Open a **room** (unit) to see, month by month, who was in it. Open a **tenant** to see every room they have had. Both show the same columns:

| Column | Meaning |
|---|---|
| Month and room | A month with two tenants has a row for each, with their dates. An empty month shows as vacant |
| Tenant | Everyone named on the lease |
| Charged | What was invoiced for that month, by charge: rent, water and so on |
| Paid | Payments used for that month's charges, with the amount, date paid, method, transaction code and any receipt |
| Written off | What the landlord decided not to collect for that month |
| Arrears | What is still owed for that month |
| Overpaid | Money received that no invoice has used yet. It carries forward to the next invoice |
| Balance | What the tenant owed, or was ahead by, at the end of the month |

- **A charge belongs to the month it covers, not the month it was billed.** January's water, billed in February, shows under January. Rent for three months shows under the first.
- Voided records count as zero and are left out.
- Money belongs to a lease. If one lease covers several rooms, each room's history shows the whole lease.
- A caretaker does not see it, because it names past tenants and what they owe.

### Late payment penalties

Agreed: a penalty is **either a percentage or a fixed amount**, set in the lease. It is charged after the days allowed. The setting is built. **Nothing is charged yet**, because the questions below are open.

Still to settle in document 3, with my starting assumption for each:

| Question | Assumption |
|---|---|
| Percentage of what? | The overdue balance, not the full rent |
| Charged once or repeatedly? | Once per overdue invoice |
| Is there a limit? | Optional maximum amount |
| Can a penalty earn a penalty? | No |
| Can staff void one? | Yes, with a permission and a reason |

### Mixed-use properties

Mixed-use properties need no special case. `PropertyType` is a label on the building, while the class comes from each unit's kind and is copied onto each unit in the lease.

## 5. Organization isolation

One shared database, with `OrganizationId` on every organization-owned row. One missed filter must not expose another landlord's data, so there are several independent layers.

| Layer | What it does | What it catches | State |
|---|---|---|---|
| 1. Session | The active organization is stored with the user's session, and membership is checked on every request. The API never takes it from a URL, body or header, except when a user asks to switch to another of their own organizations. | A user editing a request | Built |
| 2. Repositories | Each repository shows and saves only the current organization's records. With no organization set, it fails instead of returning everything. | Mistakes in services | Built |
| 3. Composite keys | Every primary key is `(OrganizationId, Id)`. Foreign keys, which only join a child to its parent, include both. | A child row of one client under another's record | Database stage |
| 4. SQL Server row-level security | The database filters reads and blocks writes using the organization set on the connection. If none is set, no rows are returned. | A forgotten `WHERE` in hand-written SQL, and reports | Database stage |

**Layer 4 matters more without Entity Framework,** because no tool adds the organization filter to each query. The API must not hold real data until layers 3 and 4 exist.

### Rules that keep layer 4 reliable

- **Set the organization every time a connection is opened,** as read-only session context. Pooled connections clear it between uses, so a forgotten value returns nothing instead of someone else's rows.
- **Prevent parallel query plans on this database.** SQL Server has a [known issue](https://support.microsoft.com/en-us/servicing/sql/sql-server-2022/cumulative-update/kb5104824-cu27) in which `SESSION_CONTEXT` can return wrong results in a parallel plan. Set `MAXDOP = 1` in the database scoped configuration, which needs no server-wide change. Microsoft's alternative is startup trace flags 11042 and 9432. Review this at each SQL Server upgrade.
- **Use separate database logins.** The API's login cannot change the schema or the security policy. Schema changes use another login.
- **Background jobs run once per organization,** through the same path as a web request. No job runs "for everyone".
- **Sign-in needs a slightly wider rule.** No organization has been chosen yet at that point, so a user can also read their own memberships.

### Super Admin

Two kinds of people run the platform. Neither can open a client's records.

| | Super Admin | Team member |
|---|---|---|
| Onboard clients and see the list of them | Yes | Yes |
| Suspend and reactivate clients | Yes | No |
| Add and remove team members | Yes | No |
| See the overview: clients, users, properties, and rooms in each property | Yes | No |
| Invoice clients for using the platform | Yes | No |
| See the platform's user trail | Yes | No |

The overview is the one place that looks across clients. It returns counts and property names, and nothing about tenants, prices or documents. "Rooms" means units of every kind, leaving out retired units and archived properties.

**Platform invoices** are what the Super Admin charges a client for the platform. They are separate from the rent invoices clients will send their tenants.

- An invoice is a draft until it is sent. Sending gives it the next number (INV-00001), sets the due date (14 days unless changed), fixes its contents and emails the client's administrators.
- A sent invoice can be marked as paid or voided, never edited or deleted. Voiding tells the client, keeps the number, and leaves nothing to pay.
- The currency is KES unless another is chosen. Each line is rounded to cents once.

Not decided: whether the amount should be worked out automatically (a monthly fee, or a price per room or user), and whether VAT and KRA eTIMS details are needed. Invoices show no tax today. Clients see them only in the email, not in the app.

**Support access** will need a support session for one organization, with a reason. The session is read-only by default, expires after an hour and appears in that organization's own user trail. Support sessions are not built yet.

## 6. Sign-in and permissions

### Built

- **Signing in** takes an email or a mobile number, plus a password. Each email and each mobile number belongs to one user.
- **Personal details.** A user has a first, optional middle and last name, an email and a mobile number. Only that user and people who can manage users see them. Access tokens contain none of it.
- **Mobile numbers** are saved with their country code, such as `+254712345678`, ready for SMS. Numbers typed without one are taken as Kenyan. The same rule applies to tenants, who must also have an email and a mobile number.
- **Access tokens** last 15 minutes and only identify the session. What the user may do is looked up on every request, so signing out, suspending someone or changing a role takes effect at once.
- **Refresh tokens** sit in an `HttpOnly` cookie, are stored as hashes and are replaced on every use. If an old one is used again more than 30 seconds later, that session ends.
- **Wrong passwords.** Five in a row lock the account for 15 minutes. Sign-in attempts are also limited per address. The answer never says whether the account exists.
- **Adding people** works in two ways, for clients, their staff and the platform team alike:
  - **Invitation.** Enter only an email or a mobile number. The person gets a link by email or text, then fills in their own details and password. A new client also names their organization. The link works once, for seven days.
  - **Temporary password.** Enter the person's details and a password, which they must change before doing anything else.
- **Accounts set up by someone else are not trusted elsewhere.** Until the person has accepted an invitation, their account can join a second organization only by invitation, using its current password and choosing a new one. Otherwise an administrator could create an account in someone's name, keep the password, and follow them into another organization.
- **Logging out, a password reset or a suspension** ends the affected tokens at once.
- **Permissions, not role names.** Every endpoint names the permission it needs, and one without a rule is closed. Starting roles are Administrator, Property Manager, Accountant, Caretaker and Viewer. All except Administrator can be edited.
- **No self-promotion.** Nobody can give out, or take over, access they do not have. The last administrator cannot be removed.
- **Several organizations.** One user can belong to more than one, works in one at a time and can switch. Adding someone directly who already has an account requires both their email and mobile number.

### Needed before real use

| Missing | Why it matters |
|---|---|
| **A real email and SMS service** | Invitations and messages are recorded, not sent |
| **"Forgot password"** | Only an administrator can reset a password today, and not for someone who uses several organizations. If a client's only administrator forgets theirs, nobody can let them back in |
| **Freeing an email or number typed into the wrong account** | Its real owner cannot use it until that account is corrected, and there is no tool for that yet |
| Changing your own name or mobile number | A mistyped number cannot be corrected yet |
| Multi-factor sign-in | Required for the Super Admin, optional for others |
| Access limited to certain properties | An agency's manager currently sees every building |
| **Second approver** | By default, whoever proposes an escalation, payment reversal, deposit deduction or refund cannot approve it. A landlord working alone can turn this off, and the user trail records that they did. For now, anyone who manages leases can approve a rent increase, and anyone who manages billing can void a payment |

## 7. Documents and notifications

### Tenant details

A tenant who is a person needs: first and last name (middle name optional), email, mobile number, nationality, gender, date of birth, and identification type and number. A company needs its name, email and mobile number. Owners and guarantors may leave everything except the name empty.

### Documents

Built. PDF, JPG, PNG and Word (.docx) files up to 10 MB can be added to a party, user, property or unit.

- The file's contents are checked, not only its name. Older Word files (.doc) are refused because they can carry macros.
- Opening a document needs permission for its own record, so someone who can see properties cannot open a tenant's ID.
- Files are downloaded, never shown inside the site.

Needed before real use: virus scanning, encrypted storage, and a rule for how long ID copies are kept after a tenant leaves.

**Payments** use the same upload. A receipt or screenshot (PDF, JPG or PNG) can be attached to a payment. It is supporting evidence only: a payment counts once someone confirms that the money arrived, because screenshots are easy to fake.

### Notifications

Agreed on 2026-12-29: each client writes its own messages, sent by **email or SMS**. Built on 2026-12-31, except real sending: every message is recorded, and nothing reaches anyone until a provider is chosen.

| Part | What it does |
|---|---|
| **Templates** | The organization's own wording, with separate text for email and SMS. Voided, not deleted |
| **Kinds** | Welcome, general notice and change of payment method. Later: rent reminder, receipt, penalty and lease renewal |
| **Fields** | `{{firstName}}`, `{{name}}`, `{{organizationName}}`, `{{propertyName}}`, `{{unitName}}`, `{{leaseNumber}}`, and for a welcome `{{startDate}}` and `{{dueDay}}` |
| **Audience** | One tenant or other party, the tenants of one property, or all tenants. Tenants are those on a signed lease that has not ended. Each person gets one message, however many rooms they rent |
| **Preview** | The number of people, emails, texts and SMS parts, one sample of each, and who has no address or number. It gives a confirmation code |
| **Sending** | Needs that code, so only what was previewed goes out. An `Idempotency-Key` stops it going twice. A failed message is marked and the others carry on |
| **History** | Who was sent what, when and by which channel. Filter by tenant, kind or status. The exact words are kept |

Rules:

- A template can only use fields allowed for its kind, checked when it is saved.
- If one person has nothing for a field, such as no lease for `{{unitName}}`, nothing is sent and the answer names them.
- **A change of payment method needs a second person to approve it.** It waits, and can be stopped, until then. Fake "pay to this new account" messages are a common fraud.
- `messages.view`, `messages.write` and `messages.send` are separate permissions. Property managers have all three, accountants and viewers can view, and caretakers have none.
- The user trail says that messages were sent, without the phone numbers, addresses or text.

**What the second approval does not stop.** Someone with an administrator's password can add a second user, or put the same words in a general notice. Multi-factor sign-in and an alert to the owner would help.

Not built: real sending, a background queue with retries, delivery reports, and messages sent automatically (such as a welcome when a lease is signed).

To choose: the email service, the SMS provider, and whether each organization has its own sender name.

## 8. History and integrity

### Nothing is deleted, only voided

Agreed on 2026-12-29. A voided record stays in the system and can still be seen, marked with who voided it, when and why. It counts as **zero** in every total, balance and report. The reason is required, and voiding cannot be undone: enter the right record again.

| Record | What voiding does |
|---|---|
| Document | Leaves the normal list. The file is kept and can still be opened |
| Price or lease change that has not started | The one before it carries on. It stays in the history |
| Lease | The room is free. Refused while the lease has bills, invoices or payments |
| Utility bill | Nothing is left to pay. It can be entered again. Refused while it is on an invoice |
| Rent invoice | Nothing is left to pay and the number is kept. Payments stay on the lease and go to its other invoices. Refused while part of it is written off |
| Payment | What it had paid is owed again |
| Write-off | The amount is owed again |
| A party's role, such as Tenant | Refused while a current property or lease uses it |
| Team member | Loses access at their next request |
| Invitation | Its link stops working |
| Platform invoice | Nothing is left to pay, the number is kept and the client is told. A paid invoice cannot be voided |

Lists leave voided records out unless asked for them with `includeVoided=true`. Price history always shows them. The API has no delete endpoints, and a test fails if one is added.

A void is for a mistake. Money given back to a tenant is a refund, which is a record of its own and is not built yet.

**When the journal is built:**

- Voiding an invoice or payment adds an opposite entry linked to the original, so the two cancel out. The original amounts are never changed.
- If the original is in a closed month, the opposite entry goes in the current one, so past reports stay as they were.
- Whether voiding a payment needs a second person is set by the second-approver rule in section 6.

**To decide with a lawyer:** data protection law can require personal details, such as ID copies, to be erased once there is no reason to keep them. Voiding does not erase anything, so that needs its own controlled process before real use.

### Rules by record

| Record | Rule | Enforced by |
|---|---|---|
| Signed lease terms and everything under them | Never updated or deleted. A change is a new version. | Database trigger |
| Invoices, payments, write-offs, utility bills | Never deleted, and amounts never change. A mistake is voided. | API login has no delete permission, and can update only the void details |
| User trail | Added to, never changed | API login has no update or delete permission |
| One invoice for each lease and month | Running billing twice cannot charge twice | Unique index, where not void |
| Two leases on one unit at the same time | Refused when it is recorded as signed | A lock on the client's changes inside the transaction, then an overlap check |

Foreign keys join only a child to its parent, such as an invoice line to its invoice (agreed on 2026-12-31, to keep the database flexible). The API checks every other link before saving.

### Two people at once

Built. Two different problems, with a guard for each:

| Problem | Example | What happens |
|---|---|---|
| **Saving at the same moment** | Two people write off the same debt, or someone double-clicks | Changes for one client wait for each other, so the second one sees what the first one did. Reading never waits. After 30 seconds of waiting the answer is `503`, try again |
| **Editing an old copy** | Two people open the same tenant, and both save | Every record that can be edited has a `version`. The second save is refused with `409` and `record.changed`, and asks them to reload. Nothing is overwritten |

- The API accepts an edit without a `version`, and then does not check it. **The web app must always send it.**
- Waiting in turn works only while the API runs on one server. The database stage replaces it with a lock inside the transaction, plus the unique indexes in document 2.
- **Until there is a database, a change that fails halfway is not undone.** A transaction will do that.

### User trail

Built. It records who did what and when, with old and new values, for every record added, changed or voided, and for signing in, failing to and signing out. Storage writes it on every save, so a new feature is covered without extra code.

- **Each client has its own trail**, open to its administrators. Others need the `trail.view` permission, which shows old and new values of every kind of record, so give it out carefully.
- **The platform's trail** is for the Super Admin. It covers onboarding, suspending and invoicing clients and changes to the team, and has nothing from inside a client.
- **Entries cannot be changed or voided**, even by the Super Admin. At the database stage the API's login gets no update or delete permission on that table, and an entry is saved together with the change it describes or not at all.
- **Hidden values.** Passwords, identity numbers, tax numbers and dates of birth show only that they changed.
- Entries name people and hold old contact details, so how long to keep them is part of the data protection question above.

Not recorded: opening or downloading a record, attempts with an email or number that has no account, and wrong passwords typed while accepting an invitation.

**Money.** Each organization sets its own currency, starting as KES. A price uses it unless it states another, and changing the setting does not alter saved prices. Amounts are `decimal(19,4)`, rounded to the currency's smallest unit once per line, with halves away from zero. A lease has one currency, and there is no currency conversion.

**Dates.** Contract dates are plain dates in the organization's time zone, and both ends of a range are included. Event times are stored in UTC.

## 9. API conventions

Agreed on 2026-12-29 and built, except where marked. The same rules hold for every endpoint, and tests check them.

| Topic | Standard |
|---|---|
| Style | REST over HTTP. Routes start with `/api/v1` |
| Format | JSON, with names in camelCase |
| Dates | ISO 8601: `2026-12-29` for a day, such as a due date |
| Times | ISO 8601 in UTC: `2026-12-29T08:30:00.000Z` |
| Money | A number, with the currency beside it as `currencyCode` (ISO 4217). `decimal` in the code, never floating point. An amount sent as text is refused |
| Choices | Words such as `Residential`, never unexplained numbers |
| Methods | `GET` reads, `POST` creates or does something, `PUT` replaces. There is no `DELETE`, because records are voided with `POST …/void` |
| Lists that can grow | `items`, `page`, `pageSize` (100 at most), `totalCount`, `totalPages` |
| Sign-in | JWT in the `Authorization` header. The organization comes from the sign-in, never from the request body |
| Description | OpenAPI, for every endpoint, at `/swagger` |

**Status codes**

| Code | Meaning |
|---|---|
| 200, 201, 204 | Done. Created, with its address in `Location`. Done, with nothing to return |
| 400 | Something sent is wrong or missing |
| 401, 403 | Not signed in. Signed in, but not allowed |
| 404 | Not found, or in another organization |
| 409 | Not possible as things are now, such as a duplicate or an old copy |
| 422 | An `Idempotency-Key` was used again for a different request |
| 429 | Too many attempts |
| 500, 503 | Unexpected error. Busy, try again |

**Errors** follow RFC 9457 (Problem Details):

```json
{
  "type": "/problems/payment-similar-exists",
  "title": "This does not fit the current information.",
  "status": 409,
  "detail": "The same payment is already there as PAY-00001: 500 KES for LSE-00001, paid on 31 January 2026. If this is another one, confirm it with allowSimilar.",
  "instance": "/api/v1/leases/…/payments",
  "code": "payment.similar_exists"
}
```

- Show `detail` to the user. Let the program decide by `code`, which never changes once released.
- Wrong input adds `errors`, with the messages for each field.
- An unexpected error adds `reference`, which is in the server log too. Nothing technical is sent out.

**Headers**

| Header | Use |
|---|---|
| `Idempotency-Key` | A new UUID for each payment, write-off, invoice, invoice run or utility bill. If the connection drops, send the same request with the same key: the first answer comes back and nothing is done twice. Kept for a day. Optional for the API, and **the web app must always send it** |
| `X-Correlation-ID` | On every answer and every log line of that request. The web app can send its own |
| `Cache-Control: no-store` | On answers with data, so personal details are not left in a browser cache |

**Decided differently from the usual advice**

- **No `If-Match` header.** `version` in the body does the same job, and is easier to use from a form.
- **No `success`/`data`/`meta` envelope** for now. The status code already says whether it worked, and existing tests read the answers without one. To be confirmed.

**Other rules**

- **All errors are handled in the backend**, and so is signing out.
- A request is checked completely before anything is saved.
- A record in another organization returns `404`, not `403`, so its existence is not revealed.
- Even without a key, a month is invoiced once, and a repeated payment is refused or has to be confirmed.
- Outside development the log is written as JSON, one entry for each line.
- Controllers translate HTTP to a service call and back. They contain no rules.

## 10. Build order

Changed on 2026-12-29: the backend comes before the database, and controllers and sign-in come before both. Each stage ends with something that can be checked before the next begins.

| Stage | Result | State |
|---|---|---|
| 1. Architecture specification | This document | Draft for review |
| 2. Parties and Properties | Models, services, endpoints and tests, with storage in memory | **Built** |
| 3. Sign-in, onboarding and documents | Users, roles, clients, invitations, uploads, isolation in the API | **Built**, except the lists in sections 6 and 7 |
| 4. Leases, Billing, Notifications | The same layers, still in memory | Leases, utility bills, invoices, payments, arrears and write-offs are **built**. Deposits and penalties need document 3. Notifications are **built**, except real sending |
| 5. Database design | Document 2, corrected to match the finished models | **Written**, for review |
| 6. Data access | SQL Server repositories, tables and database guards | Table script written. Repositories and guards not started |
| 7. Frontend | React client | |

Two things follow from this order:

- **Nothing is saved until stage 6.** Everything, including user accounts, is lost when the API restarts. It refuses to start this way outside development.
- **Isolation is only half finished until stage 6,** because its strongest layers are in the database. The API must not hold real data before then.

Document 3 has to be agreed before deposits and penalties, because it defines what is calculated.

## 11. Assumptions to confirm

These are my defaults, not decisions you have made. The first two could change tables.

| # | Question | Default in this design | If the answer differs |
|---|---|---|---|
| 1 | Do agencies need the platform to hold owners' money separately and produce owner statements and payouts? | Properties record their owner and every journal line records its property, but rent is posted as the organization's own income | Adds owner payable accounts, management fees and payouts to Billing |
| 2 | Is tax charged on some rent, such as VAT on commercial leases? | Each charge has its own tax rate, normally zero | Withholding tax or electronic tax invoicing would add tables |
| 3 | If an escalation is approved late, is the missed difference billed? | No. The new rent starts from the next period not yet invoiced | Already a setting |
| 4 | Is a renewal the same lease or a new one? | The same lease with new signed terms, so the deposit and balance carry on | Changes numbering and statements, not calculations |
| 5 | May the Super Admin read landlords' data freely? | No, only through a support session | Removes the support session step |

### Not designed yet

Section 26 does not define these, so they are left out rather than guessed: tiered tariffs, reading meters automatically, maintenance requests, automatic pricing of platform invoices, a tenant portal, payment gateway connections, accounting period close, and spreading advance rent across months. A person enters each meter reading.
