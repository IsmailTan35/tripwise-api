# Idempotent payment

## Problem

A payment request can get lost on the network, time out, or the user can press the button twice. When the client
cannot tell whether the request went through, the only thing it can do is send it again. If the server treats every
incoming request as a new payment, the card is charged twice.

An **idempotent** operation is one whose result is the same whether you do it once or ten times. `GET` and `PUT` are
like that by nature; `POST /payments` is not. Making it idempotent is our job.

There are four separate holes to close:

1. The same request arrives twice in a row (a retry).
2. The same request arrives twice **at the same time** (a race).
3. The user double-clicks and the client generates a **different** key for each click.
4. The charge is made but we cannot write the result (timeout, crash, the seat being lost).

## Contract

`POST /api/reservations/{id}/payments`, the `Idempotency-Key` header is required (the client generates it once per
payment **attempt**, e.g. a UUID, and sends the same one on retries).

| Situation | Response |
|---|---|
| Key missing or invalid | 400 |
| First request, card accepted | 200 + the payment and the confirmed reservation |
| Same key + same request (work finished) | The same response as the first one + `Idempotent-Replayed: true` |
| Same key + same request (work in progress) | 409 `payment.in_progress` |
| Same key + **different** request | 422 `idempotency.key_reused` |
| Card declined | 402 `payment.declined` (stored; the same key returns the same decline) |
| Provider did not respond | 503 `payment.gateway_timeout` (not stored; retried with the same key) |
| Reservation changed while the charge was in flight | 409 `payment.reservation_changed` (the charge is refunded) |

The reasoning behind the status codes:

- **422, not 409** (key mismatch): 409 says "try again in a moment, it may work". Here retrying does not change the
  outcome; the client used the key incorrectly and has to generate a new one.
- **409** (work in progress): it really is a temporary conflict; a client that retries with the same key eventually
  gets the stored response.
- **402** (card declined): the request is correct, the server is healthy, the payment could not be taken. Stripe also
  uses 402 for card errors. `PaymentRequired` was added to the project's error types.
- **503** (timeout): the outcome is unknown; saying "failed" would be a lie.

The question "is it the same request" is answered not with the raw bytes of the body but with a SHA-256 hash built
from the fields (`PaymentRequestHash`): the reservation id + the card fields. This way a difference in JSON whitespace
or in the separators of the card number does not count as a "different request".

## Solution: four steps, a separate protection at each step

Code: `src/TripWise.Application/Features/Payments/PaymentService.cs`.

### 1. Claim the key

The `IdempotencyRecord` row is **inserted directly**; there is a unique index on `(UserId, Key)`.

"Check first, insert if missing" is not done, because that too is a check-then-act race: two requests check at the
same time and both see "missing". With a direct insert the database settles the race: one inserts, the other gets a
uniqueness violation (error 2601). The request that gets the violation reads the existing row and falls into one of
the four cases in the table.

This closes holes 1 and 2.

### 2. Claim the reservation

If the keys are different, step 1 catches nothing. So before going on to the charge, a `Payment` row in the `Pending`
state is written, and the `Payments` table has this index:

```sql
CREATE UNIQUE INDEX IX_Payments_ReservationId_Pending ON Payments (ReservationId) WHERE Status = N'Pending';
```

"A reservation can have at most one pending payment at a time." The second request cannot write this row and gets a
409 without ever reaching the provider. This closes hole 3. (I added a migration for this index:
`AddPendingPaymentGuard`.)

### 3. Charge

During the provider call there is **no open database transaction**. The external call can take seconds; holding a
connection and locks for that long means a slow payment provider also locks up the database. That is why the rows of
steps 1 and 2 are committed first and separately; "claiming" is expressed by a written row, not by a lock.

The provider also receives an idempotency key (`tripwise:<user>:<key>`). Real providers (Stripe, iyzico) do not make
a new charge for a second charge request with the same key, they return the first one; the fake service behaves the
same way. This closes half of hole 4.

### 4. Confirm

In a single transaction:

- `Payment` → `Succeeded`, the provider reference
- `Reservation` → `Confirmed`, ticket numbers (`TW-<PNR>-01`, …)
- `TripSeat` → `Sold`
- `OutboxMessage` (`ticket.issued`)
- `IdempotencyRecord` → the stored response

Either all of them are written or none. "The reservation was confirmed but the response was not stored" or "the
ticket was issued but the e-mail was not queued" cannot happen.

## Why the outbox exists

Sending the e-mail inside the payment request causes two problems: if SMTP is slow the payment response is delayed;
if SMTP fails you either have to roll back the payment (absurd) or lose the e-mail. Putting the message on a queue
(e.g. RabbitMQ) carries the same problem: the database commit and the write to the queue are **two separate
systems**, and the two cannot be atomic together.

