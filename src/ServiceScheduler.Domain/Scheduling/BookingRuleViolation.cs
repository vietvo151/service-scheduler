namespace ServiceScheduler.Domain.Scheduling;

public enum BookingRuleViolation
{
    NotOnGrid,
    InThePast,
    BeyondHorizon,
    OutsideOpeningHours,
}