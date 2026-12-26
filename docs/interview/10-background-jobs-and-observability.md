# Background jobs, the outbox processor and observability

## Problem

There are two pieces of work that cannot, or should not, be done while a request is being handled:

1. **Closing expired holds.** A user holds a seat for 10 minutes and leaves without paying. Nobody sends a request,
   so this cannot be done inside a request; someone has to watch the clock and clean up.
2. **Sending the ticket e-mail.** The payment request must not wait for the SMTP server, and it must not fail
   because SMTP is down. The payment writes an "e-mail to be sent" note to the database (an outbox row, see
   [note 08](08-idempotent-payment.md)), and someone else does the sending.

A third topic sits on top of these: this work runs where the user cannot see it. When it stops, no error page
appears; the e-mails simply do not arrive. **Observability** is being able to ask from the outside what is going on
inside the system: traces, metrics and logs.

## Background job: `BackgroundService`

In .NET a `BackgroundService` is a long-lived task that starts when the application starts and is stopped when it
shuts down. Both jobs derive from the same base class (`PeriodicBackgroundJob`):

- It runs one round per interval with `PeriodicTimer`. If a round takes longer than the interval, rounds do not
  overlap; the next round starts when the previous one finishes.
- Each round runs in **its own DI scope**. `DbContext` is scoped; keeping a single `DbContext` alive for hours leaks
  memory and reads stale data.
- An error in a round is caught and logged, and the loop goes on. In .NET an exception that escapes a
  `BackgroundService` **stops the whole process** by default; it is not acceptable for the API to shut down because
  the database was unreachable for 10 seconds.
- The first round starts after a random delay (jitter). If three replicas start at the same moment, they should not
  fire the same query in the same second.
- The interval, the batch size and the on/off switch come from configuration (`Jobs:ReservationExpiration`,
  `Jobs:Outbox`); an invalid value (e.g. a zero interval) fails at startup (`ValidateOnStart`), not in the middle of
  the night.

The business logic does not live in the job in Infrastructure but in a service in Application
(`IReservationExpirationService.ExpireDueAsync`). The job only answers "when"; the "what" stays in a service that
can be tested.

## Multiple replicas: who owns the work?

If the API runs as three replicas, three copies of each background job run too. There are two ways to deal with
that:

| Approach | How | Cost |
|---|---|---|
| **Single owner** | A distributed lock (Redis, `sp_getapplock`) or leader election; only the holder of the lock does the work | Lock duration, what happens when the lock holder crashes, clock skew; a new class of failures |
| **Harmless repetition** | Everyone runs; the work is written so that doing it twice still gives the right result | A few wasted queries |

**Harmless repetition** was chosen for both jobs, but with two different techniques:

### Expiration: optimistic concurrency

Each reservation is closed with a separate `SaveChanges`. The reservation and seat rows have a `RowVersion`. If two
replicas try to close the same reservation at the same time:

1. Both read the row (version 5).
2. The first one writes: `UPDATE ... WHERE Id = @id AND RowVersion = 5` → 1 row, the version becomes 6.
3. The second one runs the same command → 0 rows → `DbUpdateConcurrencyException` → it **skips** and moves on to the
   next one.

Result: each reservation is closed exactly once and each seat is released exactly once. No lock, no leader.

In addition, **correctness does not depend on the job** ([note 07](07-seat-concurrency.md)): an expired hold counts
as free and can be sold even if the job never runs. The job only tidies up the records (the `Expired` status, the
cleanup of the seat map). So "the job was 30 seconds late" is not a bug, and a single-owner guarantee is not worth
paying for.

A subtle point: while the job is releasing a seat, another user may have just held the same seat again. The job
releases the seat only **if it is still in that reservation's expired hold**; `RowVersion` also catches a change
that slips in between. There is a test for it
(`Expiration_racing_with_a_new_hold_never_releases_the_new_owner_s_seat`).

