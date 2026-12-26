# T-SQL view and stored procedure: occupancy report

## Problem

The company admin wants to see this: in the date range they pick, how many trips ran on each route, how many seats
there were, how many were sold, and what the occupancy rate and the revenue are. This is an **aggregation** job: over
30 days, 900 trips and 38,640 trip seat rows are read and reduced to 20 rows.

The rest of the application is written with EF Core and LINQ. Why T-SQL for the report?

## Options

| Option | Pros | Cons |
|---|---|---|
| Fetch the rows and aggregate in C# | Easiest to write | 38,640 rows cross the network; slows down linearly as the data grows |
| LINQ `GroupBy` (EF translates it to SQL) | Type safe, a single language | As conditional aggregates and multi-table grouping get more complex, the generated SQL gets harder to review; the report logic is reachable only from this application |
| View + stored procedure | The aggregation is done in the database, next to the data; the same report can also be called from SSMS, Power BI or another service; a DBA can tune the plan and the indexes without redeploying the application | The SQL is in a separate language and outside compiler checking; versioning is done by hand |

The third was chosen. The rule is: **transactional (OLTP) queries in LINQ, reports in T-SQL**. Search, reservation and
admin screens stay in LINQ because their filters are dynamic and type safety pays off. The report is a fixed-shape,
read-heavy query that can also be consumed from outside the application.

The trap: putting business rules in the procedure. Here the procedure only **reads and aggregates**; the decision "who
can see which company" is made in C# (`RouteOccupancyReportService`) and goes down to the procedure as a parameter.

## Objects

Definitions: `src/TripWise.Infrastructure/Persistence/Migrations/20261226095800_AddRouteOccupancyReport.cs`

### `vw_TripOccupancy` (view)

One row per trip: total seats, sold seats, revenue.

```sql
CREATE OR ALTER VIEW dbo.vw_TripOccupancy
AS
SELECT
    t.Id AS TripId, t.CompanyId, t.RouteId, t.DepartureAt, t.Status,
    COUNT(ts.Id) AS TotalSeats,
    COUNT(CASE WHEN ts.Status = N'Sold' THEN 1 END) AS SoldSeats,
    COALESCE(SUM(CASE WHEN ts.Status = N'Sold' THEN ts.Price END), 0) AS Revenue
FROM dbo.Trips AS t
LEFT JOIN dbo.TripSeats AS ts ON ts.TripId = t.Id
GROUP BY t.Id, t.CompanyId, t.RouteId, t.DepartureAt, t.Status;
```

- A view is a **stored query**; it holds no data. On every use it is expanded in place (inlined) and the outer `WHERE`
  conditions are pushed inside: when the procedure gives a date range, only the trips in that range are scanned.
- Why at trip level? The procedure applies a date filter; a view aggregated at route level would have no date left.
  The same view also serves as the base for other reports (occupancy by day, revenue by company).
- `COUNT(CASE WHEN ... THEN 1 END)`: a conditional count. `CASE` returns `NULL` when the condition does not hold, and
  `COUNT` does not count `NULL`s.
- `LEFT JOIN`: a trip with no seats is listed too (with 0 seats); an `INNER JOIN` would silently drop it.
- The status column is text (`N'Sold'`): EF stores enums by name (see
  [note 02](02-ef-core-configuration-and-migrations.md)). The view is a consumer of that decision; if the enum name
  changes, the view has to change too. A test catches this (see below).

### `usp_GetRouteOccupancyReport` (stored procedure)

