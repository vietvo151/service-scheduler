namespace ServiceScheduler.Domain.Appointments;

public enum CancelOutcome
{
    Cancelled,
    AlreadyCancelled,
    TooLate,
}