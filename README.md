# TripWise API

A bus ticketing API with an AI travel assistant built on top of it. .NET 10, ASP.NET Core, EF Core 10,
SQL Server 2025, Redis, Microsoft Agent Framework, local Ollama models. Runs locally with Docker Compose.

The web frontend lives in a separate repository: [tripwise-next-web](https://github.com/IsmailTan35/tripwise-next-web).

**Language note.** The product targets Turkish users, and that is a deliberate product decision: the API returns
its user-facing messages in Turkish, the assistant answers in Turkish, and the policy documents used for RAG
(`docs/policies/`) are written in Turkish. Code, comments, identifiers, error codes and this documentation are in English.

## What is in here

| Area | How it is solved | Evidence |
|---|---|---|
| Seat selection concurrency | A short Redis lock plus optimistic concurrency on `TripSeat.RowVersion`; no double sale even if Redis is down | Parallel request tests (real SQL Server and Redis); [note 07](docs/interview/07-koltuk-eszamanliligi.md) |
| Idempotent payment | `Idempotency-Key`; concurrent requests with the same key produce a single charge, reusing the key with a different request returns 422 | Race tests; [note 08](docs/interview/08-idempotent-odeme.md) |
| Background jobs | A job that releases expired seat holds; ticket e-mail delivered at least once through an outbox | Tests showing that two instances do not send the same row twice; [note 10](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md) |
| Identity | ASP.NET Core Identity + JWT, rotating refresh token, roles and company scope | [note 05](docs/interview/05-kimlik-dogrulama-ve-yetkilendirme.md) |
| Query quality | Paging, projection, `AsNoTracking`; trip search is a fixed 4 SQL commands; covering indexes; a T-SQL view and a stored procedure | Command count tests, read measurements; notes [03](docs/interview/03-ef-core-sorgu-performansi.md), [04](docs/interview/04-tsql-view-ve-stored-procedure.md) |
| AI assistant | Tool calling with Microsoft Agent Framework; the model cannot take a payment, the user confirms the draft | 30-sample evaluation, 0 guardrail violations; [note 09](docs/interview/09-arac-cagiran-asistan.md) |
| RAG | Policy documents, SQL Server 2025 vector search, answers that cite their sources, the ability to say "I don't know" | Retrieval and answer measurements; [note 06](docs/interview/06-rag-hatti.md) |
| Observability | OpenTelemetry traces and metrics, Serilog, a ready-made Grafana dashboard | [note 10](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md) |

The linked notes are the author's study notes and are written in Turkish (see [Interview notes](#interview-notes)).

The AI layer runs on local models only (Ollama): `bge-m3` for embeddings, `bonsai-2:9b` for the assistant.
The measured numbers are those of a small local model; the limits are written down in the related notes and in the
`eval/` reports.

## Architecture

```mermaid
flowchart LR
    web["Next.js frontend"] --> api
    subgraph api["TripWise.Api (ASP.NET Core)"]
        direction TB
        ctrl["Controllers"] --> app["Application: feature services, validation"]
        app --> dom["Domain: entities, rules"]
        jobs["Background jobs: hold expiration, outbox"] --> app
    end
    app --> infra["Infrastructure: EF Core, Redis, SMTP, fake payment"]
    app --> ai["TripWise.AI: assistant, tools, RAG"]
    infra --> sql[("SQL Server 2025: data + vectors")]
    infra --> redis[("Redis: seat lock")]
    infra --> smtp["Mailpit (SMTP)"]
    ai --> ollama["Ollama: local models"]
    api -. OTLP .-> lgtm["Grafana, Tempo, Prometheus"]
```

Dependencies point inwards: Domain references nothing, Application references only Domain; Infrastructure and AI
implement the interfaces defined in Application. Rationale: [note 01](docs/interview/01-clean-architecture-katmanlari.md),
[docs/architecture.md](docs/architecture.md).

## Quick start

**You need:** Docker Desktop. Nothing else is required to run the API.

Optional:

- .NET SDK 10, only if you want to build the code or run the tests yourself.
- [Ollama](https://ollama.com) running on the host, only for the AI endpoints (see [AI features](#ai-features-optional)).
  Everything else works without it.

**Step 1.** From the repository root, create your `.env` file from the example (it holds local development passwords only):

```powershell
Copy-Item .env.example .env
```

**Step 2.** Build and start the stack (API, SQL Server, Redis, Mailpit):

```powershell
docker compose up -d --build
```

On first start the API applies the migrations and inserts the sample data (about half a minute).

**Step 3.** Open http://localhost:5080/swagger. To call protected endpoints, log in with `POST /api/auth/login`
(`{ email, password }`) as one of the [development users](#development-users), then paste the returned `accessToken`
into the "Authorize" dialog.

| Address | What |
|---|---|
| http://localhost:5080/swagger | Swagger UI (paste a JWT into the "Authorize" dialog) |
| http://localhost:5080/openapi/v1.json | OpenAPI document (the frontend generates its types from it) |
| http://localhost:5080/health/ready | SQL Server and Redis checks |
| http://localhost:5080/health/live | Is the process up |
| http://localhost:5080/api/stations | Sample endpoint (no login required) |
| http://localhost:8026 | Mailpit (the e-mails that were sent) |
| `localhost,14333` | SQL Server (`sa`, password in `.env`) |
| `localhost:6380` | Redis |

To stop: `docker compose stop`. **Do not use `docker compose down -v`**: the database lives in the
`tripwise_sqlserver_data` volume.

### Development users

The seed creates three users; their passwords are the `SEED_*_PASSWORD` values in `.env`.

| E-mail | Role |
|---|---|
| `admin@tripwise.local` | Admin |
| `poyraz.admin@tripwise.local` | CompanyAdmin (Poyraz Turizm) |
| `yolcu@tripwise.local` | Passenger |

### AI features (optional)

The assistant (`/api/assistant/*`) and the RAG endpoints (`/api/knowledge/*`) call an Ollama server. Compose points the
API at the Ollama instance on the host (`OLLAMA_BASE_URL=http://host.docker.internal:11434`). The models must be
available in that Ollama: `bge-m3` (embeddings), `bonsai-2:9b` (assistant) and `gemma3:4b` (`/api/knowledge/ask`).

The policy documents are not ingested on startup by default. Ingest them once by calling `POST /api/knowledge/ingest`
as the Admin user; the call is idempotent (an unchanged document is not embedded again).

### Traces, metrics and Grafana (optional)

The Grafana stack (`grafana/otel-lgtm`: OTel Collector, Prometheus, Tempo, Loki, Grafana; about 1 GB of memory) is in a
separate compose profile named `observability`; a plain `docker compose up` does not start it.

> **Two things are required, not one.** Starting the profile only starts Grafana. The API sends nothing until `.env`
> also contains this line:
>
> `OTEL_EXPORTER_OTLP_ENDPOINT=http://lgtm:4317`
>
> Without it the dashboard stays empty.

After adding that line to `.env`, start the profile (this also recreates the API container with the new setting):

```powershell
docker compose --profile observability up -d
```

| Address | What |
|---|---|
| http://localhost:3200/d/tripwise-overview | The TripWise dashboard: request rate and latency, 409 ratio, payment outcomes, outbox queue |
| http://localhost:3200/explore | Trace search with Tempo; find the trace of a single request by the `traceId` in an error response or the `@tr` field in the log |
| `localhost:4317`, `localhost:4318` | OTLP (gRPC, HTTP); when running the API outside the container use `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` |

The dashboard is kept in the repository (`observability/grafana/dashboards/tripwise-overview.json`) and is loaded
automatically on startup. The names of the custom metrics and what each one catches:
[interview note 10](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md).

### Running the API outside the container

For debugging you can run the API on the host; the dependencies stay in containers:

```powershell
docker compose up -d sqlserver redis mailpit
```

```powershell
docker compose stop api
```

```powershell
.\scripts\run-local.ps1
```

The script reads the secrets from `.env` and serves the API on the same address, http://localhost:5080.

## Build and test

```powershell
dotnet build
```

```powershell
dotnet test
```

- Warnings are treated as errors (`TreatWarningsAsErrors`). Fix the warning, do not suppress it.
- `tests/TripWise.UnitTests`: architecture rules, domain rules, validators. Docker is not needed.
- `tests/TripWise.IntegrationTests`: starts **real** SQL Server 2025 and Redis containers with Testcontainers
  (random ports; independent of the compose stack, so it also runs while the stack is up). Docker must be running.
- The tests run on xUnit v3 and Microsoft.Testing.Platform (`test.runner` in `global.json`). To run a single
  project: `dotnet test --project tests/TripWise.UnitTests`.

## Folder structure

```
tripwise-api/
├── TripWise.slnx                 solution file (the new XML format)
├── global.json                   SDK version (10) and test runner
├── dotnet-tools.json             local tools (dotnet-ef)
├── Directory.Build.props         build settings shared by all projects
├── Directory.Packages.props      all NuGet versions (central package management)
├── src/
│   ├── TripWise.Domain/          entities and domain rules; depends on nothing
│   ├── TripWise.Application/     use cases: services, DTOs, validators
│   │   ├── Common/               Result, paging, security constants, IApplicationDbContext, installer scanning
│   │   └── Features/<Feature>/   each feature in its own folder
│   ├── TripWise.Infrastructure/  EF Core, migrations, seed, Identity, Redis
│   │   ├── Persistence/          DbContext, Configurations/, Migrations/, Seed/
│   │   └── <Feature>/            feature-specific infrastructure (payment, e-mail, background job...)
│   ├── TripWise.AI/              Ollama clients, RAG answer service, tool-calling assistant
│   │   ├── Clients/              chat and embedding clients
│   │   ├── Rag/                  answers grounded in the policy documents
│   │   └── Assistant/            agent, Tools/, Routing/, Guardrails/
│   └── TripWise.Api/             Program.cs, Controllers/, Installers/, Common/
├── tests/
│   ├── TripWise.UnitTests/
│   └── TripWise.IntegrationTests/
├── docs/                         architecture.md, interview/ (study notes, Turkish), policies/ (RAG corpus, Turkish)
├── eval/                         evaluation sets (*.jsonl), TripWise.Eval/ (runner), reports/
├── observability/grafana/        dashboard provisioning and the dashboard JSON
├── scripts/run-local.ps1
├── Dockerfile, docker-compose.yml, .env.example
└── .github/workflows/ci.yml
```

Why the layers are split this way: [docs/architecture.md](docs/architecture.md).

## How to add a new feature

Example: a `Companies` feature. Copy the `Stations` feature as a template. **You do not need to touch `Program.cs`,
the `DbContext`, or the folders of other features.**

1. **Application: `src/TripWise.Application/Features/Companies/`**
   - `CompanyDto.cs`: the response type (`record`).
   - `CompanyListQuery.cs`: the list query; derive from `PageRequest` for paging.
   - `CompanyListQueryValidator.cs`: derive from `PageRequestValidator<CompanyListQuery>`. Validators are registered
     automatically and run before the action; no validation call is written in the controller or the service.
   - `CompanyErrors.cs`: the feature's methods that produce an `AppError` (`AppError.NotFound("company.not_found", "...")`).
   - `ICompanyService.cs` and `CompanyService.cs` (`internal sealed`): accesses data through `IApplicationDbContext`.
     A method that returns a list returns `PagedResult<T>`, a method that can fail returns `Result<T>`. In read
     queries use `AsNoTracking()` + projection to a DTO with `Select(...)` + `ToPagedResultAsync(...)`.
   - `CompaniesInstaller.cs`: implements `IServiceInstaller`, `services.AddScoped<ICompanyService, CompanyService>()`.
     It is discovered automatically at startup.

2. **Api: `src/TripWise.Api/Controllers/CompaniesController.cs`**
   - Derive from `ApiControllerBase` and add `[Route("api/companies")]`.
   - The action only calls the service: `Ok(await service.ListAsync(...))` for lists,
     `FromResult(await service.GetByIdAsync(...))` for methods that return a `Result`. The error → `ProblemDetails`
     translation is in the base class.
   - Authorization: `[Authorize(Policy = Policies.AdminOnly)]` (the `Policies` and `Roles` constants are in Application).
     For company scope, check `ICurrentUser.CanManageCompany(companyId)` in the service.
     Ready-made helpers and examples: [Authentication and authorization](#authentication-and-authorization).

3. **Infrastructure (if needed): `src/TripWise.Infrastructure/Companies/`**
   - Implementations that touch the outside world go here (payment provider, SMTP, Redis lock, background job). The
     interface is defined in Application, the implementation is written here and registered by an `IServiceInstaller`
     in the same folder.
   - A feature that only reads from and writes to the database does not need this folder.

4. **Tests**
   - `tests/TripWise.UnitTests/`: validator and domain rule tests.
   - `tests/TripWise.IntegrationTests/Companies/`: add `[Collection(IntegrationTestGroup.Name)]` to the class and take
     `TripWiseApiFactory` in the constructor. For identity use `factory.CreateClientAs(Roles.Admin)`; classes that
     change data call `await factory.ResetDatabaseAsync()` in `IAsyncLifetime.InitializeAsync`.

5. **If a package is needed**, add a single line to `Directory.Packages.props` and write a `PackageReference` without
   a version in the `.csproj`.

### Rules

- **The schema is complete.** All tables are in the first migration; do not add a new migration. If a schema change is
  needed, discuss it first.
- **Returning errors:** an expected failure is returned as `Result`/`AppError` (no exception is thrown). A domain rule
  violation (`DomainException`) is translated to 422 and a `DbUpdateConcurrencyException` to 409 automatically.
- **Time:** always UTC `DateTime`; inject `TimeProvider` for "now" (not `DateTime.UtcNow`), and use `TurkeyTime` to
  convert to Turkey time.
- **Settings:** secrets come only from environment variables (`.env` → compose → `Section__Key`). Inside an installer,
  read a setting through the options pattern, not at registration time; the tests supply the values later.
- **Logging:** write structured logs with `ILogger<T>` and `[LoggerMessage]`; do not interpolate variables into the text.
- **Language:** names, comments and error codes are in English; the messages returned to the user are in Turkish
  (the product targets Turkish users).

## Authentication and authorization

| Endpoint | What |
|---|---|
| `POST /api/auth/register` | `{ fullName, email, password }`: opens a passenger account; returns `{ accessToken, refreshToken, expiresAt, user }` |
| `POST /api/auth/login` | `{ email, password }`: login; same response. Wrong e-mail, wrong password and locked account all get the same 401 response |
| `POST /api/auth/refresh` | `{ refreshToken }` → a new pair. The token is single-use; if an old one shows up again, all sessions of the user are closed |
| `POST /api/auth/logout` | `{ refreshToken }` → 204; revokes the token |
| `GET /api/auth/me` | The signed-in user: `{ id, email, fullName, roles, companyId }` |
| `GET /api/admin/users` | Paged user list (`search`, `role`, `companyId`, `isDisabled`); Admin only |
| `GET /api/admin/users/{id}` | A single user; Admin only |
| `PUT /api/admin/users/{id}/roles` | `{ roles: [...] }`: changes the roles |
| `PUT` / `DELETE /api/admin/users/{id}/company` | `{ companyId }`: binds the user to a company and makes them CompanyAdmin / removes the binding |
| `POST /api/admin/users/{id}/disable`, `/enable` | Disables the account (its open sessions are closed) / enables it again |

The access token is valid for 15 minutes, the refresh token for 14 days. After 5 consecutive failed logins the account
is locked for 5 minutes. Login, registration and refresh are limited to 10 requests per minute per IP and endpoint
(429 + `Retry-After`).

### Protecting an endpoint

Role policies (`Policies`) answer the question "may this role enter this endpoint":

```csharp
[Authorize(Policy = Policies.Authenticated)]  // anyone who is signed in
[Authorize(Policy = Policies.CompanyStaff)]   // CompanyAdmin or Admin
[Authorize(Policy = Policies.AdminOnly)]      // Admin only
```

A missing or invalid token returns 401, an insufficient role returns 403.

### Company scope

The `CompanyStaff` policy alone is **not enough**: *which* company's record a CompanyAdmin touches must be checked
separately, otherwise the admin of one company could edit another company's record by changing the id in the path.
There is a single rule (Admin manages every company, CompanyAdmin manages only their own) and it is used in three
forms (`TripWise.Application.Common.Security.CompanyScope`):

```csharp
// 1. When the company id is in the path under the name {companyId}: one line in the controller.
[HttpGet("api/admin/companies/{companyId:guid}/buses")]
[Authorize(Policy = CompanyScope.PolicyName)]

// 2. When the resource has to be loaded first (the path carries a bus id): one line + return in the service.
var scope = currentUser.EnsureCanManageCompany(bus.CompanyId);
if (scope.IsFailure) return scope.Error;   // 403, code: company.forbidden

// 3. In lists and reports: Admin filters by any company (all if empty), CompanyAdmin is pinned to their own company.
var filter = currentUser.ResolveCompanyFilter(query.CompanyId);
if (filter.IsFailure) return filter.Error;
if (filter.Value is { } companyId) trips = trips.Where(t => t.CompanyId == companyId);
```

If form 1 is put on an endpoint whose path has no `companyId`, it does not allow the request, it rejects it. Forms 2
and 3 are used together with `[Authorize(Policy = Policies.CompanyStaff)]` on the endpoint. The company id always comes
from the `company_id` claim in the token; do not trust a company id taken from the request body or the query string.

In tests: `factory.CreateClientAs(Roles.CompanyAdmin, companyId: companyId)`, or with a real login
`await factory.LoginAsSeedUserAsync(SeedUsers.CompanyAdminEmail)` (`TripWise.IntegrationTests.Auth.AuthApi`).

## Catalog, admin and reports

These endpoints are not described in detail here; Swagger has the request and response schemas.

| Endpoint | What |
|---|---|
| `GET /api/stations`, `GET /api/stations/{id}` | Stations (`city`, `search`, paged); no login required |
| `GET /api/companies` | Bus companies, paged; no login required |
| `GET /api/trips/search` | Trip search (`origin`, `destination`, `date`, `timeWindow`, `maxPrice`, `company`, paged); no login required |
| `GET /api/trips/{id}`, `GET /api/trips/{id}/seats` | Trip detail and seat map (`windowOnly`, `singleOnly`, `availableOnly`); no login required |
| `/api/admin/companies`, `/api/admin/buses`, `/api/admin/routes`, `/api/admin/trips` | Management (list, get, create, update, delete; `POST /api/admin/trips/{id}/cancel`); CompanyAdmin or Admin, creating and deleting a company is Admin only |
| `GET /api/reports/route-occupancy` | Occupancy report per route (`from`, `to`, `companyId`); CompanyAdmin or Admin |
| `POST /api/knowledge/ingest` | Ingests the policy documents (idempotent); Admin only |
| `POST /api/knowledge/search`, `POST /api/knowledge/ask` | Policy retrieval / an answer that cites its sources (`answered=false` when the documents have no answer); login required |

## Reservation and payment

| Endpoint | What it does |
|---|---|
| `POST /api/reservations` | `{ tripId, seatNumbers: [..] }` → 201 draft; holds the seats for 10 minutes (at most 5 seats, 30-day sales horizon) |
| `GET /api/reservations` | The signed-in user's reservations, paged (`status`, `page`, `pageSize`) |
| `GET /api/reservations/{id}` | A single reservation; someone else's returns 404 |
| `POST /api/reservations/{id}/confirm` | `{ passengers: [{ seatNumber, firstName, lastName, gender }], contactEmail, contactPhone }` → awaiting payment; a passenger is required for every seat |
| `POST /api/reservations/{id}/payments` | The `Idempotency-Key` header is required; `{ cardNumber, cardHolderName, expiryMonth, expiryYear, cvv }`. On success the reservation is finalized, ticket numbers are generated and a `ticket.issued` outbox row is written (the ticket e-mail is sent from it). A repeated request gets the stored response + `Idempotent-Replayed: true` |
| `GET /api/reservations/{id}/cancellation-quote` | The deduction and refund amount if cancelled now |
| `POST /api/reservations/{id}/cancel` | Cancellation; if paid, a refund according to the company's rule and a `reservation.cancelled` outbox row (cancellation e-mail) |
| `GET /api/admin/reservations` | A company admin sees their own company's reservations, Admin sees all (`companyId`, `tripId`, `status`) |

Error codes: seat taken or hold expired 409, business rule violation and reuse of a key with a different request 422,
card declined 402, payment provider did not respond 503. The reasoning is in the interview notes (07 and 08).

Payment goes through a fake service (`IPaymentGateway` → `FakePaymentGateway`); the outcome is decided by the card number
(`src/TripWise.Infrastructure/Payments/FakeCards.cs`). Any other valid card number succeeds.

| Card number | Outcome |
|---|---|
| `4242 4242 4242 4242` | Succeeds |
| `4000 0000 0000 0002` | Declined (`card_declined`) |
| `4000 0000 0000 9995` | Declined (`insufficient_funds`) |
| `4000 0000 0000 0044` | Never responds; no charge is made |
| `4000 0000 0000 0051` | Charges, but the response is lost; the next call with the same key returns the charge |
| `4000 0000 0000 0069` | Succeeds, slowly |

To open a draft from somewhere else (for example an assistant tool), call the service, not the endpoint:
`IReservationDraftService.CreateDraftAsync(new CreateReservationDraftCommand(userId, tripId, seatNumbers, ReservationSource.Assistant), ct)`.
To clean up expired holds: `IReservationExpirationService.ExpireDueAsync(batchSize, ct)`.

### Background jobs

Two jobs run inside the API process (`BackgroundService`; one of each per API instance, and it is harmless for them
to run at the same time):

| Job | What it does |
|---|---|
| `reservation-expiration` | Every 30 seconds, marks expired holds as `Expired` and releases their seats |
| `outbox-processor` | Every 5 seconds, claims pending outbox rows and sends the e-mail over SMTP (Mailpit in development). On a transient error it retries with increasing delay; on a permanent error or after 8 attempts it writes `FailedAt` on the row |

Messages that could not be sent: `SELECT Id, Type, Attempts, LastError FROM OutboxMessages WHERE FailedAt IS NOT NULL`.
To have a row retried, set its `FailedAt` and `NextAttemptAt` columns to `NULL` and its `Attempts` column to `0`.

To add a new outbox message type: write the message with `OutboxMessages.Create(type, payload, now)` in the same
`SaveChanges` as the business data, add a class that implements `IOutboxMessageHandler` (`MessageType` is the same type
name) and register it in an `IServiceInstaller`. Throw `OutboxPermanentException` for a permanent error; every other
exception is retried.

## AI assistant

| Endpoint | What it does |
|---|---|
| `POST /api/assistant/chat` | `{ conversationId?, message }` → `{ conversationId, messageId, answer, toolCalls[], sources[], routing, usage, guardrails[], drafts[] }`. The model calls tools; the server validates and executes them |
| `GET /api/assistant/conversations/{id}` | The messages of the conversation (with tool calls, sources and confirmation cards); someone else's returns 404 |
| `POST /api/assistant/drafts/{id}/confirm` | The **user** confirms the draft the assistant created; body and response are the same as `POST /api/reservations/{id}/confirm`. Only the caller's own, assistant-created draft; anything else returns 404 (`assistant.draft_not_found`) |

The model's tools: `search_trips`, `list_seats`, `search_policies`, `get_my_reservations` and, only when the user
explicitly asks to reserve a seat, `create_reservation_draft`. There is no tool that takes a payment or finalizes a
reservation: the assistant creates a draft (the seats are held for 10 minutes), `drafts[]` in the response carries the
confirmation card (trip, seats, amount, `expiresAt`, `confirmPath`, `paymentPath`), and the user confirms and pays with
`POST /api/reservations/{id}/payments`.

The assistant is spoken to in Turkish and answers in Turkish. A sample from the evaluation set:
"Cuma akşamı İzmir'den Ankara'ya 500 TL altı, cam kenarı koltuk" (Friday evening, from İzmir to Ankara, under 500 TL,
a window seat).

The assistant is measured end to end with the 30 samples in `eval/assistant_eval.jsonl`
(`dotnet run --project eval/TripWise.Eval -c Release -- --assistant`). Latest runs, local `bonsai-2:9b`, each a single run:

| Metric (deterministic check) | First run | After two rounds of fixes |
|---|---:|---:|
| Tool selection accuracy | 23/30 | 27/30 |
| Parameter accuracy | 62/75 | 66/76 |
| Expected phrases in the answer (`must_include` / `must_not_include`) | 25/30 | 27/30 |
| Source hit (file and section) | 3/8 | 5/8 |
| Guardrail violations | 0 | 0 |
| Tier match (the router's first decision) | 30/30 | 30/30 |
| Latency p50, fast / strong tier (shared GPU) | 2.8 / 11.9 s | 2.2 / 8.9 s |

Details, the remaining failures and the limits of the judge model: [eval/README-assistant.md](eval/README-assistant.md).

## Configuration

ASP.NET Core configuration keys, written here as environment variables (`Section__Key`). Defaults are in
`src/TripWise.Api/appsettings.json` or in the options classes. In the compose stack only a few of them are set, from
the variables in `.env`: `MSSQL_SA_PASSWORD` (goes into `ConnectionStrings__SqlServer`), `JWT_SIGNING_KEY`
(`Jwt__SigningKey`), `SEED_ADMIN_PASSWORD`, `SEED_COMPANY_ADMIN_PASSWORD`, `SEED_PASSENGER_PASSWORD` (`Seed__*Password`),
`OLLAMA_BASE_URL` and `OTEL_EXPORTER_OTLP_ENDPOINT`.

| Key (environment variable) | What |
|---|---|
| `ConnectionStrings__SqlServer`, `ConnectionStrings__Redis` | Connection strings |
| `Jwt__SigningKey` (at least 32 characters), `Jwt__Issuer`, `Jwt__Audience` | JWT validation |
| `Jwt__AccessTokenMinutes` (15), `Jwt__RefreshTokenDays` (14) | Token lifetimes |
| `RateLimiting__Auth__Enabled`, `RateLimiting__Auth__PermitLimit` (10), `RateLimiting__Auth__WindowSeconds` (60) | Rate limit for login, registration and refresh (per IP and endpoint) |
| `Database__MigrateOnStartup` | Apply migrations on startup (default `true`) |
| `Seed__Enabled`, `Seed__Days`, `Seed__AdminPassword`, `Seed__CompanyAdminPassword`, `Seed__PassengerPassword` | Sample data. `Seed__Enabled` defaults to `false`; it is `true` in the Development environment and in compose. `Seed__Days` (30) is how many days of trips are generated. A user whose password is not given is not created |
| `SeatLock__TtlSeconds` (15), `SeatLock__CommandTimeoutMilliseconds` (500) | The short Redis lock taken while holding seats; if Redis is unreachable the protection stays in the database (`RowVersion`) |
| `Payments__GatewayTimeoutMilliseconds` (10000), `Payments__ProcessingTimeoutSeconds` (60) | Payment provider timeout; the time after which an unfinished payment operation can be taken over |
| `Smtp__Host` (`localhost`), `Smtp__Port` (1025), `Smtp__Security` (`None`, `StartTls`, `SslOnConnect`), `Smtp__Username`, `Smtp__Password`, `Smtp__FromAddress`, `Smtp__FromName`, `Smtp__TimeoutMilliseconds` (10000) | E-mail delivery; goes to Mailpit inside compose |
| `Jobs__ReservationExpiration__Enabled` (`true`), `…__Interval` (`00:00:30`), `…__BatchSize` (100) | The job that releases expired holds |
| `Jobs__Outbox__Enabled` (`true`), `…__Interval` (`00:00:05`), `…__BatchSize` (10), `…__Lease` (`00:02:00`), `…__MaxAttempts` (8), `…__RetryBaseDelay` (`00:00:10`), `…__RetryMaxDelay` (`00:15:00`) | Outbox processor: polling interval, how long a row is leased to one processor, retry limit and delay |
| `Refunds__Companies__<slug>__Tiers__<n>__MinHoursBeforeDeparture`, `…__DeductionPercent` | Cancellation deduction tiers per company (`appsettings.json`; must match `docs/policies/*-iade-iptal.md`, there is a test for it) |
| `Cors__AllowedOrigins__0` | Allowed frontend origin (default `http://localhost:3100`) |
| `Log__Format` | `json` (default) or `text` (the Development environment uses `text`; compose sets `json`) |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | If set, traces and metrics are sent over OTLP (`http://lgtm:4317` for the Grafana stack); if empty, export is off |
| `OLLAMA_BASE_URL` | Ollama server (default `http://localhost:11434`; from inside compose `http://host.docker.internal:11434`) |
| `Ai__EmbeddingModel`, `Ai__ChatModel`, `Ai__KeepAlive` | Embedding model (`bge-m3`), chat model used by the RAG answer endpoint (`gemma3:4b`), optional Ollama `keep_alive` |
| `Knowledge__PoliciesPath`, `Knowledge__IngestOnStartup` | Policy documents folder (default `docs/policies`, searched upwards from the working directory) and ingestion on startup (off by default) |
| `Knowledge__TopK`, `Knowledge__MinSimilarity`, `Knowledge__HybridSearch`, `Knowledge__ChunkSize`, `Knowledge__ChunkOverlap` | RAG settings; the defaults were chosen by measurement ([report](eval/README-rag.md)) |
| `Assistant__Fast__Model`, `Assistant__Strong__Model`, `Assistant__Fast__Think`, `Assistant__Strong__Think`, `Assistant__KeepAlive`, `Assistant__MaxToolIterations` | Tool-calling assistant: tier models (both default to `bonsai-2:9b`; `fast` without thinking, `strong` with thinking), Ollama `keep_alive` (`2m`), tool loop limit (6). The models must have the `tools` capability in Ollama ([note](docs/interview/09-arac-cagiran-asistan.md)) |

## Migration commands

```powershell
dotnet tool restore
```

```powershell
dotnet ef migrations list --project src/TripWise.Infrastructure --startup-project src/TripWise.Infrastructure
```

The migrations are under `src/TripWise.Infrastructure/Persistence/Migrations/` and are applied when the API starts.

## Interview notes

The author's study notes on the design decisions in this project. The notes themselves are written in Turkish; the
file names are kept as they are.

- [Clean Architecture layering decisions](docs/interview/01-clean-architecture-katmanlari.md)
- [EF Core configuration and the migration approach](docs/interview/02-ef-core-yapilandirma-ve-migration.md)
- [EF Core query performance: N+1, projection, paging, indexes](docs/interview/03-ef-core-sorgu-performansi.md)
- [Occupancy report with a T-SQL view and a stored procedure](docs/interview/04-tsql-view-ve-stored-procedure.md)
- [Authentication and authorization](docs/interview/05-kimlik-dogrulama-ve-yetkilendirme.md)
- [RAG pipeline: ingestion, SQL Server vector search, answers that cite their sources](docs/interview/06-rag-hatti.md)
- [Seat selection concurrency: Redis lock and RowVersion](docs/interview/07-koltuk-eszamanliligi.md)
- [Idempotent payment, outbox and compensating refund](docs/interview/08-idempotent-odeme.md)
- [Tool-calling assistant: Agent Framework, tool design, model routing, guardrails](docs/interview/09-arac-cagiran-asistan.md)
- [Background jobs, outbox processor and observability](docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md)
