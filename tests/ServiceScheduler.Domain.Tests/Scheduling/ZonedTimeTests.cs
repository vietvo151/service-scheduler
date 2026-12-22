using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Domain.Tests.Scheduling;

public class ZonedTimeTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    [Fact]
    public void Ordinary_local_time_uses_the_zone_offset()
    {
        Assert.Equal(Utc("2027-01-12T07:00:00Z"), ZonedTime.ToUtc(new DateOnly(2027, 1, 12), new TimeOnly(8, 0), Berlin));
        Assert.Equal(Utc("2027-03-15T13:00:00Z"), ZonedTime.ToUtc(new DateOnly(2027, 3, 15), new TimeOnly(8, 0), Chicago));
    }

    [Fact]
    public void Local_time_in_spring_gap_moves_forward_by_the_gap()
    {
        Assert.Equal(Utc("2027-03-14T08:30:00Z"), ZonedTime.ToUtc(new DateOnly(2027, 3, 14), new TimeOnly(2, 30), Chicago));
        Assert.Equal(Utc("2027-03-28T01:30:00Z"), ZonedTime.ToUtc(new DateOnly(2027, 3, 28), new TimeOnly(2, 30), Berlin));
    }

    [Fact]
    public void Repeated_local_time_in_autumn_uses_first_occurrence()
    {
        Assert.Equal(Utc("2027-11-07T06:30:00Z"), ZonedTime.ToUtc(new DateOnly(2027, 11, 7), new TimeOnly(1, 30), Chicago));
        Assert.Equal(Utc("2027-10-31T00:30:00Z"), ZonedTime.ToUtc(new DateOnly(2027, 10, 31), new TimeOnly(2, 30), Berlin));
    }

    [Fact]
    public void Result_has_a_zero_offset()
    {
        Assert.Equal(TimeSpan.Zero, ZonedTime.ToUtc(new DateOnly(2027, 1, 12), new TimeOnly(8, 0), Berlin).Offset);
    }

    private static DateTimeOffset Utc(string iso) => DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);
}