### Outbox: claiming the row, and the lease

For e-mail, "let both do it and one of them lose" does not work; the loser has already sent the e-mail. Here the
row has to be reserved for a single processor **before it is sent**. A single command:

```sql
WITH due AS (
    SELECT TOP (@batchSize) ...
    FROM OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
    WHERE ProcessedAt IS NULL AND FailedAt IS NULL
      AND (NextAttemptAt IS NULL OR NextAttemptAt <= @now)
    ORDER BY OccurredAt, Id
)
UPDATE due
SET Attempts = Attempts + 1, NextAttemptAt = @leaseUntil
OUTPUT inserted.Id, inserted.Type, inserted.Payload, ...;
```

- `UPDLOCK`: the selected row is read with an update lock; two commands cannot select the same row at the same
  time.
- `READPAST`: a row locked by someone else is **skipped without waiting**. Processors do not block each other, each
  one takes different rows. (The PostgreSQL equivalent is `FOR UPDATE SKIP LOCKED`.)
- `OUTPUT`: selecting and marking are a single command; there is no race window between "first SELECT, then
  UPDATE".
- `NextAttemptAt = now + 2 min`: the **lease** (visibility timeout). The row is invisible to everyone for this
  long. If the processor sends the message and writes `ProcessedAt`, the work is done. If the processor **crashes**,
  nobody has to clean anything up; when the lease runs out, the row becomes visible again by itself. The same idea
  as the "visibility timeout" in SQS.

Why not keep a transaction open and leave the row locked? Because the SMTP call can take seconds; holding an open
transaction and a row lock for that long hands the connection pool and the lock manager over to network latency.

**Fencing:** a slow processor that wakes up after its lease has run out may try to write a result when someone else
has already taken the row. The commands that schedule a retry, mark the row as failed or release it carry the
condition `WHERE Attempts = @attempts`; if the attempt count has changed, 0 rows are updated and the old processor
quietly steps back. The success mark (`ProcessedAt`) deliberately does not check the attempt count: the message
really went out, and marking the row may stop the new owner from sending it a second time.

## At-least-once delivery and duplicate e-mails

The flow: claim → send the e-mail → write `ProcessedAt`. Sending and marking live in two different systems (SMTP
and SQL); there is no way to put both into a single transaction. A crash can happen between the two:

| Order | Crash point | Result |
|---|---|---|
| Mark first, then send | in between | The e-mail is **never sent** (at most once) |
| Send first, then mark | in between | The e-mail is **sent twice** (at least once) |

For a ticket the second one is chosen: a duplicate e-mail is annoying, a ticket that never arrives loses a
customer. **There is no "exactly-once delivery"**; what can be done is at-least-once delivery plus making the
duplicate harmless.

What makes a duplicate harmless:

- The `Message-ID` header is derived from the id of the outbox row (`<id>@outbox.tripwise.local`). A resend carries
  the same id; most mail servers and clients show a message with the same `Message-ID` only once. It is not a
  guarantee, but it is free.
- The e-mail is a **notification**, not a transaction. A "biletiniz hazır" ("your ticket is ready") message that
  arrives twice does not create two tickets; the content is the same PNR and the same ticket numbers.
- The window is narrow: it only happens if the process crashes after SMTP said "OK" and before the `UPDATE`
  finishes.

The honest answer: in this project a duplicate e-mail **can happen**, it is rare, and it is accepted. If money were
moving, an idempotency key on the receiving side would be mandatory (like the payment in
[note 08](08-idempotent-payment.md)).

### Retries and permanent failures

| Situation | What happens |
|---|---|
| SMTP connection could not be established, timeout, `4xx` reply | **Transient.** `NextAttemptAt` is pushed forward: 10 s, 20 s, 40 s … at most 15 min |
| SMTP `5xx` (e.g. the recipient address was rejected) | **Permanent.** `FailedAt` is written, it is never tried again |
| Unknown message type, broken JSON, reservation not found | **Permanent.** Retrying would not change the outcome |
| 8 attempts used up | **Permanent.** `FailedAt` is written |

