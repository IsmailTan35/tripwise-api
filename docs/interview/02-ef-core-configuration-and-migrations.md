# EF Core configuration and migration approach

## Problem

The whole schema (21 domain tables, the many-to-many join table, the Identity tables) had to be complete from day one,
because the later sessions would work on parallel branches and were not meant to add migrations. The schema also had
to carry these hard parts: concurrent seat sales, idempotent payment, expiring reservations, vector search.

## Decisions

### 1. Configuration lives in separate classes, not on the entity (`IEntityTypeConfiguration<T>`)

There were three options: attributes on the entity (`[MaxLength]`, `[Index]`), one long method in `OnModelCreating`,
or one configuration class per entity. The third was chosen:

- The Domain project does not reference EF Core, so it cannot use the attributes (some of them are in the EF package).
- One file per entity prevents conflicts in parallel work. The `DbContext` finds them all by itself with
  `ApplyConfigurationsFromAssembly`; adding a new configuration does not touch the `DbContext`.

Type-level rules are in one place, in `ConfigureConventions`:

| Rule | Why |
|---|---|
| `decimal` → `decimal(10,2)` | Money. If forgotten, EF picks `decimal(18,2)` and emits a warning |
| `DateTime` → `Kind = Utc` on read | `datetime2` carries no time zone; a value read comes back "unspecified" and is written to JSON without the `Z` suffix, so the client takes it for local time |
| enum → `nvarchar(20)` | The database is readable; inserting a value in the middle of an enum is safe |

### 2. How the rich domain model maps to EF

Entities have `private set` properties, parameterless `private` constructors and read-only collections
(`IReadOnlyCollection<Seat> Seats => _seats`). EF Core can work with these: it uses the private constructor and the
private setters, and it fills the collection through the `_seats` field, which it finds by naming convention. So
persistence did not cost anything in encapsulation.

### 3. Delete behavior is written explicitly on every relationship

SQL Server rejects a cascading delete that reaches a table through more than one path (multiple cascade paths).
Instead of leaving it to the default, a decision was made on every relationship: the parts of a whole are `Cascade`
(bus → seat, trip → trip seat, reservation → item, document → chunk), relationships between independent records are
`Restrict` (company → bus, seat → trip seat, user → reservation). `Restrict` is also a protection against accidental
bulk deletes.

### 4. Indexes and constraints follow the queries

| Constraint / index | Which need |
|---|---|
| `TripSeats (TripId, SeatId)` unique | A seat appears once in a trip |
| `Trips (BusId, DepartureAt)` unique | The same bus cannot run two trips at the same time; also what the seed relies on to produce no duplicates |
| `Trips (RouteId, DepartureAt)`, `(CompanyId, DepartureAt)` | Trip search and company screens |
| `IdempotencyRecords (UserId, Key)` unique | Idempotency itself: one of two racing requests gets a constraint violation |
| `Reservations (Status, ExpiresAt)` | The job that scans for expired ones |
| `TripSeats (HeldUntil)` filtered: `Status = 'Held'` | A small index that contains only held seats |
| `OutboxMessages (OccurredAt)` filtered: `ProcessedAt IS NULL AND FailedAt IS NULL` | Messages still waiting to be processed; processed (and permanently failed) ones take no space in the index |
| `ReservationItems (TicketNumber)` unique, filtered: `IS NOT NULL` | The ticket number is empty before confirmation |
| `Stations.City`, `Name`: `Latin1_General_100_CI_AI` collation | "izmir" = "Izmir" = "İzmir"; for the user and the language model that skip Turkish characters |

### 5. `RowVersion`: optimistic concurrency

`TripSeat` and `Reservation` have a `rowversion` column (`IsRowVersion()`); the catalog entities that admins edit
(`Company`, `Bus`, `Route`, `Trip`) got one later, in the `AddCatalogRowVersions` migration. SQL Server changes this
column itself on every `UPDATE`. When updating, EF writes `WHERE Id = @id AND RowVersion = @valueRead`; if the row
changed in the meantime, 0 rows are affected and `DbUpdateConcurrencyException` is thrown. No lock is held; if
conflicts are rare, this is cheaper than a pessimistic lock. The API converts this exception to 409.

### 6. Vector column

`KnowledgeChunks.Embedding` is SQL Server 2025's native `vector(1024)` type. EF Core 10 maps this type to the
`SqlVector<float>` CLR type. So that Domain does not depend on SqlClient, the field on the entity is
`ReadOnlyMemory<float>`; `EmbeddingVectorConverter` does the conversion in between.

