using System.Diagnostics.Metrics;

namespace ServiceScheduler.Api.Common.Telemetry;

public sealed class SchedulerMetrics
{
    private readonly Counter<long> booked;
    private readonly Counter<long> conflicts;
    private readonly Counter<long> bookingAttempts;
    private readonly Counter<long> cancelled;

    public SchedulerMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(SchedulerTelemetry.Name);
        booked = meter.CreateCounter<long>("scheduler.appointments.booked");
        conflicts = meter.CreateCounter<long>("scheduler.appointments.conflicts");
        bookingAttempts = meter.CreateCounter<long>("scheduler.booking.attempts");
        cancelled = meter.CreateCounter<long>("scheduler.appointments.cancelled");
    }

    public void Booked() => booked.Add(1);

    public void Conflict(string reason) => conflicts.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public void BookingAttempt() => bookingAttempts.Add(1);

    public void Cancelled() => cancelled.Add(1);
}