- **Exponential backoff:** if the SMTP server is struggling, hitting it again every 5 seconds makes it struggle
  even more. The wait doubles on every attempt.
- **Poison message:** if a row that will never succeed is retried forever, it holds the head of the queue.
  `FailedAt` takes it out of the queue; the row is not deleted, it stays together with `LastError` to be inspected
  (dead letter). Since the index filter is `ProcessedAt IS NULL AND FailedAt IS NULL`, the processor's query never
  sees these rows.
- A row left half-done while the application is shutting down is **released** (the attempt count is rolled back);
  a shutdown does not count as a failed attempt.

### Cancellation e-mail

Cancellation had no outbox row; one was added (`reservation.cancelled`). When a paid reservation is cancelled, it
is written in the **same `SaveChanges`** as the refund record. Cancelling an unpaid draft writes no row: no ticket
had been sent to the user, so saying "it was cancelled" would be noise.

The handler builds the e-mail by reading from the database **at send time**; the outbox payload carries which
reservation it is (reservation id, PNR, user id, contact e-mail address) and the values that had to be fixed at
that moment (e.g. the refund amount). This keeps the payload small, and the content of the e-mail (trip, seats,
passenger names, ticket numbers) is not copied into a second table.

## BackgroundService or Hangfire?

Hangfire: a library that stores jobs in the database, retries them, schedules them and offers a management
dashboard.

| | `BackgroundService` | Hangfire |
|---|---|---|
| Dependency | None (part of the framework) | A package + its own tables (the `HangFire.*` schema) |
| Persistent job queue | None; in memory | Yes |
| Retries, scheduling, dashboard | You write them yourself | Built in |
| Multiple replicas | You solve it yourself | Solves it with a distributed lock |

**Hangfire was not added.** The reasoning: what Hangfire really sells is a persistent job queue, and we already
have one: the **outbox table**. The message is written in the same transaction as the payment; an `Enqueue` to
Hangfire means either a second transaction (the payment was written, the job did not get into the queue → exactly
the problem the outbox solves) or pulling the Hangfire tables into the same transaction. Both jobs have the shape
"look at the table every N seconds"; a 100-line base class is enough for that.

When I would add Hangfire (or Quartz): once **user-triggered, long-running, deferred jobs** start to multiply
(report generation, bulk refunds, "remind me tomorrow at 09:00"), once cron expressions are needed, once the
operations team wants to restart a job from a dashboard. At that point the scheduler you wrote yourself starts
turning into a bad Hangfire.

If the scale grows, the next step is not Hangfire but a **message broker** (RabbitMQ, Azure Service Bus): the outbox
processor does not send the e-mail itself, it publishes the message to the broker; e-mail, SMS and accounting
become separate consumers. The outbox table stays; the only thing that changes is what the processor does.

## Observability

Three signals, three different questions:

| Signal | Question | Example |
|---|---|---|
| **Metric** | How much, how often? (aggregated, cheap, kept for a long time) | "The 409 ratio over the last 5 minutes is 12%" |
| **Trace** | Where did this **one** request spend its time? | "The payment took 360 ms, 53 ms of it in this SELECT" |
| **Log** | What exactly happened? | "Outbox mesajı kalıcı olarak başarısız: 550 mailbox unavailable" ("Outbox message failed permanently: ...") |

The three are tied together by the **trace id**: Serilog writes `@tr` on every line, and `ProblemDetails.traceId` in
an error response is the same id. When a user says "I got this error" and gives the id, the trace of that request
and all of its log lines can be found.

**OpenTelemetry** (OTel): the vendor-neutral standard for producing and transporting these signals. The
application sends them to an address over the OTLP protocol (`OTEL_EXPORTER_OTLP_ENDPOINT`); on the other side
there can be Grafana, Jaeger or Datadog. The code does not change. If the address is empty, export is off.