This has a consequence: EF's `EF.Functions.VectorDistance(...)` method expects a property of type `SqlVector<float>`
and cannot be used in LINQ with a property that has a converter. The search is written in Infrastructure with raw SQL
(`VECTOR_DISTANCE('cosine', Embedding, @query)`, with a `SqlVector<float>` parameter); a working example is in
`SchemaBehaviorTests`. Because the corpus is small, exact search is enough; there is no vector index.

### 7. One migration for the initial schema, applied at startup

- A single `InitialCreate` migration sets up the whole schema. Parallel branches were not meant to produce migrations:
  migrations generated separately on two branches conflict in the model snapshot (`ModelSnapshot`) file. The few
  migrations that came later were added one at a time on top of it: `AddRouteOccupancyReport`,
  `AddTripSearchCoveringIndexes`, `AddCatalogRowVersions` and `AddPendingPaymentGuard`.
- The API calls `Database.MigrateAsync()` at startup. That is the right choice for local development; in real
  production several instances start at the same time, so migrations are run in a separate deployment step (e.g.
  `dotnet ef migrations bundle`). That is why the `Database:MigrateOnStartup` setting exists.
- The application is not run to generate a migration; `DesignTimeDbContextFactory` is enough and does not connect to
  the database.

### 8. Seed in code, re-runnable

Instead of `HasData` (seed embedded in the migration), a `DatabaseSeeder` that runs at startup was chosen, because the
data depends on the date ("30 days starting from today") and passwords have to be hashed. Two things keep it from
producing duplicates:

- Every record is looked up by its natural key (company → slug, bus → plate, route → company+code, trip →
  bus+departure); only the missing ones are added. When the application starts the next day, only the new day's trips
  are added.
- The price variation is not random: it is derived from the SHA-256 hash of the (trip, date) key. The same trip on the
  same day gets the same price on every machine.

User passwords come from environment variables; a user whose password is not provided is not created.

## Where it is in the code

| What | File |
|---|---|
| DbContext and type rules | `src/TripWise.Infrastructure/Persistence/TripWiseDbContext.cs` |
| Entity configurations | `src/TripWise.Infrastructure/Persistence/Configurations/` |
| Converters (UTC, vector) | `src/TripWise.Infrastructure/Persistence/Converters/` |
| Migrations | `src/TripWise.Infrastructure/Persistence/Migrations/` |
| Migration + seed at startup | `src/TripWise.Infrastructure/Persistence/DatabaseInitializer.cs` |
| Seed | `src/TripWise.Infrastructure/Persistence/Seed/` |

## Which test proves it

`tests/TripWise.IntegrationTests/Persistence/` (a real SQL Server 2025 container):

- `MigrationAndSeedTests.Migrations_apply_to_an_empty_database_and_match_the_model`: the migrations are applied to an
  empty database; `HasPendingModelChanges()` is false (if someone changes an entity and forgets the migration, it
  breaks); the `Embedding` column really is `vector`, and the `RowVersion` columns really are `rowversion`.
- `MigrationAndSeedTests.Seed_creates_the_sample_universe_and_is_idempotent`: the table counts have the expected
  values; a second run changes none of the counts.
- `MigrationAndSeedTests.Seed_on_the_next_day_adds_only_the_new_day`: when the clock is moved one day forward, only
  one day of trips is added.
- `SchemaBehaviorTests.Concurrent_updates_of_the_same_trip_seat_fail_with_concurrency_exception`: two `DbContext`s
  read the same seat and both try to hold it; the second one gets `DbUpdateConcurrencyException`.
- `SchemaBehaviorTests.Vector_column_round_trips_and_supports_vector_distance_search`: a vector is written, read back,
  and with `VECTOR_DISTANCE` the nearest chunk comes back in the right order.

## What they may ask in the interview

- **"Why `rowversion` and not `SELECT ... WITH (UPDLOCK)`?"** A pessimistic lock holds the row for the whole
  transaction and queues up the waiters; under heavy sales it produces lock chains and timeouts. With the optimistic
  approach the loser gets a 409 right away and retries. For seats the first line of defense is the short-lived hold in
  Redis anyway; `rowversion` is the last line of defense.
- **"Doesn't a Guid primary key cause fragmentation in SQL Server?"** It does. The ids are UUID v7 (time-ordered), but
  SQL Server compares `uniqueidentifier` in a different byte order, so they are not fully sequential in the clustered
  index. At this scale it does not matter; if it grows, the options are `NEWSEQUENTIALID()` or a separate `bigint`
  clustered key.
- **"Why did you store enums as text?"** For readability and safe evolution; the cost is a few bytes and a text
  comparison. Because the value appears as text in filtered indexes (`[Status] = N'Held'`), renaming an enum member
  requires a migration.
