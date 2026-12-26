# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.8.1] - 2026-12-26

### Fixed
- An expiry message without a readable hold id goes straight to the dead-letter queue. Broken JSON used to be retried 10 times first, and a message with no id was silently dropped.
- Holding or selling a seat that isn't allowed threw a `NullReferenceException` instead of the real error when the `Seat` wasn't loaded.

### Added
- A test that the showtime list and the seat map agree on the exact moment a hold ends. One checks it in SQL and the other in memory.

## [0.8.0] - 2026-12-22

### Added
- Expired holds are cleaned up. Every hold schedules a message on a Service Bus queue, and when it arrives the seats go back to available. Before, the row kept saying "held" until someone else took the seat.
- `docker compose` runs the Service Bus emulator, and the tests use it too.
- Bicep for the Service Bus queue, with a scale rule that wakes the API when a hold expires. The API logs in with its managed identity, there are no keys.
- ADR 2, on why this is a queue and why there's no outbox.

### Changed
- `ServiceBus` is a required setting now. For local development it's already filled in, but `dotnet run` needs `docker compose up -d sql servicebus`.
- `ShowtimeSeat` guards its own state: the setters are private, and holding a taken seat or selling a seat that isn't held throws.
- Tidied up: fewer comments, the expiry rule lives in one class, and tests that move the clock use their own.

## [0.7.0] - 2026-12-19

### Added
- CI pushes the API and migrator images to GHCR on every push to `main`, tagged with the version and the commit (`sha-1a2b3c4`). Pull requests still only build them.
- The images carry the repository as their source label, so the packages show up on the repo page.

There's deliberately no `latest` tag. The packages have to be made public once by hand, because Container Apps pulls them without credentials.

## [0.6.0] - 2026-12-13

### Added
- `infra/main.bicep`, the Azure setup as code: a Container Apps environment with the API as a container app and the migrator as a manual job, and a serverless Azure SQL database. The API's liveness and readiness probes point at `/health/live` and `/health/ready`.
- No database password anywhere. SQL Server only accepts Entra ID, and the API and the migrator each log in with their own managed identity. The migrator may change the schema, the API only reads and writes rows.
- `infra/grant-access.sql` to create those two database users once after the first deploy, because Bicep can't reach inside the database.
- CI lints the Bicep file.

Nothing is deployed from CI yet, and the images aren't pushed to a registry yet. That's the next step.

## [0.5.1] - 2026-12-12

### Changed
- The hold logic moved out of the endpoints into `HoldService`. The endpoints now only deal with HTTP: they call the service and turn its result into a status code. The API behaves exactly the same, the existing tests didn't change.

## [0.5.0] - 2026-11-29

### Added
- A second image, the migrator (`docker build --target migrator`). It applies the EF Core migrations to the database in `ConnectionStrings__Seatlock` and exits, with exit code 1 if that fails. Running it twice is fine, the second time there's nothing to do.
- CI builds the migrator image next to the API image.

### Changed
- `docker compose up` runs the migrator first and only starts the API after it finished successfully, the same order a deploy will use.
- `/health/ready` also checks that the database has the newest migration this version knows about. Before, an instance on a database where the migrator never ran said it was ready and then answered every request with a 500.

## [0.4.0] - 2026-11-29

### Added
- Database calls are retried with Polly when SQL Server returns a transient error, like a timeout, a deadlock or an Azure SQL failover. Other SQL errors fail straight away. Every retry is logged with the SQL error number.
- `SqlRetry` section in `appsettings.json` with `MaxRetryAttempts` (default 3) and `MaxDelay` (default 5 seconds), checked on startup.

### Changed
- `/health/ready` checks the connection without those retries and with a 3 second timeout. Before, with SQL Server down, it took about 17 seconds to answer 503.

## [0.3.0] - 2026-11-29

### Added
- Dockerfile, so the API runs as a container. `docker compose up --build` now starts SQL Server and the API together, with demo data.
- `/health/ready`, which also checks that SQL Server is reachable and returns 503 when it isn't.
- CI builds the Docker image and produces an idempotent `migrate.sql`, because outside development the app doesn't migrate its own database.

### Changed
- `/health` is now `/health/live` and never touches the database.

## [0.2.0] - 2026-11-26

### Added
- List upcoming showtimes and see the seat map of a showtime (available, held or sold).
- Hold up to 10 seats at once for 8 minutes. You get all the seats you asked for or none of them.
- Confirm a hold (payment is faked for now) or release it. Confirming twice is safe.
- If two people go for the same seat at the same moment, one gets it and the other gets a 409.
- SQL Server with EF Core migrations, a `docker-compose.yml` for local runs and demo data in development.
- Integration tests against a real SQL Server in Docker, including 50 concurrent holds on one seat.

## [0.1.0] - 2026-11-26

### Added
- Project skeleton: ASP.NET Core API on .NET 10 with a `/health` endpoint, ProblemDetails for errors and OpenAPI in development.
- Test project with a first integration test for the health endpoint.
- GitHub Actions workflow that builds and tests on every push to main and on pull requests.
