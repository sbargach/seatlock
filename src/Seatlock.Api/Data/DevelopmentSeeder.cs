using Microsoft.EntityFrameworkCore;

namespace Seatlock.Api.Data;

public static class DevelopmentSeeder
{
    /// <summary>Applies migrations and adds some made-up demo data when the database is empty.</summary>
    public static async Task MigrateAndSeedAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SeatlockDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.MigrateAsync();

        if (await db.Auditoriums.AnyAsync())
        {
            return;
        }

        var zaal1 = Auditorium.WithSeats("Zaal 1", rows: "ABCDEFGHIJ", seatsPerRow: 12);
        var zaal2 = Auditorium.WithSeats("Zaal 2", rows: "ABCDEF", seatsPerRow: 8);

        var tomorrow = clock.GetLocalNow().Date.AddDays(1);
        DateTimeOffset At(int hour, int minute)
        {
            var local = tomorrow.AddHours(hour).AddMinutes(minute);
            return new DateTimeOffset(local, clock.LocalTimeZone.GetUtcOffset(local));
        }

        db.Showtimes.AddRange(
            Showtime.Schedule(zaal1, "The Last Row", At(19, 0)),
            Showtime.Schedule(zaal1, "Popcorn Heist", At(21, 45)),
            Showtime.Schedule(zaal2, "Night Shift on Mars", At(20, 15)));

        await db.SaveChangesAsync();
    }
}
