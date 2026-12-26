# seatlock

Cinema seat booking API in .NET 10. The goal: when tickets for a premiere go on sale and everyone wants row F in the middle, no seat ever gets sold twice, even with several API instances running.

## Status

Phase 1 is done: you can list showtimes, look at the seat map, hold seats for a few minutes, confirm (fake payment) or release them. Two people grabbing the same seat at the same moment is covered by tests with 50 concurrent requests against a real SQL Server.

Phase 3 is done too: when a hold runs out, a Service Bus message puts the seats back.

Phase 2 is still halfway: the API runs as a container, has health checks a hosting platform can use, retries when the database connection drops and has a separate migrator image that runs before it. The Azure setup is written down in Bicep and CI pushes both images to GitHub's container registry, but there's no pipeline that deploys them yet.

## The plan

1. ~~Seats, showtimes and bookings with EF Core and SQL Server. A seat can be held for a few minutes while you "pay" and only one person can get it. Tested with lots of concurrent requests.~~ Done in 0.2.0.
2. Deploy to Azure. Container and health checks done in 0.3.0, retries on transient database errors in 0.4.0, a migrator image in 0.5.0, the Azure setup in Bicep in 0.6.0, images on GHCR in 0.7.0. Deploying from CI is next.
3. ~~Expiring holds through a message queue, so a seat frees up again when someone walks away.~~ Done in 0.8.0.

I'll update this list as things actually get built.

## How it works

Every seat of every showtime has its own row in `ShowtimeSeats` with a status (available, held, sold). Those rows are created when the showtime is created, so there is always exactly one row to fight over per seat. That's the whole trick: the question "is F7 free?" and the change "F7 is now mine" are about the same row.

Each row has a SQL Server `rowversion` column, which changes on every update. EF Core uses it as a concurrency token: when it saves a hold, the `UPDATE` only matches if the version is still the one we read. When two requests race for F7:

1. Both read F7 as available, with the same version.
2. Both try to update it. SQL Server lets one through first; its update bumps the version.
3. The second update matches zero rows, EF throws `DbUpdateConcurrencyException`, and the API returns 409.

A hold for several seats is one `SaveChanges`, so one transaction. If any of the seats was taken in the meantime, none of them are held. Because the check happens in the database and not in memory, it works the same with one API instance or ten.

Holds expire by time: a held seat with `HeldUntil` in the past just counts as available. Time comes from `TimeProvider`, so tests can fast-forward the clock.

The row itself is cleaned up through Azure Service Bus. Saving a hold also schedules a message for the moment it expires, and `HoldExpiryConsumer` then sets the seats back to available. The `UPDATE` only matches seats that are still in that hold and past their time, so a message that comes twice, or after you paid, does nothing. If the message gets lost, the seat is still bookable, because the time check decides and not the queue. A message without a readable hold id goes straight to the dead-letter queue, because trying it again won't help. More on that in [docs/adr/0002-expire-holds-with-scheduled-messages.md](docs/adr/0002-expire-holds-with-scheduled-messages.md).

The code for this is in `Booking/HoldService.cs`. The endpoints in `Endpoints/HoldEndpoints.cs` only read the request, call the service and turn what it returns into a status code. The service returns a small result type per action (`Created`, `SeatsTaken`, `Expired` and so on) instead of throwing, because a taken seat is a normal outcome, not an error. There's no interface in front of it: there is one implementation and the tests run against a real database anyway.

There's a short write-up of why I went with this and not locking in [docs/adr/0001-optimistic-concurrency-with-rowversion.md](docs/adr/0001-optimistic-concurrency-with-rowversion.md).

## Endpoints

| Method | Path | What it does |
| --- | --- | --- |
| GET | `/showtimes` | Upcoming showtimes with the number of free seats |
| GET | `/showtimes/{id}/seats` | Seat map: every seat with its status |
| POST | `/showtimes/{id}/holds` | Hold seats, body `{ "seats": ["F7", "F8"] }`, max 10 |
| POST | `/holds/{holdId}/confirm` | "Pay" and turn the hold into sold seats |
| DELETE | `/holds/{holdId}` | Give the seats back |
| GET | `/health/live` | Is the process up |
| GET | `/health/ready` | Can it reach SQL Server and is the database migrated, 503 if not |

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

