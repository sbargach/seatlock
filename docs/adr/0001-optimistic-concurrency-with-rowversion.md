# 1. Optimistic concurrency with rowversion on ShowtimeSeats

Date: 2026-11-26

## Context

When sales open, many people hit the same few seats at once, and the API can run as several instances. A check like "is this seat free? then save" in application code is not enough: two requests can both see the seat as free before either saves. The database has to make the final call.

A hold can contain several seats and must be all or nothing.

## Decision

Each seat of a showtime gets its own `ShowtimeSeats` row, created together with the showtime. The row holds the status (available, held, sold), the hold id and `HeldUntil`, plus a SQL Server `rowversion` column used as an EF Core concurrency token.

To hold seats, the API reads the rows, checks that they are free, changes them and calls `SaveChanges` once. Every `UPDATE` includes the version it read. If another request changed a row in between, the update hits zero rows, EF throws `DbUpdateConcurrencyException`, the transaction is rolled back and the API answers 409.

The default isolation level (read committed) is enough, because the rowversion check makes the update itself conditional.

## Alternatives considered

**Pessimistic locking (`UPDLOCK`, `HOLDLOCK` or serializable).** Lock the rows while reading so nobody else can touch them until we commit. This also works, but needs raw SQL hints or a stricter isolation level, keeps locks for longer, and makes requests queue up behind each other on popular seats. Deadlocks become more likely with multi-seat holds. When most requests for a hot seat are going to fail anyway, failing fast is better than waiting.

**Unique constraint on a bookings table.** Insert a row per (showtime, seat) into a bookings table with a unique index, and let the duplicate-key error decide the winner. Simple for "sold", but awkward for holds that expire: an expired hold still blocks the unique index until something deletes it, so you need a cleanup job before seats free up. With a status row per seat, an expired hold is just a row with `HeldUntil` in the past and the next hold overwrites it.

## Consequences

- Correctness doesn't depend on how many API instances run; it all happens in one `UPDATE` per seat.
- Losers of a race get a quick 409 instead of waiting on locks.
- A conflict is not retried automatically. For a seat that someone else just took that's the right answer anyway.
- Creating a showtime writes one row per seat (around 100-200), which is fine at this size.
- Expired holds stay in the table as "held" until overwritten. Reads have to apply the expiry rule (`HeldUntil <= now` means available). A cleanup step can come later without changing this decision.
