# Security

## Identity

- `ApplicationUser : IdentityUser<Guid>`, `ApplicationRole : IdentityRole<Guid>`.
- `ApplicationUser` adds `DisplayName`, `IsActive` and `CreatedAtUtc`. Identity internals
  (password hash, security stamp, concurrency stamp) never leave the Infrastructure project.
- Registered with `AddIdentityCore(...).AddRoles<ApplicationRole>().AddEntityFrameworkStores<ZabanLabDbContext>()`
  plus `AddSignInManager()` and default token providers.
- Password policy: at least 12 characters, upper case, lower case, digit and symbol.
  The registration validator mirrors this policy so the caller gets a clear message.
- Lockout: 5 failed attempts, 15 minutes (`CheckPasswordSignInAsync(..., lockoutOnFailure: true)`).
- Unique email is required. The email address is also the user name.
- Password hashing uses the ASP.NET Core Identity hasher. No custom or placeholder hashing.
- Deactivated accounts (`users.IsActive = false`) cannot log in and lose their refresh tokens.

## Registration

`POST /api/v1/auth/register` always assigns `Researcher`. The request body has no role field,
and the handler passes a hard-coded role list, so a caller cannot escalate. Duplicate email
addresses return 409; the message does not reveal other account data.

## Login

- One generic `401` answer for a wrong password, an unknown email, a locked account and a
  deactivated account: `"The email or password is incorrect."`
- An unknown email still runs a password hash verification against a decoy hash, so the
  response time does not tell an attacker whether the address exists.
- A successful login issues an access token and a refresh token.

## JWT access tokens

- Bearer tokens signed with HMAC-SHA256 through `Microsoft.IdentityModel.JsonWebTokens`.
- Claims: `sub`, `nameidentifier`, `name`, `unique_name`, `jti`, optional `email`, and one
  `role` claim per role.
- Validation: issuer, audience, lifetime, signature. Clock skew 30 seconds.
- `MapInboundClaims = false`; claim types are explicit (`ClaimTypes.Name`, `ClaimTypes.Role`).
- Access token lifetime: 60 minutes (`Jwt:AccessTokenLifetimeMinutes`).
- `401` and `403` responses use the same JSON error contract as the exception middleware.

### Signing key rules

- `Jwt:SigningKey` (`Jwt__SigningKey`) is required outside Development and Testing and must
  have at least 32 characters, otherwise startup fails.
- In Development and Testing, a random ephemeral key is generated when the key is missing.
  Tokens stop working after a restart. This avoids a committed secret.
- Get a production key:

```powershell
[Convert]::ToBase64String((1..48 | ForEach-Object { Get-Random -Maximum 256 }))
```

## Refresh tokens

- The raw token is 64 random bytes, Base64Url encoded. The client receives it once.
- Only `SHA256(rawToken)` as lower-case hex is stored, in `refresh_tokens.TokenHash`
  (unique index). A database leak does not yield usable tokens.
- A refresh token belongs to one user (`UserId`, foreign key, `ON DELETE CASCADE`) and stores
  the client address and the creation and expiry times.
- Lifetime: 14 days (`Jwt:RefreshTokenLifetimeDays`).
- Rotation: `POST /api/v1/auth/refresh` revokes the presented token and inserts a new one in
  one transaction. The new `TokenHash` is recorded in `ReplacedByTokenHash`, so a token family
  can be followed.
- Concurrency: rotation runs `UPDATE ... WHERE TokenHash = @hash AND UserId = @userId
  AND RevokedAtUtc IS NULL AND ExpiresAtUtc > @now` and requires exactly one affected row,
  inside the EF Core execution strategy. Two simultaneous refresh calls cannot both succeed,
  and a token that expires between the read and the update cannot be rotated.
- Reuse detection: a revoked token that is presented again revokes **every** active token of
  that user and returns `401`. The victim and the thief must both sign in again.
- Expired tokens, tokens of deactivated users and unknown tokens all return the same `401`.
- Logout revokes the presented token only when it belongs to the authenticated caller.
  Another user's token stays valid. It always returns `204`, so a caller learns nothing.
- Changing the roles of a user revokes that user's refresh tokens, so the client must sign in
  again and receives the new roles.

## Authorization

Role policies (`ZabanLab.Infrastructure.AuthorizationPolicies`):

| Policy              | Rule                                                 |
|---------------------|------------------------------------------------------|
| `AdministratorOnly` | authenticated + role `Administrator`                 |
| `ResearcherOnly`    | authenticated + role `Researcher` or `Administrator` |
| `ReviewerOnly`      | authenticated + role `Reviewer`                      |

Resource-level rules (`ZabanLab.Domain.Modules.Projects.ProjectAccessRules`), enforced inside
the Application handlers, not only in the route.

### Project roles and permissions

