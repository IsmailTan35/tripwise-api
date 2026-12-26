# Clean Architecture layer decisions

## Problem

Six work sessions (identity, catalog, reservations, background jobs, RAG, assistant) had to write code into the same
solution in parallel. There were two risks:

1. **Tangled dependencies.** If business rules depend on a database or HTTP detail, you need to know the infrastructure
   to change a rule and the rule to change the infrastructure; and to test anything you have to bring everything up.
2. **Conflicts in shared files.** If everyone adds service registrations to `Program.cs` and configurations to the
   `DbContext`, every merge produces a conflict.

## Options

| Option | Pros | Cons |
|---|---|---|
| Single project, separated by folders | Least ceremony | The rule is protected only by discipline; the compiler does not help |
| Layered (UI → BLL → DAL) | Familiar | The business layer stays dependent on the data layer; the direction is backwards |
| **Clean Architecture (chosen)** | Dependencies flow inwards; the rule is protected by the compiler and by tests | More projects, more interfaces |
| Vertical slice + MediatR | One file per feature | MediatR moved to a commercial license; extra abstraction |

## Decision

Five projects: `Domain ← Application ← (Infrastructure, AI) ← Api`. Features live in vertical folders inside
Application (`Features/<Feature>/`); in other words, layers are horizontal and features are vertical.

### 1. Domain depends on nothing

The project file is empty: it has neither a project reference nor a NuGet reference. Entities change their state only
through their own methods (`private set`): `TripSeat.Hold`, `Reservation.Confirm`. A rule violation throws
`DomainException`.

In two places this decision had a cost, and the cost was paid knowingly:

- **The user class is not in Domain.** `ApplicationUser` has to derive from Identity's `IdentityUser<Guid>` class, and
  Identity is an infrastructure library. So the class lives in `Infrastructure/Identity`, and domain entities refer to
  the user only by `Guid UserId`. The foreign key still exists; it is set up in the EF configuration with
  `HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.UserId)`.
- **The vector type is not in Domain.** SQL Server's vector type is `SqlVector<float>` (SqlClient package). In Domain
  the field is `ReadOnlyMemory<float>`; a value converter in Infrastructure does the conversion.

### 2. Application knows EF Core, but not SQL Server

Textbook Clean Architecture wants Application to know nothing about the database library and wants a repository
interface written for every entity. There is a deliberate deviation here: Application references the
`Microsoft.EntityFrameworkCore` package, and services write LINQ directly against the `DbSet`s on
`IApplicationDbContext`.

Why: `DbSet` is already a repository and `DbContext` is already a unit of work. Putting a repository layer on top
either leaks `IQueryable` (then the abstraction is fake) or requires a new method for every query, and EF capabilities
such as projection (`Select` with only the needed columns), `AsNoTracking` and paging disappear behind the interface.
In a query-heavy application like trip search, that is expensive.

There is still a boundary: Application does not reference the SQL Server provider, ASP.NET Core or SqlClient (verified
by a test). SQL Server-specific work (vector search, raw SQL, stored procedures) is written in Infrastructure, behind
an interface defined in Application.

### 3. No MediatR, plain services

Each feature is an interface and an `internal sealed` service class. The two things MediatR provides were solved
another way:

- *Validation pipeline* → an MVC filter (`FluentValidationFilter`) finds the validator for the action parameter and
  runs it.
- *Thin controllers* → `ApiControllerBase.FromResult` converts the result to HTTP.

The gain: "Go to definition" goes straight to the code that runs; there is no magic in between when you trace the path
of a request.

### 4. Errors are returned as values

Expected failures (record not found, seat taken) are returned as `Result<T>` + `AppError`, not as exceptions. The
error type (`NotFound`, `Conflict`...) lives in Application; the mapping to an HTTP status code lives in Api, in one
place (`AppErrorHttpMapping`). This way Application does not know HTTP, controllers do not pick status codes, and all
errors come out in the same `ProblemDetails` format.

TypeScript equivalent: `type Result<T> = { ok: true; value: T } | { ok: false; error: AppError }`.

### 5. Automatic registration

The `IServiceInstaller` interface is defined in Application. At startup `Program.cs` scans four assemblies and runs
every class that implements this interface. A new feature puts an installer in its own folder; `Program.cs` does not
change. The same idea is used elsewhere too: controllers, FluentValidation validators and EF configurations are also
found by scanning.

The cost: the registration order must not be ambiguous (installers are sorted by full type name), and installers must
not rely on each other's order. In addition, `ValidateOnBuild` is on at startup: a missing registration blows up at
startup, not on the first request.

### 6. AI is a separate layer

The AI code (assistant, tools, RAG) is in its own project and does not reference Infrastructure. Tools reach data
through the Application layer: the same Application services the HTTP endpoints use, plus a small read-only helper
(`CatalogLookup`) that resolves city and company names over `IApplicationDbContext`. The model has no "back door" to
the database. Part of the guardrail therefore comes from the architecture.

## Where it is in the code

| What | File |
|---|---|
| Empty Domain project | `src/TripWise.Domain/TripWise.Domain.csproj` |
| Database interface | `src/TripWise.Application/Common/Persistence/IApplicationDbContext.cs` |
| Installer scan | `src/TripWise.Application/Common/DependencyInjection/ServiceInstallerExtensions.cs` |
| Result / AppError | `src/TripWise.Application/Common/Results/` |
| Error → HTTP | `src/TripWise.Api/Common/ApiControllerBase.cs`, `src/TripWise.Api/Common/Errors/` |
| Validation filter | `src/TripWise.Api/Common/Validation/FluentValidationFilter.cs` |
| Composition root | `src/TripWise.Api/Program.cs` |
| Sample feature | `src/TripWise.Application/Features/Stations/`, `src/TripWise.Api/Controllers/StationsController.cs` |

## Which test proves it

- `tests/TripWise.UnitTests/Architecture/LayerDependencyTests.cs`: verifies that Domain references no project and no
  framework library, that Application references only Domain and does not know ASP.NET or SQL Server, that AI does not
  reference Infrastructure, and that controllers do not depend on Infrastructure types. It reads the reference list of
  the compiled assemblies; if someone adds a wrong `using` and uses that type, it breaks.
- `tests/TripWise.UnitTests/Application/ServiceInstallerScanTests.cs`: verifies that the scan finds an installer whose
  name is not mentioned anywhere.
- `tests/TripWise.IntegrationTests/Platform/ErrorHandlingTests.cs`: verifies that a `Result` error, a
  `DomainException` and an unexpected exception are converted to `ProblemDetails` with the right status code and
  without leaking internal details.

## What they may ask in the interview

- **"Doesn't Application referencing EF Core break Clean Architecture?"** It breaks the strict definition; it is a
  deliberate trade-off. What is protected is the direction of the dependency and the boundary of replaceability: the
  provider (SQL Server) and the framework (ASP.NET) stay outside. Replacing the ORM would not have been cheap behind a
  repository either.
- **"Why is there no repository, and how do you test?"** Query logic is tested with integration tests against a real
  database (Testcontainers). An in-memory fake provider cannot catch translation errors or SQL Server-specific
  behavior (collation, rowversion, vector).
- **"What does the installer scan cost?"** Reflection once at startup; no cost on requests.
