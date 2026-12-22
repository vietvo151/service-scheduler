using System.Globalization;

using Microsoft.Extensions.Time.Testing;

using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Domain.Tests.Scheduling;

public class AvailabilityCalculatorTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private static readonly DateOnly Tuesday = new(2027, 1, 12);
    private static readonly IReadOnlyList<TimeRange> NoBookings = [];

    [Fact]
    public void Empty_day_lists_every_grid_start_that_fits()
    {
        var starts = Berlin60(Resources(NoBookings), Resources(NoBookings));

        Assert.Equal(37, starts.Count);
        Assert.Equal(Parse("2027-01-12T07:00:00Z"), starts[0]);
        Assert.Equal(Parse("2027-01-12T16:00:00Z"), starts[^1]);
    }

    [Fact]
    public void Booking_blocks_overlapping_starts_but_not_back_to_back()
    {
        var busy = new[] { Range("2027-01-12T08:00:00Z", "2027-01-12T09:00:00Z") };

        var starts = Berlin60(Resources(busy), Resources(NoBookings));

        Assert.Contains(Parse("2027-01-12T07:00:00Z"), starts);
        Assert.Contains(Parse("2027-01-12T09:00:00Z"), starts);
        foreach (var blocked in new[] { "07:15", "07:30", "07:45", "08:00", "08:15", "08:30", "08:45" })
        {
            Assert.DoesNotContain(Parse($"2027-01-12T{blocked}:00Z"), starts);
        }
    }

    [Fact]
    public void Start_is_free_when_any_technician_and_any_bay_are_free()
    {
        var busy = new[] { Range("2027-01-12T08:00:00Z", "2027-01-12T09:00:00Z") };

        var starts = Berlin60(Resources(busy, NoBookings), Resources(NoBookings));

        Assert.Contains(Parse("2027-01-12T08:00:00Z"), starts);
    }

    [Fact]
    public void Busy_bay_blocks_the_start_even_with_free_technician()
    {
        var busy = new[] { Range("2027-01-12T08:00:00Z", "2027-01-12T09:00:00Z") };

        var starts = Berlin60(Resources(NoBookings, NoBookings), Resources(busy));

        Assert.DoesNotContain(Parse("2027-01-12T08:00:00Z"), starts);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void No_technicians_or_no_bays_gives_no_starts(bool hasTechnician, bool hasBay)
    {
        var technicians = hasTechnician ? Resources(NoBookings) : Resources();
        var bays = hasBay ? Resources(NoBookings) : Resources();

        Assert.Empty(Berlin60(technicians, bays));
    }

    [Fact]
    public void Starts_before_now_are_excluded()
    {
        var starts = Berlin60(Resources(NoBookings), Resources(NoBookings), now: "2027-01-12T09:07:00Z");

        Assert.Equal(Parse("2027-01-12T09:15:00Z"), starts[0]);
    }

    [Fact]
    public void Closed_day_gives_no_starts()
    {
        var starts = Calculate(new DateOnly(2027, 1, 17), TimeSpan.FromHours(1), Berlin, DemoHours(), Resources(NoBookings), Resources(NoBookings), "2027-01-11T12:00:00Z");

        Assert.Empty(starts);
    }

    [Fact]
    public void Date_beyond_horizon_gives_no_starts()
    {
        var starts = Calculate(new DateOnly(2027, 4, 20), TimeSpan.FromHours(1), Berlin, DemoHours(), Resources(NoBookings), Resources(NoBookings), "2027-01-11T12:00:00Z");

        Assert.Empty(starts);
    }

    [Fact]
    public void Window_opening_off_grid_starts_at_next_grid_point()
    {
        var hours = new[] { Hours(DayOfWeek.Tuesday, new TimeOnly(8, 10), new TimeOnly(18, 0)) };

        var starts = Calculate(Tuesday, TimeSpan.FromHours(1), Berlin, hours, Resources(NoBookings), Resources(NoBookings), "2027-01-11T12:00:00Z");

        Assert.Equal(Parse("2027-01-12T07:15:00Z"), starts[0]);
    }

    [Fact]
    public void Service_longer_than_window_has_no_starts()
    {
        var starts = Calculate(new DateOnly(2027, 1, 16), TimeSpan.FromMinutes(300), Berlin, DemoHours(), Resources(NoBookings), Resources(NoBookings), "2027-01-11T12:00:00Z");

        Assert.Empty(starts);
    }

    [Fact]
    public void Calculator_follows_DST_on_the_monday_after_the_change()
    {
        var starts = Calculate(new DateOnly(2027, 3, 15), TimeSpan.FromHours(1), Chicago, DemoHours(), Resources(NoBookings), Resources(NoBookings), "2027-03-01T00:00:00Z");

        Assert.Equal(Parse("2027-03-15T13:00:00Z"), starts[0]);
        Assert.Equal(Parse("2027-03-15T22:00:00Z"), starts[^1]);
    }

    private static IReadOnlyList<DateTimeOffset> Berlin60(
        IReadOnlyCollection<IReadOnlyList<TimeRange>> technicianBookings,
        IReadOnlyCollection<IReadOnlyList<TimeRange>> bayBookings,
        string now = "2027-01-11T12:00:00Z") =>
        Calculate(Tuesday, TimeSpan.FromHours(1), Berlin, DemoHours(), technicianBookings, bayBookings, now);

    private static IReadOnlyList<DateTimeOffset> Calculate(
        DateOnly date,
        TimeSpan duration,
        TimeZoneInfo zone,
        IEnumerable<OpeningHours> openingHours,
        IReadOnlyCollection<IReadOnlyList<TimeRange>> technicianBookings,
        IReadOnlyCollection<IReadOnlyList<TimeRange>> bayBookings,
        string now) =>
        AvailabilityCalculator.FreeStarts(date, duration, zone, openingHours, technicianBookings, bayBookings, new FakeTimeProvider(Parse(now)));

    private static IReadOnlyCollection<IReadOnlyList<TimeRange>> Resources(params IReadOnlyList<TimeRange>[] bookingsPerResource) =>
        bookingsPerResource;

    private static TimeRange Range(string start, string end) => new(Parse(start), Parse(end));

    private static DateTimeOffset Parse(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture);

    private static List<OpeningHours> DemoHours()
    {
        var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
        var hours = weekdays.Select(day => Hours(day, new TimeOnly(8, 0), new TimeOnly(18, 0))).ToList();
        hours.Add(Hours(DayOfWeek.Saturday, new TimeOnly(9, 0), new TimeOnly(13, 0)));
        return hours;
    }

    private static OpeningHours Hours(DayOfWeek day, TimeOnly opensAt, TimeOnly closesAt) => new()
    {
        DealershipId = Guid.NewGuid(),
        DayOfWeek = day,
        OpensAt = opensAt,
        ClosesAt = closesAt,
    };
}