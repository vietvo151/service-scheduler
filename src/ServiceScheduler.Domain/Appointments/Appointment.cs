namespace ServiceScheduler.Domain.Appointments;

public sealed class Appointment
{
    public required Guid Id { get; init; }
    public required Guid CustomerId { get; init; }
    public required Guid VehicleId { get; init; }
    public required Guid DealershipId { get; init; }
    public required Guid ServiceTypeId { get; init; }
    public required Guid TechnicianId { get; init; }
    public required Guid BayId { get; init; }
    public required DateTimeOffset StartUtc { get; init; }
    public required DateTimeOffset EndUtc { get; init; }
    public AppointmentStatus Status { get; private set; } = AppointmentStatus.Confirmed;
    public required string CreatedBy { get; init; }
    public required string IdempotencyKey { get; init; }
    public required string RequestHash { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset? CancelledAtUtc { get; private set; }
    public string? CancelledBy { get; private set; }
    public uint Version { get; init; }

    public CancelOutcome Cancel(string cancelledBy, DateTimeOffset now)
    {
        if (Status == AppointmentStatus.Cancelled)
        {
            return CancelOutcome.AlreadyCancelled;
        }
        if (now >= StartUtc)
        {
            return CancelOutcome.TooLate;
        }
        Status = AppointmentStatus.Cancelled;
        CancelledAtUtc = now;
        CancelledBy = cancelledBy;
        return CancelOutcome.Cancelled;
    }
}