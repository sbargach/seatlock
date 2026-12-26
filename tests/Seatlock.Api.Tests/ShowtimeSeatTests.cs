using Seatlock.Api.Data;

namespace Seatlock.Api.Tests;

public class ShowtimeSeatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 20, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan EightMinutes = TimeSpan.FromMinutes(8);

    private readonly ShowtimeSeat _seat = new() { Seat = new Seat { Row = "F", Number = 7 } };

    [Fact]
    public void A_held_seat_cannot_be_held_again()
    {
        _seat.Hold(Guid.NewGuid(), Now, EightMinutes);

        Assert.Throws<InvalidOperationException>(() => _seat.Hold(Guid.NewGuid(), Now, EightMinutes));
    }

    [Fact]
    public void A_hold_ends_exactly_at_its_expiry_time()
    {
        _seat.Hold(Guid.NewGuid(), Now, EightMinutes);

        Assert.Equal(SeatStatus.Held, _seat.StatusAt(Now + EightMinutes - TimeSpan.FromTicks(1)));
        Assert.Equal(SeatStatus.Available, _seat.StatusAt(Now + EightMinutes));
    }

    [Fact]
    public void An_expired_hold_can_be_taken_over()
    {
        var newHold = Guid.NewGuid();
        _seat.Hold(Guid.NewGuid(), Now, EightMinutes);

        _seat.Hold(newHold, Now + EightMinutes, EightMinutes);

        Assert.Equal(newHold, _seat.HoldId);
    }

    [Fact]
    public void Only_a_held_seat_can_be_sold()
    {
        Assert.Throws<InvalidOperationException>(() => _seat.Sell(Now));

        _seat.Hold(Guid.NewGuid(), Now, EightMinutes);
        Assert.Throws<InvalidOperationException>(() => _seat.Sell(Now + EightMinutes));

        _seat.Sell(Now);
        Assert.Equal(SeatStatus.Sold, _seat.Status);
        Assert.Throws<InvalidOperationException>(() => _seat.Hold(Guid.NewGuid(), Now, EightMinutes));
    }

    [Fact]
    public void Guards_work_when_the_seat_was_not_loaded()
    {
        var seat = new ShowtimeSeat { Seat = null! };

        Assert.Throws<InvalidOperationException>(() => seat.Sell(Now));

        seat.Hold(Guid.NewGuid(), Now, EightMinutes);
        Assert.Throws<InvalidOperationException>(() => seat.Hold(Guid.NewGuid(), Now, EightMinutes));
    }
}