The outbox pattern: the message to be sent is written to a table in the **same database transaction** as the business
data. A separate job reads this table, sends the messages and marks them. Delivery is at-least-once; if the job
crashes it sends again, so the receiving side has to be idempotent as well. The payment code only writes the row; the
job that sends it (`OutboxProcessorJob`) is covered in
[10-background-jobs-and-observability.md](10-background-jobs-and-observability.md).

## The race condition step by step

Two concurrent requests with the same key (A and B):

| Step | A | B | Database |
|---|---|---|---|
| 1 | `INSERT IdempotencyRecords` → succeeds | | record: no response ("in progress") |
| 2 | | `INSERT IdempotencyRecords` → **uniqueness violation** | |
| 3 | | Reads the record: same hash, no response → **409** `payment.in_progress` | |
| 4 | `INSERT Payments (Pending)` | | pending payments: 1 |
| 5 | Provider: charge | | |
| 6 | Single transaction: payment, reservation, seats, outbox, stored response | | record: response 200 |
| 7 | **200** | | |
| 8 | | Retries with the same key → stored response, **200** + `Idempotent-Replayed` | |

A double click with different keys (A: key K1, B: key K2): both pass step 1. At step 4 one of them writes the
`Pending` row; the other gets an `IX_Payments_ReservationId_Pending` violation, deletes its own idempotency record
(the key is not burned) and returns 409. A single request goes to the provider.

## The charge was made but we could not write it

There is no distributed transaction between the external system and the database; so the "the money was taken, the
sale could not be written" situation **cannot be removed** by design, it can only be handled. It takes three forms:

**The provider did not respond (timeout).** The charge may have been made, or not. The response is not stored, the
idempotency record is deleted, and 503 is returned. The client retries with the same key; because the same key goes
to the provider, if the charge was made that charge is returned, and if it was not, it is made now. The fake
service's `4000 0000 0000 0051` card simulates exactly this: on the first call it takes the money and "loses" the
response.

**The seat was lost while the charge was in flight.** If the payment started in the last seconds of the hold, the
hold can expire while waiting for the provider's response and someone else can take the seat. The `SaveChanges` of
step 4 fails with a `RowVersion` conflict. In that case **compensation** runs: the charge is refunded at the
provider, the payment becomes `Refunded`, the outcome is stored in the idempotency record and 409 is returned. The
key of the refund call is tied to the payment id (`refund:<paymentId>`); it cannot be refunded twice.

**The process crashed.** The idempotency record stays in the "in progress" state. If the record is older than 60
seconds (`Payments:ProcessingTimeoutSeconds`) a new request takes the operation over, with a single conditional
`UPDATE` (`WHERE Id = … AND ResponseStatusCode IS NULL AND CreatedAt = @old`); of two requests trying to take over
at the same time, only one updates 1 row. The request that takes over goes to the provider with the same key.

## Known gaps (an honest list)

- **There is no reconciliation job.** If the client never retries after a timeout and the charge was made, the money
  has been taken but no ticket has been issued. In a real system this is closed by the provider's webhook or by an
  "ask the provider about payments with an unknown outcome" job. The `Payment` rows (`Failed: gateway_timeout`) are
  there in a form that can be the input of that job; the job has not been written.
- **The compensating refund can fail too.** In that case the payment stays `Succeeded` and a log entry at `Critical`
  level is written; manual intervention is needed.
- **If the owner assumed "dead" is alive.** A process that pauses for longer than 60 seconds and then wakes up may
  try to continue an operation that has been taken over (the classic problem of distributed locks). Both get the
  same charge from the provider; one confirms, the other cannot write the same provider reference a second time
  (unique index) and backs off **without refunding**. This path exists in the code but has not been exercised by a
  test.
- **The card number reaches the API.** In a real system the card details go from the browser straight to the
  provider and the API only sees a token; that is how the PCI DSS scope is narrowed. Here the number passes through
  the API because the fake service recognises the card by its number. It is not stored and not written to the logs;
  the idempotency record holds only the hash of the request.
- **Idempotency records are never deleted.** A real system would have a retention period such as 24 hours and a job
  that cleans them up.

## Options tried and rejected

**"Check first, insert if missing".** A race: both requests see "missing". A unique index + a direct insert solves it.

**A key lock in Redis with `SET NX`.** It is fast, but the lock and the business data live in separate systems:
storing the response and confirming the reservation cannot go into the same transaction. If Redis is lost, the
"was this key processed" information is lost too and a second charge becomes possible. When money is involved, the
record has to live in the same place as the record of the money.

**Doing the whole operation in a single transaction (including the provider call).** It solves the races on its own,
but the transaction stays open for the duration of the external call. If the provider does not respond for 10
seconds, locks and a connection are held for 10 seconds.

**A per-reservation lock with `sp_getapplock`.** The same drawback: the lock has to be held for the duration of the
transaction, which again means an open transaction during the external call. (It is used on the catalog side for
trip overlaps; there is no external call there.)

**Relying on `Reservation.RowVersion` alone.** On a double click both requests go on to charge, and one of them gets
a conflict while confirming. There is no double sale, but there is a double **charge**, and a refund is needed. The
`Pending` index moves the conflict to before the charge.

