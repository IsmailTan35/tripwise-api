# EF Core query performance: trip search

## Problem

`GET /api/trips/search` is the most frequently called endpoint of the project, and the assistant's `search_trips` tool
uses the same service. The information returned for each trip comes from six tables: trip, route, two stations,
company, bus, trip seats (the free / window / single counts) and the bus's amenities.

With EF Core, the shortest way to write this is the slowest one:

```csharp
// DON'T: N+1
var trips = await db.Trips.Where(...).ToListAsync();          // 1 query
foreach (var trip in trips)
{
    var free = await db.TripSeats.CountAsync(s => s.TripId == trip.Id && ...);   // +1 for every trip
}
```

A page of 20 trips means 21 queries, a page of 100 trips means 101 queries. This is called **N+1**: 1 list query + 1
query per row. It goes unnoticed on development data; in production the network round trip of every query adds up.

## How N+1 happens and how to catch it

Three common sources:

1. **A query inside a loop** (the example above).
2. **Lazy loading**: when you write `trip.Bus.Company.Name`, EF fires a query in the background. In this project lazy
   loading is off (there is no proxy package); if a navigation property was not loaded it comes back `null`, no query
   is fired silently.
3. **An untranslatable expression inside a projection**: calling a C# method inside `Select` moves part of the query
   into memory.

Ways to catch it:

- **A test with a command-counting interceptor** (the one used in this project; see below).
- The SQL log in development: setting the `Microsoft.EntityFrameworkCore.Database.Command` category to `Information`.
  The same query repeated back to back with a different parameter is the signature of N+1.
- OpenTelemetry traces in production: dozens of SQL spans under a single HTTP request.

Catching it by eye does not last; six months later someone adds a field to the projection and N+1 comes back. Hence
the test.

## Solution: a fixed number of queries

`TripSearchService.SearchAsync` runs **at most 4 SQL commands** no matter how many rows the page has:

| # | Query | Why separate |
|---|---|---|
| 1 | `COUNT(*)` | Total record count (for the paging envelope) |
| 2 | Page: `ORDER BY DepartureAt, Id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY`, with the trip + route + stations + company + bus fields in a single projection | The actual data |
| 3 | Seat counts: a **single** `GROUP BY TripId` for the trip ids on the page | In bulk, instead of a separate `COUNT` per trip |
| 4 | Amenities: a single query for the bus ids on the page | One-to-many relationship; joined into the main query it would multiply the rows |

If the result is empty, 2-4 do not run (1 command). If the date is outside the sales window, no query is sent at all
(0 commands).

The techniques used; each of them can be a separate interview question:

### `AsNoTracking`

By default EF registers every entity it reads in the **change tracker**: it keeps a copy so that it can find what
changed at `SaveChanges`. In a read-only query that is wasted memory and CPU. `AsNoTracking()` turns it off. Note: if
the query returns a DTO and not an entity (a projection), EF does not track anyway; it is still written because it
states the intent explicitly, and the protection stays if someone removes the projection.

### DTO projection (`Select`)

```csharp
.Select(t => new TripRow { Id = t.Id, DepartureAt = t.DepartureAt, CompanyName = t.Company.Name, ... })
```

- Only the selected columns appear in the SQL (not `SELECT *`). A covering index being useful depends on this.
- Writing `t.Company.Name` does not require `Include`; EF translates the navigation in the projection to a `JOIN`.
- TypeScript analogy: the same idea as `select: { ... }` in Prisma; `include`, on the other hand, fetches the whole
  row.

### Why there is no `Include` chain

`Include(t => t.Seats).Include(t => t.Bus).ThenInclude(b => b.Amenities)` produces a single SQL statement but makes a
**cartesian product**: 46 seats × 4 amenities = 184 rows per trip, 3,680 rows for a page of 20 trips; the trip columns
are repeated on every row. On top of that, we need the **count** of the seats, not the seats themselves. `Include` is
right when loading an entity in order to change and save it (e.g. `AdminTripService.UpdateAsync` updates the seats
when the price changes), not on a read endpoint.

### Bulk counting

```csharp
db.TripSeats.Where(s => tripIds.Contains(s.TripId))
    .Where(TripSeatAvailability.IsAvailableAt(utcNow))
    .Select(s => new { s.TripId, s.Seat!.IsWindow, s.Seat.IsSingle })
    .GroupBy(s => s.TripId)
    .Select(g => new { TripId = g.Key, Available = g.Count(), Window = g.Count(s => s.IsWindow), Single = g.Count(s => s.IsSingle) })
```