```sql
CREATE OR ALTER PROCEDURE dbo.usp_GetRouteOccupancyReport
    @From datetime2, @To datetime2, @CompanyId uniqueidentifier = NULL
AS
BEGIN
    SET NOCOUNT ON;

    SELECT r.Id AS RouteId, r.Code AS RouteCode, r.Name AS RouteName,
           o.City AS OriginCity, d.City AS DestinationCity,
           c.Id AS CompanyId, c.Name AS CompanyName,
           COUNT(*) AS TripCount,
           SUM(v.TotalSeats) AS TotalSeats,
           SUM(v.SoldSeats)  AS SoldSeats,
           CAST(CASE WHEN SUM(v.TotalSeats) = 0 THEN 0
                     ELSE 1.0 * SUM(v.SoldSeats) / SUM(v.TotalSeats) END AS decimal(5, 4)) AS OccupancyRate,
           CAST(SUM(v.Revenue) AS decimal(18, 2)) AS Revenue
    FROM dbo.vw_TripOccupancy AS v
    INNER JOIN dbo.Routes    AS r ON r.Id = v.RouteId
    INNER JOIN dbo.Companies AS c ON c.Id = v.CompanyId
    INNER JOIN dbo.Stations  AS o ON o.Id = r.OriginStationId
    INNER JOIN dbo.Stations  AS d ON d.Id = r.DestinationStationId
    WHERE v.DepartureAt >= @From AND v.DepartureAt < @To
      AND v.Status <> N'Cancelled'
      AND (@CompanyId IS NULL OR v.CompanyId = @CompanyId)
    GROUP BY r.Id, r.Code, r.Name, o.City, d.City, c.Id, c.Name
    ORDER BY c.Name, r.Code
    OPTION (RECOMPILE);
END
```

Details that may come up in the interview:

- **`SET NOCOUNT ON`**: turns off the "n rows affected" messages; no unnecessary packets go to the client.
- **`1.0 * ...`**: the division of two integers is an integer in T-SQL (`3 / 4 = 0`). Multiplying by `1.0` converts it
  to a decimal.
- **Division by zero**: guarded with `CASE` for a route that has no seats.
- **Half-open range `[From, To)`**: "27 December inclusive" means `< 28 December 00:00`. `BETWEEN` includes both ends
  and leads to double counting or loss at the day boundary. Days are given in Turkey time; the conversion to UTC is
  done in C# (`TurkeyTime.DayRangeUtc`), and the procedure takes UTC. The time zone rule lives in one place.
- **`(@CompanyId IS NULL OR ...)` and `OPTION (RECOMPILE)`**: the "optional filter" pattern. SQL Server compiles the
  procedure's plan for the parameters of the first call and caches it (**parameter sniffing**). If the first call is
  for all companies, the plan scans, and the single-company calls use that plan too (or the other way round).
  `RECOMPILE` builds the plan for the current values on every call. The cost is compilation time; because the report
  is called rarely, that is acceptable. For a query called hundreds of times a second, two separate queries or dynamic
  SQL (`sp_executesql`) would be considered instead.
- **Cancelled trips** do not enter the report; a held (Held) seat does not count as a sale.

## How it is called from EF Core

Layers:

```
ReportsController                         (Api)            [Authorize(Policy = Policies.CompanyStaff)]
  └─ IRouteOccupancyReportService         (Application)    company scope, day → UTC range
       └─ IRouteOccupancyReportReader     (Application)    interface
            └─ RouteOccupancyReportReader (Infrastructure) EXEC + SqlParameter
```

The reader is in Infrastructure because `EXEC` and `SqlParameter` are specific to SQL Server; the Application layer
does not know the provider (the architecture test checks this).

```csharp
var from = new SqlParameter("@From", SqlDbType.DateTime2) { Value = fromUtc };
var to = new SqlParameter("@To", SqlDbType.DateTime2) { Value = toUtc };
var company = new SqlParameter("@CompanyId", SqlDbType.UniqueIdentifier) { Value = (object?)companyId ?? DBNull.Value };

return await db.Database
    .SqlQueryRaw<RouteOccupancyRow>(
        "EXEC dbo.usp_GetRouteOccupancyReport @From = @From, @To = @To, @CompanyId = @CompanyId",
        from, to, company)
    .ToListAsync(cancellationToken);
```

- **`SqlQueryRaw<T>` / `SqlQuery<T>`** (EF Core 8+): maps the result set to a type that has no table in the
  `DbContext`. The mapping is by column name = property name; the properties of `RouteOccupancyRow` have the same
  names as the procedure's `AS` aliases. Before that, a "keyless entity" had to be added to the model for this.
