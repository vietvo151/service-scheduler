namespace ServiceScheduler.Domain.Catalog;

public sealed class OpeningHours
{
    public required Guid DealershipId { get; init; }
    public required DayOfWeek DayOfWeek { get; init; }
    public required TimeOnly OpensAt { get; init; }
    public required TimeOnly ClosesAt { get; init; }
}