A conditional `Count(...)` becomes `COUNT(CASE WHEN ... THEN 1 END)` in SQL; three counts (free, free window, free
single) in a single pass. The total seat count is not counted at all: it comes from `Bus.SeatCount` in the page query.
`tripIds.Contains` is translated to a parameterized list in EF Core 10; the number of commands does not change as the
page grows.

The definition of "free" lives in one place (`TripSeatAvailability`): `Available`, or `Held` with an expired hold.
Even if no background job has cleaned up an expired hold, the search counts correctly.

### Paging in the database

`Skip/Take` goes down to SQL as `OFFSET/FETCH`. The traps:

- Writing `Skip/Take` **after** `ToList()` pulls the whole table into memory.
- The ordering must be **stable**: `OrderBy(DepartureAt).ThenBy(Id)`. If two trips depart at the same time, without
  the second key SQL Server can change the order on every call; the same trip shows up on two pages or on none.
- `pageSize` has an upper limit (100); the client cannot ask for 1,000,000.
- On deep pages `OFFSET` still reads the skipped rows. If very deep paging is needed, **keyset pagination** ("those
  after this departure time") is used. It was not needed because the search is limited to a window of at most 30 days.

### When to use a split query

`AsSplitQuery()` loads every `Include`d collection with a separate SQL statement; it prevents the cartesian product.

- **Use it**: when you really need to load an entity together with more than one of its collections (e.g. bus + seats
  + amenities).
- **The cost**: more than one round trip, and no consistency guarantee between the queries (another operation can get
  in between; use a transaction if that matters).
- **Here**: it was not used. What was done is a hand-written and narrower form of a split query: the collections are
  fetched with separate queries, but only the needed columns and aggregates.

### Sargable filters

"Sargable" (search-argument-able) means the condition is written in a form that can be searched with an index.

- **Date and time range**: "the evening of 27 December (Turkey time)" is converted to a UTC range in C#
  (`[15:00Z, 21:00Z)`) and goes out as `DepartureAt >= @from AND DepartureAt < @to`. Applying a function to the column
  (`DATEPART(hour, DATEADD(hour, 3, DepartureAt)) >= 18`) gives the same result but cannot use the index; every row is
  computed.
- **City matching**: the collation of the `Stations.City` column is `Latin1_General_100_CI_AI` (case- and
  accent-insensitive). "izmir", "İzmir" and "Izmir" give the same result, and the comparison does not need a function
  such as `LOWER()`.
- **Sales window**: past trips and those more than 30 days ahead are also eliminated with a `DepartureAt` range.

## Proof: a command-counting interceptor

`tests/TripWise.IntegrationTests/Trips/SqlCommandCounter.cs` is a `DbCommandInterceptor`; it counts every command EF
executes. The test brings up the API with this interceptor added and runs against a real SQL Server (Testcontainers).

| Test (`TripSearchQueryCountTests`) | Expected |
|---|---|
| `Search_executes_a_fixed_number_of_sql_commands` | Exactly 4 commands |
| `Command_count_does_not_grow_with_page_size` | Still 4 for `pageSize` 1, 2, 5 and 100 |
| `Search_does_not_select_whole_entities` | The generated SQL selects only the columns in the projection |
| `Empty_result_stops_after_the_count_query` | 1 |
| `Out_of_range_date_does_not_touch_the_database` | 0 |
| `Trip_detail_and_seat_list_use_fixed_command_counts` | Detail 4, seat list 1 |

The value of the test is not in the number "4" but in the fact that it **does not change as the page grows**. In an
application with N+1, the `pageSize=100` test counts more than 100 commands and breaks.

## Indexes and measurement

The search puts load on two tables: `Trips` (route + departure range) and `TripSeats` (count per trip).
The indexes in the first migration contained the key columns but not the other columns the query reads; in that case
SQL Server either goes to the clustered index for every row (**key lookup**) or drops the index and scans the table.

`20261226101944_AddTripSearchCoveringIndexes` makes two indexes **covering** (every column the query needs is inside
the index; the table is never visited):

| Index | Key | `INCLUDE` |
|---|---|---|
| `IX_Trips_RouteId_DepartureAt` | `RouteId, DepartureAt` | `Status, BasePrice, BusId, CompanyId, ArrivalAt` |
| `IX_TripSeats_TripId_Status` | `TripId, Status` | `SeatId, HeldUntil, Price` |

In EF Core: `builder.HasIndex(...).IncludeProperties(...)` (specific to the SQL Server provider).

The cost: the index grows, and every `INSERT/UPDATE` updates it too. Because `TripSeats.Status` changes on every hold
and sale, this index increases the write cost; the read/write ratio (search is far more frequent than reservation)
justifies it.

### How it was measured

`SearchIndexMeasurementTests` runs the same search (İzmir→Ankara, a single day, 5 trips returned) on the same data
(30-day seed: 900 trips, 38,640 trip seats) under two schemas: with the index migration **reverted** and with it
**applied**. Each time:

- The database's plan cache is cleared (`ALTER DATABASE SCOPED CONFIGURATION CLEAR PROCEDURE_CACHE`), the search is
  run once, and the `last_logical_reads` value of each query is read from `sys.dm_exec_query_stats`.
  **Logical reads**: the number of 8 KB pages the query read; the same measure that `SET STATISTICS IO ON` reports.
- `sys.dm_db_index_usage_stats` is read to see which index got a seek / scan / key lookup.

Logical reads are measured, not duration, because duration varies with the machine and the cache; the number of pages
read is almost constant for the same data and the same plan. In two separate runs the values differed by a few pages
(totals 2386 → 199 and 2392 → 198); the table below is from the first run.

Note: the first attempt used `SET STATISTICS IO ON` + `SqlConnection.InfoMessage`; no messages at all could be
captured for queries running through EF Core (the cause was not investigated). That is why the measurement was moved
to the DMVs; when looking by hand in SSMS, `SET STATISTICS IO ON` is still the shortest way.

### Result

Measurement date 26 December 2026, SQL Server 2025 (Testcontainers). Source: the file the test writes,
`tests/TripWise.IntegrationTests/bin/Debug/net10.0/search-index-measurement.txt`.

| Query | Logical reads (before) | Logical reads (after) |
|---|---:|---:|
| 1. Trip count (`COUNT`) | 32 | 23 |
| 2. Trip page (Trips + JOINs) | 52 | 43 |
| 3. Seat counts (TripSeats `GROUP BY`) | 2256 | 87 |
| 4. Amenities (Buses) | 46 | 46 |
| **Total** | **2386** | **199** |

Indexes used:

| | Before | After |
|---|---|---|
| `Trips` | `IX_Trips_RouteId_DepartureAt` seek 2 + `PK_Trips` **key lookup 2** | `IX_Trips_RouteId_DepartureAt` seek 2, no lookup |
| `TripSeats` | `IX_TripSeats_TripId_SeatId` seek 15 + `PK_TripSeats` **key lookup 3** | `IX_TripSeats_TripId_Status` seek 3, no lookup |

How to read it:

- Almost all of the gain is in the **seat count**: 2256 → 87 pages (about 26 times). The old index did not contain the
  `HeldUntil` and `SeatId` columns the count needs; SQL Server was going to the clustered index for every seat row
  (key lookup); each lookup reads a few pages, and this is repeated for every seat of the five trips on the page.
- An interesting detail: under the previous schema the optimizer **did not use** the `(TripId, Status)` index; it
  chose the `(TripId, SeatId)` index. An index with the right key but missing columns is an index that does not get
  chosen.
- On the `Trips` side the gain is small (52 → 43) because there are only 5 trips on the page; the number of key
  lookups grows with the number of rows, so on a 100-row page the difference grows. This was not measured.
- The amenity query did not change; no index was added for it. The `IX_Buses_PlateNumber` scan is negligible on the small `Buses` table; it should be looked at again if the table grows.

Not measured: duration (ms), behavior under concurrent load, the effect of the indexes on `INSERT/UPDATE` cost, and
data larger than 30 days.

## Short answers

- **What is N+1?** 1 query for the list, 1 more query for every row. It is solved with projection and bulk queries,
  and protected by a test that counts commands with an interceptor.
- **When is `AsNoTracking` not used?** When you are going to change the entity and call `SaveChanges`. A change to an
  untracked entity is not saved.
- **`Include` or `Select`?** `Include` if you are loading in order to write, `Select` to read.
- **What is the difference between `IQueryable` and `IEnumerable`?** `IQueryable` is a description of a query that has
  not run yet; `Where/Skip/Take` added on top of it go into the SQL. The moment it turns into `IEnumerable` (e.g.
  `ToList`, `AsEnumerable`), the rest runs in memory.
- **What is a covering index?** An index that contains all the columns the query reads (key + `INCLUDE`); it
  eliminates the key lookup.
