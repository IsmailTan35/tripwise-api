# Authentication and authorization

## The problem

The API has to be stateless: every request must carry its own identity, and the server must not keep sessions in
memory. At the same time the following are also required:

1. The damage a stolen token can do must be limited.
2. The user must not have to type a password every 15 minutes.
3. A session must be closable at any moment (logout, disabling the account, suspected theft).
4. "May this role enter this endpoint" and "may this user touch **this company's** record" are separate questions;
   both must be answered.

## Why two tokens

With a single JWT, items 1 and 2 pull in opposite directions: if the lifetime is short the user keeps logging in, if
it is long a stolen token stays valid for a long time. A JWT is validated by its signature, without a database
lookup; that makes it fast but also **impossible to revoke**.

| | Access token | Refresh token |
|---|---|---|
| Format | JWT (HS256), carrying `sub`, `email`, `name`, `role`, `company_id` | Meaningless random string (256 bits) |
| Lifetime | 15 minutes (`Jwt:AccessTokenMinutes`) | 14 days (`Jwt:RefreshTokenDays`) |
| Where it is sent | On every request (`Authorization: Bearer`) | Only to `/api/auth/refresh` and `/api/auth/logout` |
| Validation | Signature + expiry; no database | The database, every time |
| Revocation | Not possible; valid until it expires | Immediate |

So the token that travels often is short-lived and fast, and the long-lived token travels rarely and can be revoked.
The cost: the access token held by a user whose account was disabled keeps working for at most 15 more minutes.
The way to bring that to zero is to check the database, or a deny list in Redis, on every request; then the JWT's
"no database lookup" benefit is gone. Here 15 minutes was accepted; `GET /api/auth/me` and refresh, on the other
hand, do check the database and reject immediately.

## Rotation and reuse detection

**Rotation:** a refresh token is single-use. `/api/auth/refresh` revokes the old one, issues a new one and records
on the old one "this is what replaced it" (`ReplacedByTokenId`). The value of a stolen token therefore lasts only
until the next refresh.

**Reuse detection:** rotation alone is not enough; if the attacker uses the token *before* the legitimate user, the
attacker gets the new pair. But in that case the same token arrives twice, and the server can see that:

```
Login            → R1
Attacker copies R1
User      R1 →  R2   (R1: revoked, replaced by R2)
Attacker  R1 →  401  and ALL of the user's tokens are revoked (including R2)
User      R2 →  401  → logs in again; the attacker is left with nothing valid
```

There is no way to know which one is the attacker (the order could be the other way round), so both are thrown out.
The cost to the user is logging in one more time.

Details:

- **The reason for revocation is distinguished.** If `ReplacedByTokenId` is set, the token was consumed by a
  refresh; seeing it again is an alarm. If it is empty, the token was revoked by logout; it is simply rejected and
  the other sessions stay open.
- **Concurrency.** If "read, check whether it is active, revoke" were three steps, two parallel requests arriving
  with the same token could both see "active" and both get a new pair. Consuming is a single statement:
  `UPDATE RefreshTokens SET RevokedAt=..., ReplacedByTokenId=... WHERE Id=@id AND RevokedAt IS NULL`. Only one of
  them updates the row; the request whose affected row count is 0 is treated as reuse.
- **Scope.** Because the schema has no "token family" column, on reuse it is not just that chain but **all** of the
  user's sessions that are closed. It is a superset of the chain; stricter, and a single query. If only the affected
  device should be closed, a `FamilyId` is added to the `RefreshTokens` table.
- **Known cost.** A legitimate client that refreshes the same token from two tabs at the same moment is thrown out
  too. The web client prevents this with single-flight (`refreshInFlight` in `lib/api/client.ts`, in the web client
  repository).

## Where the token is stored

**On the server:** not the refresh token itself but its **SHA-256 hash** (`RefreshTokens.TokenHash`, unique index).
Even if the database leaks, the tokens cannot be recovered from the hashes. A slow, salted hash as used for
passwords (PBKDF2) is not needed: those protect *guessable* input; here the input is 256 random bits, and a plain
hash makes it possible to find the token with a single query. Passwords, for their part, are stored with Identity's
`PasswordHasher` (PBKDF2, a salt per user).

**On the client:** there are two options and both have a weak side.

