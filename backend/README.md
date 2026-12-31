# Backend

.NET 10 Web API in layered MVC, as in Spring Boot, Rails or Laravel. The React app will be the View. There is no database yet: records are kept in memory and **lost on every restart**.

## Run and test

```powershell
dotnet run --project PropertyManagement.Api
```

```powershell
dotnet test --solution PropertyManagement.slnx
```

Run both from this folder. The API opens at <http://localhost:5080/swagger>.

## Sign in from Swagger

1. Open `POST /api/v1/auth/sign-in`, choose **Try it out**, and enter one of the accounts from `DevelopmentAccounts` in [appsettings.Development.json](PropertyManagement.Api/appsettings.Development.json). Use the email or the mobile number.
2. Copy `accessToken` from the answer.
3. Choose **Authorize** at the top and paste it. It lasts 15 minutes, then sign in again.

| Account | Can do |
|---|---|
| `Administrator` | Everything inside "Development Landlord" |
| `SuperAdmin` | Onboard, suspend and invoice clients, manage the platform team, see the overview and the platform's trail. Cannot open clients' records |

These accounts are for your own computer only. Never use their passwords anywhere else.

## Try an invitation

Nothing is really sent yet. Emails and texts are recorded instead:

1. Signed in as `SuperAdmin`, call `POST /api/v1/organizations/invitations` with an email or mobile number.
2. Open `GET /development/messages` and copy the token after `#token=`.
3. Call `POST /api/v1/invitations/accept` with the token and the new client's details, then sign in as them.

## Try renting out a room

Signed in as `Administrator`:

1. Add a property, a unit category, a unit and its prices, at least `BASE_RENT` with `intervalCount` 1 and `intervalUnit` Month. `GET /api/v1/charge-types` lists the charge IDs.
2. Add a person with the role `Tenant`.
3. `POST /api/v1/leases` with `units`, `tenantIds`, `startsOn` and `dueDay`. Leave out `charges` to use the price list.
4. `POST /api/v1/leases/{leaseId}/signed` records that it was signed on paper. The room is now taken.
5. `GET /api/v1/properties/{propertyId}/occupancy` shows who is in each room.
6. `POST /api/v1/units/{unitId}/utility-bills` bills the tenant for a month: with a meter `reading` for water or electricity, or without one for a set price such as parking.

## Try invoices and payments

Carry on from the signed lease above:

1. `POST /api/v1/invoices/run` with a `month` such as `2027-01-01` makes that month's invoice for every lease. Running it again changes nothing.
2. `POST /api/v1/leases/{leaseId}/payments` records a payment. `GET /api/v1/payment-methods` lists the method IDs. M-Pesa and bank payments need their `transactionCode`.
3. `POST /api/v1/payments/{paymentId}/documents` attaches the receipt or a screenshot.
4. `GET /api/v1/leases/{leaseId}/account` shows charges, payments, arrears and overpayments by month. `GET /api/v1/arrears` lists everyone who is late.
5. `POST /api/v1/leases/{leaseId}/write-offs` with an `amount` and a `reason` writes off some or all of what is owed.
6. `GET /api/v1/units/{unitId}/history` and `GET /api/v1/parties/{partyId}/history` show the same for a room or a tenant.

Deposits and late penalties are not charged yet.

## Try a message

Signed in as `Administrator`, with a tenant on a signed lease:

1. `POST /api/v1/message-templates` with a `name`, a `kind` and the wording: `smsText`, or `subject` and `emailText`, or both. `GET /api/v1/message-templates/fields` lists what you can write, such as `{{firstName}}`.
2. `POST /api/v1/notifications/preview` with the `templateId`, the `channels` (`Email`, `Sms`) and an `audience`: `Party` with a `partyId`, `Property` with a `propertyId`, or `AllTenants`.
3. `POST /api/v1/notifications` with the same, plus the `confirmationCode` from the preview.
4. `GET /api/v1/notifications` is the history. Nothing is really sent: read the messages at `GET /development/messages`.

A `PaymentMethodChange` waits until a second user calls `POST /api/v1/notifications/{notificationId}/approve`.

## Void, not delete

There are no delete endpoints. `POST …/void` with a `reason` keeps the record, marked with who, when and why. Add `?includeVoided=true` to a list to see voided records.

`GET /api/v1/trail` shows an organization's administrators who did what. `GET /api/v1/platform-trail` does the same for the Super Admin.

## Errors

Every failure comes back in one format (RFC 9457): `detail` is a plain message to show the user, `code` is for the program, and `errors` names each wrong field. An unexpected failure also has a `reference`. Search the server log for it to find the full error. It is the same as the `X-Correlation-ID` header, which every answer has.

Services return an `Error` or `Validation` for anything a person can put right. They do not throw for it. `Controllers/ErrorResponses.cs` handles everything else, so controllers need no try/catch.

## Editing, and sending again

- **Editing:** records have a `version`. Send back the one you opened. If someone else saved first, the answer is `409` with `record.changed`, and nothing is overwritten.
- **Sending again:** give each payment, write-off, invoice or utility bill its own `Idempotency-Key` header, such as a new UUID. If the connection drops, repeat the request with the same key. It is never done twice.
- **Attributes** of a unit or category are sent as `{ "values": [ … ], "version": 3 }`.

All the API's rules are in [section 9 of the specification](../docs/architecture/01-architecture-specification.md#9-api-conventions).

## Layout

```
PropertyManagement.Api
  Controllers/            HTTP in, HTTP out. No rules
  Services/               Business rules, behind interfaces
  Repositories/           Loading and saving, behind interfaces
    InMemory/             Used until there is a database
  Models/                 What the API accepts and returns
  Entities/               The records. Never returned to a caller
  Security/               Tokens, password hashing, permission checks
PropertyManagement.Tests  Rules, API, error, sign-in, permission, trail and layer tests
```

## Adding a feature

1. Add the entity, its request and response models, a repository interface and its in-memory version. Mark sensitive fields `[HiddenInTrail]`.
2. Write the service and its interface, and register it in `ServiceRegistration.cs`.
3. Add a controller that inherits `ApiController`, with `[Authorize(Permissions.…)]` for viewing on the class and for changing on each action that writes. Add `[SafeToRetry]` to one that creates a money record.
4. If people can edit the record, base its request on `EditRequest` and its response on `EditableResponse`, and check the version in the service.
5. Add tests. Change the code to pass the existing tests, never the other way round.

Tests fail if a layer uses one above it, a controller handles an entity, an endpoint has no permission, or something can be deleted. They cannot detect a calculation written inside a controller, so look for that in review.

## Settings

| Setting | Use |
|---|---|
| `UseInMemoryStorage` | Must be `true` until there is a database. Only the Development environment sets it |
| `WebAppUrl` | Address of the web app, used for links in invitations |
| `Auth:SigningKey` | Signs access tokens. Base64, at least 32 random bytes. If empty, a new one is made at each start, so everyone has to sign in again. Never commit one |
| `Auth:SignInAttemptsPerMinute` | Sign-in attempts allowed from one address. Default 10 |
| `RequestsPerMinute` | Requests allowed for each user, or for each address before signing in. Default 600 |
| `DevelopmentAccounts` | The two accounts above |