| Permission | Admin | Owner | Collaborator | Project Reviewer member | Viewer member | Global Reviewer, not member | Researcher, not member |
|---|---|---|---|---|---|---|---|
| View project | yes | yes | yes | yes | yes | yes | no (403) |
| Edit content | yes | yes (editable states) | yes (editable states) | no | no | no | no |
| Soft delete | yes | yes | no | no | no | no | no |
| Manage lifecycle / status | yes | yes | no | no | no | no | no |
| Submit / withdraw review | yes | yes | no | no | no | no | no |
| List members | yes | yes | yes | yes | yes | no | no |
| Add / change / remove members | yes | yes | no | no | no | no | no |
| List reviews | all rounds | all rounds | no | own only | no | no | no |
| Submit review decision | assigned reviewer only | no | no | assigned + eligible only | no | no | no |
| View activity | yes | yes | yes | yes | yes | no | no |
| View deleted project | admin audit paths | no (404) | no | no | no | no | no |
| `includeDeleted=true` on project reviews/activity | yes | no (403) | no | no | no | no | no |
| `GET /projects/deleted` | yes | no | no | no | no | no | no |

### Collaboration safeguards

- Membership role must match the target account's current global role in the identity store:
  `Collaborator` needs global `Researcher` or `Administrator`, `Reviewer` needs global
  `Reviewer`, `Viewer` needs any active account. The owner role cannot be assigned.
- The owner membership row is immutable and the project owner cannot be removed.
- A caller cannot add or change themselves to the project `Reviewer` role.
- A `Reviewer` member with a `Pending` review in the current round cannot be removed or
  demoted (409). Archived projects reject membership changes (409).
- `submit-for-review` checks every project `Reviewer` member against the identity store:
  account exists, is active and still holds the global `Reviewer` role. No eligible reviewer
  means HTTP 400 with detail key `Reviewers`.
- Review decisions re-check the assigned reviewer against the identity store. An
  `Administrator` needs the global `Reviewer` role, project `Reviewer` membership and the
  specific assignment; administrator status alone cannot approve or request changes.
- Review statuses are reachable only through the workflow endpoints. `PUT /projects/{id}`
  accepts only `Draft`, `Active` and `Archived`.
- Project content is read-only while `UnderReview`, `Approved` or `Archived`.
- Membership changes, withdrawal, submission and decisions run in one transaction with a
  PostgreSQL row lock on the project (`SELECT ... FOR UPDATE`). Concurrent submission attempts
  produce one success and one 409; membership changes cannot race reviewer assignment.
- Review round numbers increase monotonically per project via the locked project update.
  Round history stays readable, including `Cancelled` and `ChangesRequested` rows.
- A soft-deleted project is hidden from normal endpoints (404/absent from lists). Only
  administrator audit routes can read its reviews and activity.

User management rules, enforced in the handlers:

- `GET /users` and role or status changes require the `Administrator` role.
- An administrator cannot change their own roles, so self-promotion and self-lockout are
  impossible.
- An administrator cannot deactivate their own account.
- The last active administrator cannot lose the `Administrator` role.
- A researcher can read and update only their own profile.

## Rate limiting

- Global: 120 requests per 60 seconds per client address (fixed window).
- Authentication policy (`auth`): 10 requests per 60 seconds per client address, applied to
  register, login and refresh.
- Rejected requests get HTTP 429 and a `Retry-After` header.
- Configuration: `RateLimiting:PermitLimit`, `RateLimiting:WindowSeconds`,
  `RateLimiting:AuthPermitLimit`, `RateLimiting:AuthWindowSeconds`.

## CORS

`Cors:AllowedOrigins` is an explicit allow-list. An empty list means no browser origin is
allowed, which is the default outside Development.

## Secrets

| Secret                     | Source                                        |
|----------------------------|-----------------------------------------------|
| Database connection string | `ConnectionStrings__Default` or user secrets  |
| JWT signing key            | `Jwt__SigningKey` or user secrets             |
| Test database connection   | `ZABANLAB_TEST_POSTGRES` or user secret `ConnectionStrings:Tests` |
| AI service API key         | `AiService__ApiKey` (when the service needs it) |

No credential is stored in a tracked file. `appsettings.Development.json` has no connection
string; the local value lives in the .NET user secret store, which is outside the repository.

## Error responses

Unhandled exceptions never reveal stack traces. The middleware returns a stable contract with
an error code, a message, an error type and a trace ID. In Development, only the exception
type name is added for 5xx responses.

## Known gaps (by design, to add with features)

- No email confirmation and no password reset endpoint.
- No multi-factor authentication.
- No API key issuing endpoint; the entity and storage rules exist.
- Access tokens stay valid until they expire (60 minutes). A deactivated user therefore keeps
  a valid access token for at most one hour; refresh tokens are revoked immediately. Review
  decisions and membership role validation use the identity store, so they reject a stale
  role immediately.
- Soft-deleted projects keep their history and personal data until a future purge policy or
  restore feature is added. Phase 3 has no purge or restore endpoint.