### Traces

Automatic instrumentation: ASP.NET Core (incoming requests), `HttpClient` (outgoing requests, e.g. Ollama),
SqlClient (every SQL command), StackExchange.Redis (every Redis command). The trace of a payment request shows
this:

```
POST api/reservations/{id}/payments                     360 ms
├─ INSERT IdempotencyRecords                              10 ms
├─ SELECT Reservations ...                                 8 ms
├─ INSERT Payments                                         9 ms
├─ INSERT OutboxMessages (transaction)                    26 ms
└─ ...
outbox.process ticket.issued        (0.9 s later)       302 ms
├─ SELECT Reservations ...                                 2 ms
├─ smtp.send                                             233 ms
└─ UPDATE OutboxMessages                                  18 ms
```

The last three lines run at another time, maybe on another replica; they are still **in the same trace**. What
makes this work: when the outbox row is written, the current trace context (`traceparent`, W3C format) is saved in
the row's `TraceParent` column; the processor links its own span to that parent. It is the table equivalent of what
message queues do with a header. The benefit: for an "I paid but the e-mail never came" complaint, a single trace
shows both the payment and the send (or the send error).

Decisions taken:

- **SqlClient instrumentation, not EF Core.** If both are enabled, every query produces two spans. SqlClient sees
  every command, including raw SQL and `ExecuteUpdate`.
- **Polling noise is dropped.** The processor asks "is anything pending" every 5 seconds; each of those would be a
  rootless SQL span (17 thousand empty traces a day). The sampler drops client spans that have no parent; the SQL
  spans under a request or an outbox message stay.
- **Health checks are not traced** (`/health/*`); Docker calls them every 10 seconds.

### Metrics: which one catches what

What comes out of the box: the request duration histogram (`http.server.request.duration`: route, status code),
the runtime (GC, thread pool), `HttpClient`. These answer "is the API slow, is it returning errors" but they do not
say whether the **business** is healthy. Custom metrics do that (the `Meter` name is `TripWise`):

| Metric | Type | What it catches |
|---|---|---|
| `tripwise.seats.held{source}` | counter | The entrance of the sales funnel. If it drops, search or the seat map is broken |
| `tripwise.seats.released{reason}` | counter | The `expired` / `held` ratio: people who hold a seat and leave without paying. If it rises, something is wrong at the payment step |
| `tripwise.seat_holds.conflicts{reason}` | counter | `lock_busy`: the Redis lock is taken. `seat_unavailable`: the seat was read as taken. `row_version`: **the last line of defense kicked in** |
| `tripwise.reservations.expired` | counter | Is the expiration job running? If it flattens, the job has stopped |
| `tripwise.payments{outcome}` | counter | `succeeded`, `declined`, `timeout`, `compensated`, `rejected`, `error` |
| `tripwise.payments.idempotent_replays` | counter | Requests that got the stored response back |
| `tripwise.payments.gateway.duration` | histogram | Is the provider slowing down (visible **before** the timeout) |
| `tripwise.outbox.pending`, `.failed` | gauge | Queue length and number of dead letters |
| `tripwise.outbox.oldest_pending.age` | gauge | Age of the oldest pending message |
| `tripwise.outbox.delivery.lag` | histogram | Time between being written and being sent |
| `tripwise.outbox.messages{type,outcome}` | counter | `sent`, `retried`, `failed` |

Reading examples:

- **High 409 ratio, `seat_unavailable` dominant:** the seat map is stale; users are clicking on taken seats. The UI
  should refresh the map more often.
- **`row_version` greater than zero:** the Redis lock was bypassed (Redis was down or the lock expired) and the
  database prevented a double sale. The system is working correctly, but the first line of defense needs a look.
