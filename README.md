# seatlock

Cinema seat booking API in .NET 10. The goal: when tickets for a premiere go on sale and everyone wants row F in the middle, no seat ever gets sold twice, even with several API instances running.

## Status

Early. Right now this is only the skeleton: an API with a health endpoint, one test and CI. The booking logic comes next.

## The plan

1. Seats, showtimes and bookings with EF Core and SQL Server. A seat can be held for a few minutes while you "pay" and only one person can get it. Tested with lots of concurrent requests.
2. Deploy to Azure.
3. Expiring holds through a message queue, so a seat frees up again when someone walks away.

I'll update this list as things actually get built.

## Run it

You need the .NET 10 SDK.

```bash
dotnet run --project src/Seatlock.Api
```

Then open http://localhost:5080/health. The OpenAPI document is at http://localhost:5080/openapi/v1.json.

## Tests

```bash
dotnet test
```
