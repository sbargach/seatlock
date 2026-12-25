# 2. Expire holds with a scheduled Service Bus message

Date: 2026-12-22

## Context

A hold that runs out counts as available, because every read and write compares `HeldUntil` with the clock (see [ADR 1](0001-optimistic-concurrency-with-rowversion.md)). That keeps bookings correct, but the row says "held" until someone else takes the seat. Anything that looks at the status without knowing the rule gets it wrong, and nothing happens at the moment a hold expires, so there's nowhere to hook in "seat F7 is free again" later.

On Azure the API scales to zero, so a timer inside the API only runs when there happens to be traffic.

## Decision

After saving a hold, the API schedules a message on a Service Bus queue for just after the hold expires. The API also consumes that queue and sets the seats back to available with one `UPDATE`, only where the hold id still matches, the seat is still held and the time has passed. The queue has a scale rule, so an expired hold wakes the API when it's scaled to zero.

The message is housekeeping. The time check stays, and it is what decides whether a seat is free.

## Consequences

- A message can arrive twice or after a confirm, and the `UPDATE` then matches zero rows. So confirming or releasing doesn't need to cancel the message.
- The hold and the message aren't saved in one transaction. If the API crashes in between or Service Bus is down, the message is lost and that row stays "held" until the next hold overwrites it, like before. The seat can still be booked. That's why there is no outbox. If a message ever triggers something that must happen, like an email or a refund, this needs one.
- While Service Bus is unreachable, holding a seat takes up to 3 seconds longer, because the API waits that long before giving up on the message.
- The message is scheduled 5 seconds late on purpose. Service Bus uses its own clock, and a message that arrives early would find a hold that hasn't expired yet.
- An expired seat keeps its old hold id, so confirming too late still gives 410 and not 404.

## Alternatives considered

**A timer that runs one `UPDATE` every minute.** Less code and no broker, and the better choice for an API that is always on. Here it would mean paying for an instance that never scales to zero, or adding a separate scheduled job.

**A separate worker service.** It would scale apart from the API, but needs a third image and a shared project for the data model, all to run one `UPDATE`. The consumer is a hosted service, so it can move out later if the queue gets busy enough to bother the API.