| Location | Weakness | Note |
|---|---|---|
| `localStorage` (the web client's current choice) | XSS: a script injected into the page reads the token | Rotation + reuse detection limit the damage |
| `HttpOnly` + `Secure` + `SameSite` cookie | CSRF (largely closed by SameSite) | A script cannot read it; preferred in production |

The API returns the token in the response body; to move to a cookie, only the `refresh`/`logout` endpoints need to
read the token from the cookie, the service does not change.

## Login: which information does not leak

- **An unknown e-mail, a wrong password and a locked account get the same response** (401,
  `auth.invalid_credentials`, the same text). A separate "locked" error would leak two things: that the e-mail is
  registered, and (if the correct password is tried during the lockout) that the password is correct; the second
  one makes the lockout pointless. While the lockout lasts the password is never checked.
- **Timing does not leak either.** A password hash is computed for an unknown e-mail too; otherwise the "no such
  user" response comes back noticeably faster (timing attack).
- **A disabled account** is revealed only to someone who knows the correct password (403, `auth.account_disabled`).
- **Registration** has to say that the e-mail is taken (409); the rate limit protects this against bulk probing.

Lockout (Identity): 5 minutes after 5 consecutive failed logins. Rate limit (ASP.NET Core rate limiting): 10
requests per minute per IP and endpoint for login, register and refresh; beyond that, 429 + `Retry-After`. The two
stop different attacks: the lockout stops many attempts on one account, the rate limit stops a few attempts on many
accounts (password spraying).

## 401 versus 403

| Code | Meaning | What the client does | Example |
|---|---|---|---|
| 401 Unauthorized | **Who you are is unknown**: no token, expired token, invalid signature | Refreshes the token or redirects to login | `GET /api/admin/users` without a token |
| 403 Forbidden | **Who you are is known, you lack permission**; logging in again changes nothing | Tells the user "you are not authorized" | `GET /api/admin/users` with a passenger token |

ASP.NET makes this distinction itself: when a policy fails it produces `Challenge` (401) if the user is not
authenticated and `Forbid` (403) if they are. For errors returned from a service the same distinction is made with
`ErrorType.Unauthorized` / `ErrorType.Forbidden`.

## How company scope is enforced

The role check is the gate, and it is not enough: the `CompanyAdmin` role says "may enter the company management
endpoints", it does not say **which** company's records may be touched. If the role check were all there was,
Poyraz's administrator could edit Ege Yıldızı's bus by changing the id in the route (IDOR / broken object level
authorization, the first item on the OWASP API list).

The company id is read from the database at login and written into the token as the `company_id` claim; it is never
taken from a field the client sends. The rule lives in one place (`ICurrentUser.CanManageCompany`: an Admin manages
all of them, a CompanyAdmin only their own company) and is used in three forms:

```csharp
// 1. If the company id is in the route: a single line. Route, for example: api/admin/companies/{companyId:guid}/buses
[Authorize(Policy = CompanyScope.PolicyName)]

// 2. If the resource has to be loaded first (the route has the bus id, its company is in the database): in the service
var scope = currentUser.EnsureCanManageCompany(bus.CompanyId);
if (scope.IsFailure) return scope.Error;          // 403 company.forbidden

// 3. In lists and reports: a CompanyAdmin is pinned to their own company
var filter = currentUser.ResolveCompanyFilter(query.CompanyId);
if (filter.IsFailure) return filter.Error;
if (filter.Value is { } companyId) trips = trips.Where(t => t.CompanyId == companyId);
```

The first one is ASP.NET's **resource-based authorization** (requirement + handler): a role policy looks only at
the user, the handler evaluates the user and the resource together. If the policy is put on an endpoint that has no
`companyId` in its route, it does not allow the request, it denies it (fail closed). None of today's admin endpoints
carries the company id in its route, so the production code uses forms 2 and 3; the policy is registered and is
exercised by a probe controller in the integration tests.

When a role or a company link changes, the old access token still carries the old claims; the new one arrives at
the next refresh at the latest, because refresh reads the roles from the database, not from the token.

## Where it is in the code

| What | File |
|---|---|
| Endpoints | `src/TripWise.Api/Controllers/AuthController.cs`, `Controllers/Admin/UsersController.cs` |
| Login, register, refresh flow | `src/TripWise.Infrastructure/Auth/AuthService.cs` |
| Token table operations (the single-statement consume) | `src/TripWise.Infrastructure/Auth/RefreshTokenStore.cs` |
| JWT generation | `src/TripWise.Infrastructure/Auth/JwtAccessTokenGenerator.cs` |
| JWT validation and role policies (part of the project skeleton) | `src/TripWise.Api/Installers/AuthenticationInstaller.cs` |
| Refresh token generation and hashing | `src/TripWise.Application/Features/Auth/RefreshTokenValue.cs` |
| Password rules, lockout thresholds | `src/TripWise.Infrastructure/Identity/IdentityInstaller.cs` |
| Disabled account (indefinite lock) | `src/TripWise.Infrastructure/Identity/AccountStatus.cs` |
| Company scope helpers | `src/TripWise.Application/Common/Security/CompanyScope.cs` |
| Company scope policy | `src/TripWise.Api/Common/Security/CompanyScopeAuthorizationHandler.cs`, `Installers/CompanyScopeInstaller.cs` |
| Rate limit | `src/TripWise.Api/Common/RateLimiting/`, `Installers/RateLimitingInstaller.cs` |
| User management | `src/TripWise.Infrastructure/Users/UserAdminService.cs` |

The auth service lives in Infrastructure, not in Application, because `UserManager<ApplicationUser>` is an
infrastructure library; Application only knows the `IAuthService` interface.

## Which test proves it

The integration tests run against a real SQL Server, without a fake authentication scheme
(`tests/TripWise.IntegrationTests/`).

| Claim | Test |
|---|---|
| Register → login → `me` | `AuthFlowTests.Register_then_login_then_me_returns_the_same_passenger` |
| A login error does not give the e-mail away | `AuthFlowTests.Wrong_password_and_unknown_email_get_the_identical_response` |
| Lockout after 5 failed logins; the correct password is rejected too | `AuthFlowTests.Account_locks_after_repeated_failures_and_rejects_even_the_correct_password` |
| Only the hash of the token is in the database | `AuthFlowTests.Refresh_token_is_stored_only_as_a_sha256_hash` |
| Refresh cycle and chain | `RefreshTokenTests.Refresh_cycle_can_continue_with_each_new_token` |
| Reusing an old token revokes the chain | `RefreshTokenTests.Reusing_an_old_refresh_token_revokes_the_whole_chain` |
| Of 8 parallel refreshes only 1 succeeds | `RefreshTokenTests.Parallel_refreshes_with_the_same_token_succeed_at_most_once` |
| Refresh is rejected after logout | `RefreshTokenTests.Refresh_after_logout_is_rejected_and_logout_is_idempotent` |
| 401 versus 403 | `AuthorizationTests.Role_protected_endpoint_distinguishes_401_from_403` |
| A CompanyAdmin cannot reach another company (route policy, service helper, imperative `IAuthorizationService` check) | `AuthorizationTests.Company_admin_reaches_own_company_but_not_another_companys_resource` |
| The list/report filter pins a CompanyAdmin to their own company | `AuthorizationTests.Company_filter_pins_company_admin_to_own_company` |
| A disabled account cannot log in, its session is closed | `UserAdminTests.Disabled_account_cannot_log_in_or_refresh_until_enabled_again` |
| The rate limit returns 429 | `RateLimitTests.Login_register_and_refresh_are_limited_per_endpoint_and_return_429_problem_details` |
| The JWT passes the API's validation parameters | `tests/TripWise.UnitTests/Auth/JwtAccessTokenGeneratorTests` |

## What may be asked in the interview

- **Why is the refresh token not a JWT too?** To be revocable it is looked up in the database anyway; carrying
  information inside it has no benefit, and it is better that there is nothing to read if it leaks.
- **Why HS256?** The same application issues and validates the token. If other services were to validate it as
  well, RS256/ES256 would be used and only the public key shared.
- **When does a role change take effect?** After the access token's lifetime at the latest (15 min); refresh reads
  the roles from the database.
- **Why does logout not revoke the access token?** It cannot; a JWT is stateless. The client deletes it, the
  refresh token is revoked on the server, and the access token ends by itself shortly afterwards.
- **Why is an account disabled instead of deleted?** Reservation and payment records are tied to the user.