- **`timeout` is rising, `compensated` is not zero:** the provider is slow; there are payments that were charged
  and then refunded. Every `compensated` is a candidate for a customer service call.
- **Replays exploded:** a client is stuck in an error loop, or the network is bad. Zero is suspicious too: if no
  client ever retries, maybe the key is never reused at all.
- **The age of the oldest message passed 15 minutes:** the processor has stopped or SMTP is down. The alert is set
  on the **age**, not the **length**, of the queue: a queue of 500 messages that melts away in 10 seconds is not a
  problem; a single message that has been waiting for an hour is.
- **`outbox.failed` > 0:** a human has to look. It does not fix itself.

The label rule: **low cardinality**. Label values come from a small, fixed set (`outcome`, `reason`, `type`,
`source`). A user id, a PNR or a trip id is never a label; every new value is a new time series and bloats the
metric store. Individual records are the job of traces and logs.

A multi-replica detail: counters are counted per replica and summed (`sum`). The queue length, on the other hand,
is read from the database; every replica reports the **same** number. If you sum it, with three replicas you see
three times the value; the dashboard takes `max`.

### Grafana

`docker compose --profile observability up -d` starts `grafana/otel-lgtm`: OTel Collector, Prometheus (metrics),
Tempo (traces), Loki (logs) and Grafana in a single container. It is for development; in production these are
separate services. The dashboard lives in the repository as JSON (`observability/grafana/dashboards`) and is loaded
automatically at startup (provisioning). If a dashboard is built by clicking around and left on a server, nobody
knows what changed and why; as a file it is reviewed like code.

The rows on the dashboard: "Summary" (Request rate, p95 latency, 409 ratio, Payment success ratio, Outbox queue,
Permanently failed messages), "HTTP: request rate, latency, conflicts" (request rate and latency by endpoint, 409
ratio by endpoint, Response codes), "Seat holds and concurrency" (Held and released seats, Seat hold conflicts (by
reason)), "Payment" (Payment outcomes, Idempotent replays, Payment provider latency), "Outbox and e-mail" (Queue
length, Age of the oldest pending message, Delivery delay, Message outcomes, Expired reservations).

## Evidence

The integration tests run against a real SQL Server (Testcontainers) and a fake SMTP server that runs inside the
test (`tests/TripWise.IntegrationTests/BackgroundJobs`):

- `Running_job_expires_due_reservations_and_frees_their_seats_on_its_own`: the job runs on its own timer, the
  expired reservation becomes `Expired`, the seats are freed.
- `Parallel_job_instances_expire_each_reservation_and_release_each_seat_exactly_once`: several jobs at the same
  time; each reservation is closed once.
- `Two_api_replicas_processing_in_parallel_send_each_message_exactly_once`: two processors drain the same queue in
  parallel; the fake SMTP server receives each message exactly once.
- `Concurrent_claims_never_hand_the_same_row_to_two_claimers`: under a race the claim command never hands out the
  same row twice.
- `Transient_smtp_failure_is_retried_with_a_growing_delay_and_then_delivered_once`: SMTP returns `451`; the row is
  held back, the wait grows, and in the end it is delivered once.
- `Permanent_smtp_rejection_marks_the_row_failed_and_it_is_never_retried`: SMTP returns `550`; `FailedAt` is
  written.
- `Message_that_keeps_failing_is_marked_failed_after_the_attempt_limit`,
  `Row_claimed_by_a_crashed_processor_becomes_visible_again_when_the_lease_ends`,
  `Email_is_sent_in_the_same_trace_as_the_payment_request_that_queued_it`.

## If they ask this

**"Why do you need an outbox? Why not just send the e-mail when the payment is done?"**
You cannot write to two different systems (the database, SMTP) in a single transaction. If I save first and send
afterwards, a crash in between loses the e-mail; if I send first and save afterwards, a failed save means an e-mail
went out for a ticket that does not exist. The outbox puts the "to be sent" information into the same transaction
as the business data; either both exist or neither does.