**Not storing the card decline.** A retry with the same key would send a second authorization request to the bank.
A decline is a definite outcome; it is stored. Trying another card is a different request anyway and needs a new key.

## The fake payment service

`src/TripWise.Infrastructure/Payments/FakePaymentGateway.cs`, behind `IPaymentGateway`. The behaviour is determined by
the card number; there is no randomness:

| Card | Behaviour |
|---|---|
| `4242 4242 4242 4242` (and every valid number not in the list) | Succeeds |
| `4000 0000 0000 0002` | Declined (`card_declined`) |
| `4000 0000 0000 9995` | Declined (`insufficient_funds`) |
| `4000 0000 0000 0044` | Never responds; no charge |
| `4000 0000 0000 0051` | The charge is made, the response is lost; the next call with the same key returns the charge |
| `4000 0000 0000 0069` | Succeeds but slowly (1.5 s); for race tests |
| Any card whose expiry date has passed | Declined (`expired_card`) |

## Evidence

`tests/TripWise.IntegrationTests/Reservations/PaymentIdempotencyTests.cs` (real SQL Server). The "single charge" claim
is verified both from our own table and from the list of charges kept by the fake provider.

- `Parallel_requests_with_the_same_key_charge_exactly_once`: 12 concurrent requests, the same key, the slow card.
  Exactly 1 charge at the provider; the responses are only 200 (all with the same body) or 409 `payment.in_progress`;
  a single payment row, a single outbox message.
- `Parallel_requests_with_different_keys_for_one_reservation_charge_exactly_once`: 12 concurrent requests, 12
  different keys. Exactly 1 charge, exactly 1 × 200.
- `Same_key_and_same_request_replays_the_stored_response_without_a_second_charge`: the body is byte-for-byte the same.
- `Same_key_with_a_different_request_returns_422_and_charges_nothing_more`.
- `Declined_card_returns_402_is_replayed_for_the_same_key_and_does_not_extend_the_hold`.
- `Gateway_timeout_returns_503_and_the_same_key_can_be_retried_without_a_double_charge`: the charge whose response
  was lost remains a single charge when retried with the same key.
- `Charge_is_refunded_when_the_seat_is_lost_while_the_gateway_call_is_in_flight`: compensation; a full refund,
  nothing is written halfway.
- `Abandoned_in_progress_record_is_taken_over_after_the_processing_timeout`: taking over a crashed operation.
- `Successful_payment_confirms_the_reservation_issues_tickets_and_writes_the_outbox_row`.

## If they ask this

**"Why does the client generate the key and not the server?"**
The client is the one that retries; only it knows that "this is the same request as the one a moment ago". If the
server derived the key from the body, it could not tell apart two separate payments the user made on purpose (same
card, same amount).

**"If the same key arrives with a different body, why don't you return the stored response?"**
The client would have asked for something different but received the result of something old, and it would not
notice. Returning an error makes the broken client visible.

**"Is exactly-once possible?"**
No; delivering an operation exactly once over a network cannot be guaranteed. What is done: send at least once + make
the receiver idempotent. From the outside the result looks "effectively exactly once". In the payment the receiver is
the provider (the key); in the outbox the receiver is the e-mail job.

**"What if the provider does not support idempotency?"**
Then charging again after a timeout is not safe. The thing to do is to first ask the provider "is there a charge with
this order number" (most providers offer a query by order number) and act on the answer. A query method would have to
be added to the `IPaymentGateway` interface.

**"Why 402 and not 400 or 422?"**
400 says "your request is malformed"; it is not. 422 is defensible too, and at this endpoint it is already used for
the key mismatch; being able to tell the two apart by status code is easier for the client. Since every error also
carries a `code` field, the client does not depend on the status code either.

**"Why don't you make the second request wait while the operation is in progress?"**
Making it wait means holding an open connection and a thread; when the provider slows down, the waiters pile up.
Returning immediately with 409 gives control to the client (it retries after a short wait and gets the stored
response).

**"Why doesn't a failed payment extend the hold?"**
That is the rule in the policy document. If it did, someone who keeps trying with an invalid card could lock the seat
indefinitely.

**"What happens if the client drops the connection?"**
Once the key has been claimed, the request's `CancellationToken` is not used: being left halfway between charging and
confirming is worse than completing. The provider call has its own timeout (`Payments:GatewayTimeoutMilliseconds`).
The client does not get the response, retries with the same key and sees the stored response.

**"On cancellation, how is the refund not made twice?"**
The refund key is derived from the payment id; two concurrent cancellations produce a single refund at the provider.
On the database side the second cancellation gets a `Reservation.RowVersion` conflict. The order is deliberately
"provider first, then database": if it were the other way round and the provider call failed, the user would have
been told "refunded" while the money had not gone back.
(`CancellationAndRefundTests.Parallel_cancellations_of_a_paid_reservation_refund_exactly_once`.)
