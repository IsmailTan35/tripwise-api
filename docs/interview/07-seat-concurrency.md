# Seat selection concurrency

## The problem

A seat can be sold to only one person, but two passengers can click the same seat at the same moment. The naive
code looks like this:

```
1. read the seat           → "free"
2. if free, hold it and save
```

If two requests perform step 1 at the same time, both see "free" and both move on to step 2. The result: two
reservations for the same seat (a double sale). This is called a **check-then-act race**: the world changes between
the check and the action.

There are four things we have to solve:

1. Of N concurrent requests for the same seat, **exactly one** must win.
2. A request that asks for several seats must get either **all** of them or **none** (no partial hold may remain).
3. If the person holding the seat does not finish the payment, the seat must free itself (10 minutes).
4. All of this must stay correct even when an auxiliary component (Redis) is not running.

## The solution: two layers

| | Layer 1: Redis lock | Layer 2: `TripSeat.RowVersion` |
|---|---|---|
| What | `SET key token NX PX 15000` | SQL Server `rowversion` column + optimistic concurrency |
| Its job | Reject requests that are certain to lose without letting them reach the database | **Prevent** the double sale |
| Does correctness depend on it | No | Yes |
| If it is not working | The request carries on (fail-open), a warning is logged | Not working is not an option: it is where the data lives |
| Code | `Infrastructure/Reservations/RedisSeatHoldLock.cs` | `Application/Features/Reservations/ReservationDraftService.cs` |

The hold itself (10 minutes) is **not** in Redis, it is in the database: `TripSeat.Status = Held`, `HeldByUserId`,
`HeldUntil`. The lock in Redis stays only for the duration of the request's critical section (milliseconds) and is
released when the request ends.

### How layer 2 works (the real protection)

`rowversion` is an 8-byte counter that SQL Server itself increments every time the row changes. Once EF Core is told
"this column is the concurrency token" (`IsRowVersion()`), every `UPDATE` goes out in this form:

```sql
UPDATE TripSeats SET Status = 'Held', HeldByUserId = @u, HeldUntil = @t
WHERE Id = @id AND RowVersion = @versionIRead;
```

If the row changed after I read it, the `WHERE` matches no row, **0 rows** are affected and EF throws
`DbUpdateConcurrencyException`. There is no lock; it says "write if nobody touched it". That is why it is called
**optimistic** concurrency: conflicts are assumed to be rare, and if one happens it is noticed at write time.

What prevents a partial hold is the single `SaveChanges` call: the `UPDATE`s of the N seats and the `INSERT`s of
the reservation and its items go out in one transaction. If even one of the seats conflicts, the whole transaction
is rolled back.

### What layer 1 buys

With the database alone it would still work correctly (there is a test for it). What Redis adds:

- When 20 requests arrive for the same seat, the requests that cannot get the lock return without reading the seats
  and without attempting an `UPDATE`. Less work reaches the database. (I have **not measured** this; I have no
  latency or throughput comparison. The only thing I claim is the flow: a request that cannot get the lock runs no
  SQL.)
- With several seats the lock is taken all-or-nothing (Lua script); two overlapping sets do not meet in the
  database.

### Details of the Redis lock

- **`NX`**: write if the key does not exist. "Look, write if absent" in a single command, atomic.
- **`PX 15000`**: deleted by itself after 15 seconds. If the process that took the lock crashes, the lock does not
  stay forever.
- **Token**: a random token is written as the value. On release a plain `DEL` is not used; it says "delete if the
  value is my token" (Lua script). Otherwise this happens: A's lock expires, B takes the lock, A finishes its work,
  calls `DEL` and deletes **B's** lock.
- **Multiple keys**: 3 keys for 3 seats. The script first looks at all of them, and if even one is taken it writes
  none.
- **Key format**: `tripwise:seat-lock:{<tripId>}:<seatNumber>`. The curly braces make the keys of the same trip land
  on the same node in Redis Cluster (required for a multi-key script). On a single node they have no effect.

### Why the Redis lock is not enough on its own

- It can expire: if the process pauses for longer than 15 seconds (GC, network) the lock drops and a second request
  gets in. The side holding the lock does not notice.
