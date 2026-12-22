namespace ServiceScheduler.Api.Common.Problems;

public static class ProblemCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string ServiceNotOffered = "service_not_offered";
    public const string VehicleAlreadyRegistered = "vehicle_already_registered";
    public const string IdempotencyKeyMissing = "idempotency_key_missing";
    public const string SlotUnavailable = "slot_unavailable";
    public const string TechnicianBusy = "technician_busy";
    public const string VehicleBusy = "vehicle_busy";
    public const string OutsideOpeningHours = "outside_opening_hours";
    public const string NotOnGrid = "not_on_grid";
    public const string InThePast = "in_the_past";
    public const string BeyondHorizon = "beyond_horizon";
    public const string TechnicianNotQualified = "technician_not_qualified";
    public const string IdempotencyKeyReused = "idempotency_key_reused";
    public const string AppointmentAlreadyStarted = "appointment_already_started";
}