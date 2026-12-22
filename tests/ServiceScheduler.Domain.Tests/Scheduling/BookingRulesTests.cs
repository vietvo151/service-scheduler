using System.Globalization;

using Microsoft.Extensions.Time.Testing;

using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Domain.Tests.Scheduling;

public class BookingRulesTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);

    [Fact]
    public void Start_on_grid_inside_window_is_valid()
    {
        Assert.Null(Validate("2027-01-12T10:00:00+01:00"));
    }

    [Theory]
    [InlineData("2027-01-12T10:10:00+01:00")]
    [InlineData("2027-01-12T10:00:30+01:00")]
    public void Off_grid_start_is_not_on_grid(string start)
    {
        Assert.Equal(BookingRuleViolation.NotOnGrid, Validate(start));
    }

    [Fact]
    public void Start_before_now_is_in_the_past()
    {
        Assert.Equal(BookingRuleViolation.InThePast, Validate("2027-01-12T09:45:00+01:00"));
    }

    [Fact]
    public void Start_exactly_90_days_ahead_is_valid_and_one_slot_later_is_beyond_horizon()
    {
        Assert.Null(Validate("2027-04-12T09:00:00Z"));
        Assert.Equal(BookingRuleViolation.BeyondHorizon, Validate("2027-04-12T09:15:00Z"));
    }

    [Fact]
    public void Job_ending_at_closing_is_valid()
    {
        Assert.Null(Validate("2027-01-12T17:00:00+01:00"));
    }

    [Fact]
    public void Job_crossing_closing_is_outside_opening_hours()
    {
        Assert.Equal(BookingRuleViolation.OutsideOpeningHours, Validate("2027-01-12T17:15:00+01:00"));
    }

    [Fact]
    public void Start_before_opening_is_outside_opening_hours()
    {
        Assert.Equal(BookingRuleViolation.OutsideOpeningHours, Validate("2027-01-13T07:45:00+01:00"));
    }

    [Fact]
    public void Closed_weekday_is_outside_opening_hours()
    {
        Assert.Equal(BookingRuleViolation.OutsideOpeningHours, Validate("2027-01-17T10:00:00+01:00"));
    }

    [Fact]
    public void Saturday_window_is_9_to_13()
    {
        Assert.Null(Validate("2027-01-16T12:00:00+01:00"));
        Assert.Equal(BookingRuleViolation.OutsideOpeningHours, Validate("2027-01-16T12:15:00+01:00"));
    }

    [Theory]
    [InlineData("America/Chicago", "2027-03-01T00:00:00Z", "2027-03-12T14:00:00Z", true)]
    [InlineData("America/Chicago", "2027-03-01T00:00:00Z", "2027-03-12T13:45:00Z", false)]
    [InlineData("America/Chicago", "2027-03-01T00:00:00Z", "2027-03-15T13:00:00Z", true)]
    [InlineData("America/Chicago", "2027-03-01T00:00:00Z", "2027-03-15T22:00:00Z", true)]
    [InlineData("America/Chicago", "2027-03-01T00:00:00Z", "2027-03-14T15:00:00Z", false)]
    [InlineData("America/Chicago", "2027-10-01T00:00:00Z", "2027-11-05T13:00:00Z", true)]
    [InlineData("America/Chicago", "2027-10-01T00:00:00Z", "2027-11-08T13:00:00Z", false)]
    [InlineData("America/Chicago", "2027-10-01T00:00:00Z", "2027-11-08T14:00:00Z", true)]
    [InlineData("Europe/Berlin", "2027-03-01T00:00:00Z", "2027-03-26T06:00:00Z", false)]
    [InlineData("Europe/Berlin", "2027-03-01T00:00:00Z", "2027-03-26T07:00:00Z", true)]
    [InlineData("Europe/Berlin", "2027-03-01T00:00:00Z", "2027-03-29T06:00:00Z", true)]
    [InlineData("Europe/Berlin", "2027-03-01T00:00:00Z", "2027-03-29T05:45:00Z", false)]
    [InlineData("Europe/Berlin", "2027-03-01T00:00:00Z", "2027-03-28T09:00:00Z", false)]
    [InlineData("Europe/Berlin", "2027-10-01T00:00:00Z", "2027-10-29T06:00:00Z", true)]
    [InlineData("Europe/Berlin", "2027-10-01T00:00:00Z", "2027-11-01T06:00:00Z", false)]
    [InlineData("Europe/Berlin", "2027-10-01T00:00:00Z", "2027-11-01T07:00:00Z", true)]
    public void Opening_window_follows_DST_in_both_demo_zones(string zoneId, string now, string start, bool valid)
    {
        var violation = BookingRules.Validate(Parse(start), OneHour, TimeZoneInfo.FindSystemTimeZoneById(zoneId), DemoHours(), At(now));

        Assert.Equal(valid ? null : BookingRuleViolation.OutsideOpeningHours, violation);
    }

    [Fact]
    public void Window_opening_in_DST_gap_opens_after_the_gap()
    {
        var hours = new[] { Hours(DayOfWeek.Sunday, new TimeOnly(2, 30), new TimeOnly(6, 0)) };
        var now = At("2027-03-01T00:00:00Z");

        Assert.Null(BookingRules.Validate(Parse("2027-03-14T08:30:00Z"), OneHour, Chicago, hours, now));
        Assert.Equal(BookingRuleViolation.OutsideOpeningHours, BookingRules.Validate(Parse("2027-03-14T08:15:00Z"), OneHour, Chicago, hours, now));
    }

    [Fact]
    public void Window_closing_in_repeated_hour_closes_at_first_occurrence()
    {
        var hours = new[] { Hours(DayOfWeek.Sunday, new TimeOnly(0, 0), new TimeOnly(1, 30)) };
        var now = At("2027-10-01T00:00:00Z");

        Assert.Null(BookingRules.Validate(Parse("2027-11-07T05:30:00Z"), OneHour, Chicago, hours, now));
        Assert.Equal(BookingRuleViolation.OutsideOpeningHours, BookingRules.Validate(Parse("2027-11-07T05:45:00Z"), OneHour, Chicago, hours, now));
    }

    [Fact]
    public void Opening_window_is_looked_up_by_the_local_date()
    {
        var hours = new[] { Hours(DayOfWeek.Monday, new TimeOnly(0, 0), new TimeOnly(2, 0)) };

        var violation = BookingRules.Validate(Parse("2027-01-10T23:00:00Z"), OneHour, Berlin, hours, At("2027-01-10T12:00:00Z"));

        Assert.Null(violation);
    }

    private static BookingRuleViolation? Validate(string start) =>
        BookingRules.Validate(Parse(start), OneHour, Berlin, DemoHours(), At("2027-01-12T09:00:00Z"));

    private static FakeTimeProvider At(string utc) => new(Parse(utc));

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