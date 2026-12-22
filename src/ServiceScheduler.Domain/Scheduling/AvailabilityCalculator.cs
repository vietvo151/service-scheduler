using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Domain.Scheduling;

public static class AvailabilityCalculator
{
    public static IReadOnlyList<DateTimeOffset> FreeStarts(
        DateOnly date,
        TimeSpan duration,
        TimeZoneInfo zone,
        IEnumerable<OpeningHours> openingHours,
        IReadOnlyCollection<IReadOnlyList<TimeRange>> technicianBookings,
        IReadOnlyCollection<IReadOnlyList<TimeRange>> bayBookings,
        TimeProvider time)
    {
        var hours = openingHours.ToList();
        if (BookingRules.OpeningWindow(date, zone, hours) is not { } window)
        {
            return [];
        }

        var starts = new List<DateTimeOffset>();
        for (var start = FirstGridPointAtOrAfter(window.Start); start + duration <= window.End; start += BookingRules.Grid)
        {
            var job = new TimeRange(start, start + duration);
            if (BookingRules.Validate(start, duration, zone, hours, time) is null
                && HasFreeResource(technicianBookings, job)
                && HasFreeResource(bayBookings, job))
            {
                starts.Add(start);
            }
        }

        return starts;
    }

    private static DateTimeOffset FirstGridPointAtOrAfter(DateTimeOffset instant)
    {
        var gridTicks = BookingRules.Grid.Ticks;
        var roundedTicks = (instant.UtcTicks + gridTicks - 1) / gridTicks * gridTicks;
        return new DateTimeOffset(roundedTicks, TimeSpan.Zero);
    }

    private static bool HasFreeResource(IReadOnlyCollection<IReadOnlyList<TimeRange>> bookingsPerResource, TimeRange job) =>
        bookingsPerResource.Any(bookings => bookings.All(booking => !booking.Overlaps(job)));
}