- If Redis crashes and restarts, or fails over to a replica, the lock can be lost.
- If Redis is unreachable two options remain: stop selling, or carry on without the lock.

That is why the lock is "advice" and the verdict belongs to the database. If Redis is unreachable the request is
not rejected; seat holding continues with the database protection alone.

## The race condition step by step

Two passengers (A and B) want seat number 7, and there is **no** Redis (the worst case):

| Step | A | B | Database (seat 7) |
|---|---|---|---|
| 1 | Reads the seat: free, version `0x…A1` | | `Available`, `A1` |
| 2 | | Reads the seat: free, version `0x…A1` | `Available`, `A1` |
| 3 | `UPDATE … WHERE RowVersion = A1` → 1 row | | `Held (A)`, version became `A2` |
| 4 | Writes the reservation, commit | | |
| 5 | | `UPDATE … WHERE RowVersion = A1` → **0 rows** | `Held (A)`, `A2` |
| 6 | | `DbUpdateConcurrencyException`; the transaction is rolled back | |
| 7 | | Re-reads the seat: `Held` → **409** `reservation.seats_unavailable` | |

Step 5 is where the race is resolved: the version B holds is stale. SQL Server serializes two `UPDATE`s that
modify the same row (row lock), so the "both affected 1 row" situation cannot occur.

The same scenario **with** Redis: A takes the lock; B's `SET NX` fails and B gets **409**
`reservation.seats_busy` without ever going to the database.

After a conflict the service re-reads the seat and tries at most 3 times. Why: the cause of a conflict is not always
a competing sale. If an administrator changes the trip price at the same moment, the seat row changes too; the seat
is still free and retrying is the right thing to do.

## Hold expiry

`TripSeat.IsAvailableAt(now)`: the seat can be taken if it is `Available` **or** if it is `Held` but
`HeldUntil <= now`. In other words an expired hold counts as free even though the row still says "Held". The same
rule applies on the read side (the seat map, the free seat counts in trip search, a reservation showing as
`Expired`).

The consequence: **correctness does not depend on the background job.** Even if the job never runs, a seat whose
hold has expired can be sold; the job only tidies up the records (`IReservationExpirationService.ExpireDueAsync`).
When the job releases a seat it checks "is this still this reservation's expired hold?"; if someone else has held
the seat again in the meantime, it does not touch it.

## Options tried and rejected

**Pessimistic lock (`SELECT … WITH (UPDLOCK, ROWLOCK)`).** The seat is locked while it is read, and the second
request waits. It works correctly. The reason it was rejected: every waiting request keeps a database connection
and a transaction open; on a popular trip the connection pool fills up with waiters. On top of that, almost all of
the waiters will end up with a "seat taken" response anyway; waiting gains nothing. With the optimistic approach the
loser finds out immediately.

**`SERIALIZABLE` isolation level.** It hands the "read, then write" sequence over to the database. Both
transactions read the seat and take a shared lock, both want to write, and one is chosen as the deadlock victim
(error 1205). So correctness is achieved through a deadlock, range locks also lock unrelated rows, and the error
arrives as "deadlock" rather than "seat taken". `RowVersion` gives the same result without holding locks and with a
meaningful error.

**Unique index (e.g. an "active hold" table on `(TripSeatId)`).** Preventing a double sale with an index is solid,
and it is exactly what I used for the idempotent payment. I did not use it for seats, because the seat's state is
already in a single row (`TripSeat`); a separate table would mean keeping the same information in two places.

**Redis only (the hold itself in Redis too, with a 10 minute TTL).** It looks simple, but then the answer to "who
has the seat" is split across two stores (the hold in Redis, the sale in SQL) and data loss in Redis turns into a
double sale. The seat map query would also have to look in Redis for every seat.

