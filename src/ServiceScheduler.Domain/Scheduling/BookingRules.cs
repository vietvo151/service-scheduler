using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Domain.Scheduling;

public static class BookingRules
{
    public static readonly TimeSpan Grid = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Horizon = TimeSpan.FromDays(90);

    public static TimeRange? OpeningWindow(DateOnly date, TimeZoneInfo zone, IEnumerable<OpeningHours> openingHours)
    {
        var hours = openingHours.FirstOrDefault(h => h.DayOfWeek == date.DayOfWeek);
        return hours is null
            ? null
            : new TimeRange(ZonedTime.ToUtc(date, hours.OpensAt, zone), ZonedTime.ToUtc(date, hours.ClosesAt, zone));
    }

    public static BookingRuleViolation? Validate(
        DateTimeOffset start,
        TimeSpan duration,
        TimeZoneInfo zone,
        IEnumerable<OpeningHours> openingHours,
        TimeProvider time)
    {
        var now = time.GetUtcNow();
        if (start.UtcTicks % Grid.Ticks != 0)
        {
            return BookingRuleViolation.NotOnGrid;
        }

        if (start < now)
        {
            return BookingRuleViolation.InThePast;
        }

        if (start > now + Horizon)
        {
            return BookingRuleViolation.BeyondHorizon;
        }

        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime);
        var window = OpeningWindow(localDate, zone, openingHours);
        return window is { } w && w.Start <= start && start + duration <= w.End
            ? null
            : BookingRuleViolation.OutsideOpeningHours;
    }
}