Quickest way, only Docker needed:

```bash
docker compose up --build
```

Or with the .NET 10 SDK, running only the database and the Service Bus emulator in Docker:

```bash
docker compose up -d sql servicebus
dotnet run --project src/Seatlock.Api
```

With `docker compose up --build` you'll see a `migrate` container start, create the tables and exit before the API starts. Either way the API is on http://localhost:5080/showtimes and the OpenAPI document is at http://localhost:5080/openapi/v1.json. SQL Server runs on port 14333 with a throwaway local password (see `docker-compose.yml`). In development the API applies the migrations on startup and adds some demo data: two auditoriums and a few showtimes tomorrow with made-up movies.

The Service Bus emulator needs about 20 seconds to start. Until then the API logs connection errors, and holds work but their message is skipped.

To see a hold expire without waiting 8 minutes, run the API with `Seatlock__HoldDuration=00:00:10`. A few seconds after the hold runs out it logs `Hold ... expired, 2 seat(s) released.`

## Running it somewhere real

The `Dockerfile` builds two images, both without a shell or package manager and running as a non-root user: the API (the default) and a migrator (`--target migrator`). Outside development two things are different:

- **The app doesn't migrate its own database.** With several instances starting at once, they would all try to run the same migration, and a failed migration halfway through a rollout is hard to clean up. That's the migrator's job. It's an EF Core migration bundle: one executable with all migrations in it, which brings the database up to date and exits. The deploy runs it first and only starts the new API version when it exits with 0. If it fails, the old version keeps running on the old schema.
- **Two health checks.** `/health/live` only says the process answers, so the platform restarts it when it hangs. `/health/ready` also checks SQL Server, so an instance that can't reach the database stops getting traffic. It also looks in `__EFMigrationsHistory` for the newest migration this version knows about, so if the migrator didn't run, the new version never gets traffic instead of failing every request. A database that is ahead is fine: that's the old version still running right after the migrator ran for the next one. The database check is deliberately not part of live: if SQL Server has a hiccup you don't want every instance restarted at once.

A cloud database also drops a connection now and then, during a failover or maintenance. So database calls are retried with Polly. I plugged it in as EF Core's execution strategy (`PollyExecutionStrategy`), so it covers every query and every `SaveChanges` without wrapping each call by hand. It only catches a `SqlException` with an error number from a short list in `SqlRetryPipeline`: timeouts, deadlocks, dropped connections and the Azure SQL "busy" or "moving to another node" errors. A broken query or a seat someone else just took (a concurrency conflict) fails straight away. Every retry logs a warning with the error number, so you can see it happening.

How hard it retries is in `appsettings.json`:

```json
"SqlRetry": {
  "MaxRetryAttempts": 3,
  "MaxDelay": "00:00:05"
}
```

The wait starts at 1 second and doubles, with a bit of randomness so instances don't all retry at the same moment, until it hits `MaxDelay`. I kept it short because someone is waiting for the answer. On a server you can override it with `SqlRetry__MaxRetryAttempts` like any other setting. The readiness check skips the retries and gives up after 3 seconds, because the platform asks again a few seconds later anyway.

Retries are safe here because every write is a single `SaveChanges` or a single `UPDATE`, so a retry redoes the whole thing. There's one case they don't cover, see the known limitations.

The connection string comes from configuration, so on a server you set `ConnectionStrings__Seatlock` as an environment variable or secret. The migrator reads the same setting, so there's one secret for both. The API also needs `ServiceBus__ConnectionString`, or `ServiceBus__fullyQualifiedNamespace` when it logs in with an identity.

About the migrator:

- It runs the API's startup code up to the point where the app would start, to get the DbContext with the same settings. That's also why the image needs the ASP.NET runtime and not just the plain .NET one.
- Running it on a database that's already up to date does nothing. If two run at the same time, EF Core takes a lock in the database, so the second one waits and then finds nothing left to do.
- A wrong password takes about a minute to fail, because EF keeps trying for a while in case the database was only just created.
- Every migration has to work with the version of the API that is still running, because the migrator runs before the new version is out. Renaming or dropping a column takes two releases: first stop using it, then remove it.

