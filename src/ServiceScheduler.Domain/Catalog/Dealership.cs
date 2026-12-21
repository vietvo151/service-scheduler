namespace ServiceScheduler.Domain.Catalog;

public sealed class Dealership
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string TimeZone { get; init; }
    public List<OpeningHours> OpeningHours { get; init; } = [];
}