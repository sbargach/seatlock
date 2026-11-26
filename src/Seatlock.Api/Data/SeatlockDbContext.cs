using Microsoft.EntityFrameworkCore;

namespace Seatlock.Api.Data;

public class SeatlockDbContext(DbContextOptions<SeatlockDbContext> options) : DbContext(options)
{
    public DbSet<Auditorium> Auditoriums => Set<Auditorium>();
    public DbSet<Seat> Seats => Set<Seat>();
    public DbSet<Showtime> Showtimes => Set<Showtime>();
    public DbSet<ShowtimeSeat> ShowtimeSeats => Set<ShowtimeSeat>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Auditorium>(auditorium =>
        {
            auditorium.Property(a => a.Name).HasMaxLength(100);
            auditorium.HasMany(a => a.Seats).WithOne().HasForeignKey(s => s.AuditoriumId);
        });

        modelBuilder.Entity<Seat>(seat =>
        {
            seat.Property(s => s.Row).HasMaxLength(3);
            seat.HasIndex(s => new { s.AuditoriumId, s.Row, s.Number }).IsUnique();
        });

        modelBuilder.Entity<Showtime>(showtime =>
        {
            showtime.Property(s => s.MovieTitle).HasMaxLength(200);
            showtime.HasIndex(s => s.StartsAt);
        });

        modelBuilder.Entity<ShowtimeSeat>(showtimeSeat =>
        {
            showtimeSeat.HasOne<Showtime>().WithMany(s => s.Seats).HasForeignKey(s => s.ShowtimeId);

            // Both Showtime and Seat hang off Auditorium; two cascade paths aren't allowed in SQL Server.
            showtimeSeat.HasOne(s => s.Seat).WithMany().HasForeignKey(s => s.SeatId).OnDelete(DeleteBehavior.Restrict);

            showtimeSeat.Property(s => s.Status).HasConversion<string>().HasMaxLength(10);
            showtimeSeat.Property(s => s.Version).IsRowVersion();

            showtimeSeat.HasIndex(s => new { s.ShowtimeId, s.SeatId }).IsUnique();
            showtimeSeat.HasIndex(s => s.HoldId);
        });
    }
}