**Queue (lining up each trip's requests).** It removes the race entirely, but it assumes a single process or
requires a distributed queue; unnecessary complexity at this project's scale.

## HTTP responses

| Situation | Code | Why this code |
|---|---|---|
| The seat is sold or held | 409 `reservation.seats_unavailable` | The request is correct; it conflicts with the resource's current state |
| The seat is in another request right now | 409 `reservation.seats_busy` | The same; the client can refresh the map and retry |
| The reservation has expired | 409 `reservation.expired` | Not 410: the record still exists and can be read (`Expired`); saying "the resource is permanently gone" would be wrong |
| More than 5 seats, a trip not on sale, a seat number that does not exist | 422 | The format is correct, a business rule is violated |
| An empty seat list or one with duplicates | 400 | Format error |

## Evidence

`tests/TripWise.IntegrationTests/Reservations/` (real SQL Server 2025 and Redis, Testcontainers):

- `SeatHoldConcurrencyTests.Twenty_parallel_requests_for_the_same_seat_produce_exactly_one_winner`: 20 users, the
  same seat at the same moment; exactly 1 × 201, 19 × 409; a single reservation in the database. It runs twice:
  with Redis up and with **Redis unreachable** (the application is started with a Redis address that nobody is
  listening on).
- `Overlapping_seat_sets_never_leave_a_partial_hold`: 20 seat sets that touch each other in a chain; the winners'
  sets are disjoint and the held seats are **exactly** the winners' seats. Again twice (with / without Redis).
- `Database_layer_alone_rejects_a_hold_based_on_a_stale_seat_version`: the table above as code; two `DbContext`s
  read the same seat, and the second one's `SaveChanges` throws `DbUpdateConcurrencyException`.
- `RedisSeatHoldLockTests`: a second acquire is `Busy`; an overlapping set leaves no partial lock; a lock that has
  passed to someone else is not deleted.
- `ReservationFlowTests.Expired_hold_counts_as_free_for_reads_and_new_holds_before_any_cleanup_job_runs` and
  `ReservationExpirationTests`: hold expiry.

What the tests show is correctness (how many requests won, what was left in the database). Latency under load or
requests per second were not measured.

## If they ask this

**"Why do you need `RowVersion` when you have the Redis lock?"**
The lock is time-bound and Redis can go away; in both cases the lock drops silently. Correctness has to be enforced
where the data lives. The question the other way round is more interesting: why do you need Redis when you have
`RowVersion`? You do not; it only reduces wasted work reaching the database. If it were removed the tests would
still pass (the run without Redis shows this).

**"Did you consider using Redlock?"**
Redlock takes a majority lock across several Redis nodes and is contested "if the lock is going to be used for
correctness" (its clock drift and pause assumptions). Since the lock is not used for correctness here, `SET NX PX`
on a single node is enough; the database provides correctness.

**"Doesn't optimistic concurrency perform badly when there are many conflicts?"**
Yes: everyone reads, one writes, and the others have worked for nothing. That is what happens on a hot seat, and the
Redis layer cuts exactly this wasted work. The cost of a conflict is small here (one read + one failed `UPDATE`);
telling the user "the seat was taken" is the correct answer anyway, there is no need to retry.

**"The user picked 5 seats and one is taken. Why don't you give them the other four?"**
For a family that wants to sit together, four seats may not be what they want. All-or-nothing is less surprising;
the error message returns which seats were taken, and the user picks again.

**"Why is the hold expiry in the row and not in a separate table?"**
When the seat's state is in a single place, the "is it free" question is answered by looking at one row, and a
single `RowVersion` protects every change. The reservation side has an `ExpiresAt` as well; the two are written at
the same time, in the same transaction.

**"Can a deadlock happen?"**
It could if two requests updated overlapping seats in opposite order. EF Core orders the commands that go to the
same table by key, so every transaction locks the seats in the same order. Even so, error 1205 is caught and
handled like a conflict (re-read, retry). I did not run into a deadlock in the tests; I have not proven that it
cannot happen.

**"What if the expiry job runs as two instances?"**
Both try to close the same reservation; the second one gets a `Reservation.RowVersion` conflict and skips that
record.

**"Is clock skew a problem?"**
`HeldUntil` is written and read with the application server's clock. A difference of seconds between servers means
the hold ends a few seconds early or late; it does not lead to a double sale, because the `UPDATE` that holds the
seat again still goes through the `RowVersion` check. The only weak point is the moment of payment;
[note 08](08-idempotent-payment.md) covers that (automatic refund if the seat changes hands while the charge is in
progress).
