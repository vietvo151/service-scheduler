using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Api.Features.Appointments;

public static class IdempotencyHeaders
{
    public const string Key = "Idempotency-Key";
    public const string Replayed = "Idempotent-Replayed";
}

public sealed record BookAppointmentRequest
{
    public required Guid VehicleId { get; init; }
    public required Guid DealershipId { get; init; }
    public required Guid ServiceTypeId { get; init; }
    public required DateTimeOffset StartTime { get; init; }
    public Guid? TechnicianId { get; init; }
}

public sealed record AppointmentResponse(
    Guid Id,
    Guid CustomerId,
    Guid VehicleId,
    Guid DealershipId,
    Guid ServiceTypeId,
    Guid TechnicianId,
    Guid BayId,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    DateTimeOffset StartLocal,
    AppointmentStatus Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? CancelledAtUtc)
{
    public static AppointmentResponse From(Appointment appointment, TimeZoneInfo zone) => new(
        appointment.Id,
        appointment.CustomerId,
        appointment.VehicleId,
        appointment.DealershipId,
        appointment.ServiceTypeId,
        appointment.TechnicianId,
        appointment.BayId,
        appointment.StartUtc,
        appointment.EndUtc,
        TimeZoneInfo.ConvertTime(appointment.StartUtc, zone),
        appointment.Status,
        appointment.CreatedAtUtc,
        appointment.CancelledAtUtc);
}