CI also uploads `migrate.sql`, the same migrations as plain SQL, so you can read what the migrator will do before it does it.

Migrations are made with the local `dotnet-ef` tool:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project src/Seatlock.Api --output-dir Data/Migrations
```

## Azure

`infra/main.bicep` describes what runs on Azure:

- The API as a Container App, scaling from 0 to 3 instances. The platform uses `/health/live` to restart it and `/health/ready` to decide if it gets traffic.
- The migrator as a Container Apps job that you start by hand before rolling out a new API image, the same order as in `docker-compose.yml`.
- A Service Bus queue for expired holds. It has a scale rule on the API, so an expired hold also wakes it up when it's scaled to zero.
- A serverless Azure SQL database that pauses after an hour without use. With the free offer on, it pauses instead of billing when the monthly free amount is used up.

There's no password in this setup. SQL Server only accepts Entra ID logins, and the API and the migrator each have their own managed identity. The connection string just says which identity to use and SqlClient gets the token itself, so the connection string isn't even a secret. Two identities instead of one, because the migrator needs to create tables and the API doesn't: if the API ever leaks a token, it can't drop the schema.

Service Bus works the same way: access keys are switched off and the API uses its identity. It gets the Data Owner role, but only on this one queue. Sending and receiving would need less, but the scale rule reads the queue length and that takes manage rights. Creating that role assignment means whoever deploys needs Owner or User Access Administrator on the resource group.

The firewall allows "Azure services", which is broader than just this app. With Entra-only login that's still fine for a demo. A private endpoint would close it off completely, but needs a VNet and costs more.

Every push to `main` puts both images on GHCR, tagged with the version from `Directory.Build.props` and with the commit (`sha-<7 chars>`). There's no `latest`, a deploy should say exactly which image it rolls out. Container Apps pulls them without credentials, so the two packages have to be public (once, under the package settings on GitHub). The version tag gets overwritten if `main` changes without a version bump, the `sha-` tag never does.

A first deploy, roughly:

```bash
az group create -n rg-seatlock -l westeurope
az deployment group create -g rg-seatlock -f infra/main.bicep \
  -p apiImage=ghcr.io/sbargach/seatlock-api:0.8.1 migratorImage=ghcr.io/sbargach/seatlock-migrator:0.8.1 \
     sqlAdminLogin=<your Entra user> sqlAdminObjectId=$(az ad signed-in-user show --query id -o tsv) \
     adminIpAddress=$(curl -s https://ifconfig.me)

# once: create the database users for the two identities
sqlcmd -S <sqlServer output> -d seatlock --authentication-method ActiveDirectoryDefault -i infra/grant-access.sql

# then on every release: migrate first, API after
az containerapp job start -g rg-seatlock -n caj-seatlock-migrate
```

Until the migrator has run, `/health/ready` says 503 and the API gets no traffic. That's the readiness check from 0.5.0 doing its job.

## Tests

```bash
dotnet test
```

Docker has to be running: the tests start their own SQL Server and Service Bus emulator with Testcontainers (no need for `docker compose` here). All database tests share those containers, and every test creates its own showtime so they don't get in each other's way. The health tests for a missing database point at a port where nothing listens.

## Known limitations

- If Service Bus is down while you hold a seat, that hold isn't cleaned up. It still expires by time, but the row says "held" until someone else takes the seat.
- Payment is fake. Confirm just marks the seats as sold.
- No authentication yet, so anyone with a hold id can confirm or release it.
- If the connection drops right after SQL Server committed a hold, the retry sees its own change as someone else's and you get a 409, while the seats sit in a hold nobody has the id of until it expires. Confirm doesn't have this problem, because confirming twice already gives the same answer. There's a test for both (`RetryTests`).
- If a hold expires and someone else takes one of its seats, confirming the old hold gives 404 rather than 410, because the seat no longer remembers the old hold.
