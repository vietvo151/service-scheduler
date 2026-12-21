namespace ServiceScheduler.Domain.Catalog;

public sealed class Technician
{
    public required Guid Id { get; init; }
    public required Guid DealershipId { get; init; }
    public required string Name { get; init; }
    public required bool IsActive { get; init; }
    public List<Skill> Skills { get; init; } = [];
}