**"Can an e-mail be sent twice?"**
Yes. If the send succeeds and the process crashes before the row is marked, it is sent again when the lease runs
out. That is the price of at-least-once delivery. Keeping the `Message-ID` stable reduces the effect; since the
e-mail is a notification it does no harm. Not sending it at all is worse.

**"What if two processors take the same row?"**
They cannot: selecting and marking are a single `UPDATE ... OUTPUT` command, with `UPDLOCK`. Thanks to `READPAST`
the second processor does not wait, it takes the next rows. There is a test for it.

**"The processor took the row and crashed. Does the row stay locked forever?"**
No; there is a lease, not a lock. `NextAttemptAt` points two minutes ahead, and when that time is up the row
becomes visible again. No cleanup job is needed.

**"What if the lease is shorter than the send?"**
The row becomes visible to a second processor and the e-mail can be sent twice. That is why the lease (2 min) is
much longer than the SMTP timeout (10 s). If the late first processor then tries to schedule a retry or mark the
row as failed, that write is rejected by the fencing condition (the `Attempts` match).

**"Is the order of messages preserved?"**
No, there is no guarantee: parallel processors and retries break the order. The ticket e-mail and the cancellation
e-mail can, rarely, arrive in reverse. If order were required, the messages of the same reservation would be
partitioned to a single processor (partition key), or the consumer would ignore the stale event.

**"Why polling and not event-driven?"**
SQL Server has no simple and reliable mechanism that wakes the application up when a table is written to (Service
Broker and `SqlDependency` exist, but they are fragile). Polling every 5 seconds is a single indexed query that
comes back empty most of the time; a 5-second delay is acceptable for an e-mail. If the delay mattered, the payment
request could nudge the processor with an in-memory signal (`Channel`); polling would still stay as the safety net.

**"Won't the outbox table grow forever?"**
It will. A cleanup job that deletes processed rows (e.g. older than 30 days) is needed; this project does not have
one, it is deliberately out of scope. Thanks to the filtered index the growth does not slow down the processor's
query.

**"What if the expiration job runs on two replicas at the same time?"**
Both read the same reservations; for each one the first writer wins and the second skips on the `RowVersion`
mismatch. I did not use a lock because the job is idempotent and correctness does not depend on it; a distributed
lock would have brought new kinds of failures.

**"When do you need a single owner (a leader)?"**
When the work cannot be made idempotent, or when it is expensive: sending a report to an external API once a day,
issuing invoices. Then I would use `sp_getapplock` (we already have SQL Server) or a Redis lock with a fencing
token.

**"What happens when a background job fails?"**
The error is caught inside the round, logged, and retried on the next round. If it were not caught, .NET would
stop the process. If it keeps failing, the metrics show it: the expired counter flattens, the outbox age grows.

**"What is the difference between a metric and a log? Why not log everything and count?"**
A log costs per event (storage, search); a metric has a fixed cost (one number, no matter how many requests come
in). Metrics for ratios, percentiles and alerts; logs and traces for "what happened in this request".

**"Why p95 and not the average?"**
The average hides the slow minority: if 95 requests take 50 ms and 5 requests take 5 s, the average is 300 ms and
nobody actually experienced 300 ms. p95 says "5% of users saw worse than this". That is why the histogram exists.

**"Trace sampling?"**
Here every request is traced (development). In production keeping all of them is expensive; you use head-based
sampling (e.g. 10%) or tail-based sampling (keep the failed and slow traces, sample from the rest). Metrics are not
sampled, so the ratios stay correct.

**"Do the logs go to Grafana too?"**
No; the logs are written to stdout as JSON and carry the trace id. In production a collector (e.g. Alloy, Fluent
Bit) ships the container logs to Loki. Having the application send its own logs over the network creates a
dependency that affects the application when the log destination is down.
