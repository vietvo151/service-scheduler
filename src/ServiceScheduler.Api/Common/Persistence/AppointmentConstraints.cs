namespace ServiceScheduler.Api.Common.Persistence;

public static class AppointmentConstraints
{
    public const string TechnicianOverlap = "ex_appointments_technician_overlap";
    public const string BayOverlap = "ex_appointments_bay_overlap";
    public const string VehicleOverlap = "ex_appointments_vehicle_overlap";
    public const string IdempotencyKey = "ux_appointments_created_by_idempotency_key";
    public const string EndAfterStart = "ck_appointments_end_after_start";
}