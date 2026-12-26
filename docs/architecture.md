# Architecture

## Layers and dependency direction

```
            ┌──────────────┐
            │ TripWise.Api │  controllers, Program.cs, authentication, OpenAPI
            └──────┬───────┘
     ┌─────────────┼──────────────────┐
     ▼             ▼                  ▼
┌──────────────┐ ┌───────────┐ ┌────────────────────────┐
│ TripWise.AI  │ │           │ │ TripWise.Infrastructure│  EF Core, Identity, Redis, seed
└──────┬───────┘ │           │ └───────────┬────────────┘
       └────────►│Application│◄────────────┘
                 │           │  services, DTOs, validators, interfaces
                 └─────┬─────┘
                       ▼
                 ┌───────────┐
                 │  Domain   │  entities and domain rules
                 └───────────┘
```

Arrows mean "references". The rule: dependencies always flow inwards.

| Layer | May reference | May not reference |
|---|---|---|
| Domain | no project, no NuGet package | everything |
| Application | Domain | Infrastructure, AI, Api, ASP.NET Core, the SQL Server provider |
| Infrastructure | Application, Domain | AI, Api |
| AI | Application, Domain | Infrastructure, Api |
| Api | all of them | - |

This table is not just documentation: `tests/TripWise.UnitTests/Architecture/LayerDependencyTests.cs` reads the
references of the compiled assemblies and fails if the rule is broken.

Api references Infrastructure only for **composition** (the composition root): it scans the installers that register
the concrete classes in the DI container. Controllers do not bind to Infrastructure types (a test checks this too).

## The path of a request

`GET /api/stations?city=izmir&pageSize=10`

1. **Middleware** (`Api/Common/WebApplicationExtensions.cs`): request logging → exception handler → status code pages →
   CORS → authentication → authorization → rate limiting (only on the endpoints that opt in: login, registration, refresh).
2. **Model binding:** the query string is bound to a `StationListQuery` object.
3. **Validation** (`FluentValidationFilter`): runs if an `IValidator<StationListQuery>` is registered; on an error the
   action is not called and a 400 `ValidationProblemDetails` is returned.
4. **Controller** (`StationsController`): calls the service and does nothing else.
5. **Service** (`Application/Features/Stations/StationService`): writes a LINQ query over `IApplicationDbContext`;
   `AsNoTracking`, projection to a DTO, and paging.
6. **EF Core** (`Infrastructure/Persistence/TripWiseDbContext`): translates the LINQ to SQL and runs it on SQL Server.
7. **Response:** `PagedResult<StationDto>` → JSON (`{ items, page, pageSize, totalCount }`).

Error path: the service returns an `AppError` inside a `Result<T>` → `ApiControllerBase.FromResult` translates the error
type to a status code → `ProblemDetails` (`application/problem+json`, fields: `type`, `title`, `status`, `detail`, `code`, `traceId`).

| `ErrorType` | HTTP |
|---|---|
| Validation | 400 |
| Unauthorized | 401 |
| PaymentRequired | 402 |
| Forbidden | 403 |
| NotFound | 404 |
| Conflict | 409 |
| BusinessRule | 422 |
| Unavailable | 503 |
| Failure | 500 |

Uncaught exceptions fall through to `GlobalExceptionHandler`: `DomainException` → 422 (with the domain code),
`DbUpdateConcurrencyException` → 409, anything else → 500 (internal details do not reach the client, they are logged).

## Mechanisms that make parallel work possible

- **`IServiceInstaller` scanning.** `Program.cs` scans four assemblies and runs every class that implements
  `IServiceInstaller`. A new feature puts an installer in its own folder; it adds no line to a shared file, so there is
  no merge conflict.
- **Feature folders.** `Application/Features/<Feature>/`, `Api/Controllers/<Feature>Controller.cs`,
  `Infrastructure/<Feature>/`, `Domain/<Area>/`.
- **Parts that are discovered automatically.** Controllers (MVC), validators (`AddValidatorsFromAssembly`), EF entity
  configurations (`ApplyConfigurationsFromAssembly`).
- **A single migration.** The schema was built complete from the start; parallel branches do not produce migrations
  (migrations produced separately by two branches conflict in the model snapshot).

## Identity

- Users are in the ASP.NET Core Identity tables (`ApplicationUser : IdentityUser<Guid>`, optional `CompanyId`).
- The API validates the token in the `Authorization: Bearer <jwt>` header: signature (HS256, `Jwt:SigningKey`), issuer,
  audience, lifetime. The claim names are in `TripWiseClaimTypes`: `sub`, `email`, `name`, `role`, `company_id`.
- Policies (`Policies`): `Authenticated`, `AdminOnly`, `CompanyStaff`. The role check is the gate; the "which company's
  record" check is done in the service with `ICurrentUser.CanManageCompany` (helpers in `CompanyScope`).
- Services depend on `ICurrentUser`, not on `HttpContext`.

## Data

- One `DbContext`, one database: the domain tables, the Identity tables and the vector column
  (`KnowledgeChunks.Embedding`, `vector(1024)`) are in the same place.
- Details: [EF Core configuration and the migration approach](interview/02-ef-core-yapilandirma-ve-migration.md)
  (the note is written in Turkish).

## Observability

- **Logging:** Serilog, structured output to the console (one JSON object per line in the container), one line per request.
- **Traces and metrics:** OpenTelemetry is always wired up (ASP.NET Core, HttpClient, SqlClient, Redis, the runtime,
  the `TripWise` source and meter). Nothing is sent anywhere unless `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **Health:** `/health/live` (does not look at dependencies), `/health/ready` (checks tagged `ready`: SQL Server, Redis).

## Tests

| Kind | What it tests | How |
|---|---|---|
| Architecture | Layer dependencies | Reads the assembly references through reflection |
| Unit | Domain rules, validators, the seed catalog | In memory, no dependencies |
| Integration | HTTP → controller → service → SQL Server | `WebApplicationFactory` + Testcontainers (SQL Server 2025, Redis) |

The integration tests have no fake authentication scheme: the test produces a real JWT with the application's signing
key and the token goes through the real validation pipeline. Data reset: Respawn empties the tables and the seed runs again.