- **Parameters are never embedded in the text.** The values go as `SqlParameter`s; this is closed to SQL injection.
  Interpolation in the form `SqlQuery($"... {value}")` is safe too (EF turns `{value}` into a parameter), but
  **concatenation** in the form `SqlQueryRaw("..." + value)` is not safe.
- **LINQ cannot be composed on top of `EXEC`.** EF can wrap raw SQL that starts with `SELECT` in a subquery and add
  `Where`/`OrderBy`; `EXEC` cannot be wrapped. That is why the filtering and sorting are inside the procedure, and C#
  only says `ToListAsync`.
- **The type of a `null` parameter** is given explicitly (`SqlDbType.UniqueIdentifier`); the driver cannot know the
  type of a `DBNull`.

## Versioning with migrations

The view and the procedure are not part of the EF model; `dotnet ef migrations add` does not generate them. They are
still part of the schema and have to be versioned with the **same mechanism** as the tables, otherwise the error "the
procedure the code expects is not in the database" is seen only at run time.

1. An empty migration is generated: `dotnet ef migrations add AddRouteOccupancyReport ...`
2. Raw SQL is written into `Up`: `migrationBuilder.Sql("CREATE OR ALTER VIEW ...")`. Each `Sql(...)` call is a
   separate batch; `CREATE VIEW` and `CREATE PROCEDURE` have to be the first statement of their own batch.
3. `Down` reverts, in reverse dependency order: first the procedure, then the view it uses
   (`DROP PROCEDURE IF EXISTS`, `DROP VIEW IF EXISTS`).
4. At API startup `MigrateAsync` applies it together with the other migrations; `__EFMigrationsHistory` knows which
   version is installed.

**Changing it later:** an applied migration is not edited (it has already run in other environments). A new migration
is added; `Up` writes the new definition with `CREATE OR ALTER`, and `Down` writes **the previous definition**. As the
definitions grow, reading the SQL text from an embedded resource file (`.sql`) instead of embedding it in the
migration improves readability; for two objects it was not considered necessary.

Known limitation: a view/procedure is bound to a column by its name, and EF does not know that. If `TripSeats.Price`
is renamed, the EF migration changes the table and the view breaks. The protection is the test (see below); if wanted,
the view can be created `WITH SCHEMABINDING` so that SQL Server rejects such a change.

## Proof

| Test | What it shows |
|---|---|
| `RouteOccupancyReportTests.Stored_procedure_result_matches_the_same_report_computed_with_linq` | The same data is fetched as raw rows with EF and grouped in memory with LINQ; 20 rows, all fields (including rate and revenue) exactly the same as the procedure output. The test first makes the data meaningful: a different number of seats sold on different trips, some seats held, one trip cancelled |
| `...Totals_match_raw_table_counts_and_cancelled_trips_are_excluded` | The totals equal the table counts; the sold seats of the cancelled trip are not counted |
| `...Date_range_is_inclusive_and_uses_turkey_calendar_days` | A single-day range returns that day's trips |
| `...Company_admin_sees_only_their_own_company`, `...Company_admin_cannot_request_another_company` | A CompanyAdmin sees only their own company; asking for another company returns 403 |
| `CompanyScopeTests` (unit, `tests/TripWise.UnitTests/Application/`) | The scope decision is made without going to the database; a rejected request never calls the procedure |
| `CatalogMigrationTests.Catalog_migrations_apply_roll_back_and_reapply` | The migration is applied to an empty database, `Down` removes the objects, and it can be applied again |

## Short answers

- **What is the difference between a view and a procedure?** A view is `SELECT`ed like a table and can be joined with
  other queries; it takes no parameters. A procedure takes parameters and can run more than one statement, but its
  result cannot be joined directly into another query. Here the view is the reusable base and the procedure is the
  parameterized report.
- **When to use an indexed view?** The view's result is written to disk and updated on every `INSERT/UPDATE`. It pays
  off when reads are many and writes are few. Because the seat status changes often (hold, sale), here it would
  increase the cost of every sale.
- **How do you test a procedure?** On a real SQL Server (Testcontainers), by comparing it with an independent
  computation. A fake in-memory database cannot run T-SQL.
