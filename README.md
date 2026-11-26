# seatlock

Cinema seat booking API in .NET 10. The goal: when tickets for a premiere go on sale and everyone wants row F in the middle, no seat ever gets sold twice, even with several API instances running.

## Status

Phase 1 is done: you can list showtimes, look at the seat map, hold seats for a few minutes, confirm (fake payment) or release them. Two people grabbing the same seat at the same moment is covered by tests with 50 concurrent requests against a real SQL Server.

## The plan

1. ~~Seats, showtimes and bookings with EF Core and SQL Server. A seat can be held for a few minutes while you "pay" and only one person can get it. Tested with lots of concurrent requests.~~ Done in 0.2.0.
2. Deploy to Azure.
3. Expiring holds through a message queue, so a seat frees up again when someone walks away.

I'll update this list as things actually get built.

## How it works

Every seat of every showtime has its own row in `ShowtimeSeats` with a status (available, held, sold). Those rows are created when the showtime is created, so there is always exactly one row to fight over per seat. That's the whole trick: the question "is F7 free?" and the change "F7 is now mine" are about the same row.

Each row has a SQL Server `rowversion` column, which changes on every update. EF Core uses it as a concurrency token: when it saves a hold, the `UPDATE` only matches if the version is still the one we read. When two requests race for F7:

1. Both read F7 as available, with the same version.
2. Both try to update it. SQL Server lets one through first; its update bumps the version.
3. The second update matches zero rows, EF throws `DbUpdateConcurrencyException`, and the API returns 409.

A hold for several seats is one `SaveChanges`, so one transaction. If any of the seats was taken in the meantime, none of them are held. Because the check happens in the database and not in memory, it works the same with one API instance or ten.

Holds expire by time: a held seat with `HeldUntil` in the past just counts as available. Nothing cleans it up yet, the next hold simply overwrites it. Time comes from `TimeProvider`, so tests can fast-forward the clock.

There's a short write-up of why I went with this and not locking in [docs/adr/0001-optimistic-concurrency-with-rowversion.md](docs/adr/0001-optimistic-concurrency-with-rowversion.md).

## Endpoints

| Method | Path | What it does |
| --- | --- | --- |
| GET | `/showtimes` | Upcoming showtimes with the number of free seats |
| GET | `/showtimes/{id}/seats` | Seat map: every seat with its status |
| POST | `/showtimes/{id}/holds` | Hold seats, body `{ "seats": ["F7", "F8"] }`, max 10 |
| POST | `/holds/{holdId}/confirm` | "Pay" and turn the hold into sold seats |
| DELETE | `/holds/{holdId}` | Give the seats back |

Errors are ProblemDetails: 400 for a bad seat list, 404 for an unknown showtime or hold, 409 when a seat is taken, 410 when you try to confirm an expired hold.

A quick run through it:

```bash
# hold two seats for showtime 1
curl -X POST http://localhost:5080/showtimes/1/holds \
  -H "Content-Type: application/json" \
  -d '{"seats":["F7","F8"]}'
# 201 {"holdId":"e835f299-...","seats":["F7","F8"],"expiresAt":"..."}

# someone else tries F8 -> 409 "Already taken: F8."
curl -X POST http://localhost:5080/showtimes/1/holds \
  -H "Content-Type: application/json" \
  -d '{"seats":["F8"]}'

# pay
curl -X POST http://localhost:5080/holds/e835f299-.../confirm

# check the seat map
curl http://localhost:5080/showtimes/1/seats
```

## Run it

You need the .NET 10 SDK and Docker.

```bash
docker compose up -d
dotnet run --project src/Seatlock.Api
```

SQL Server runs on port 14333 with a throwaway local password (see `docker-compose.yml`). In development the API applies the migrations on startup and adds some demo data: two auditoriums and a few showtimes tomorrow with made-up movies.

Then open http://localhost:5080/showtimes. The OpenAPI document is at http://localhost:5080/openapi/v1.json.

Migrations are made with the local `dotnet-ef` tool:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project src/Seatlock.Api --output-dir Data/Migrations
```

## Tests

```bash
dotnet test
```

Docker has to be running: the tests start their own SQL Server container with Testcontainers (no need for `docker compose` here). All database tests share one container, and every test creates its own showtime so they don't get in each other's way. The health check test doesn't need a database.

## Known limitations

- Expired holds are not cleaned up. They count as free, but the row still says "held" until someone else holds the seat. Cleaning up through a queue is phase 3.
- Payment is fake. Confirm just marks the seats as sold.
- No authentication yet, so anyone with a hold id can confirm or release it.
- If a hold expires and someone else takes one of its seats, confirming the old hold gives 404 rather than 410, because the seat no longer remembers the old hold.
