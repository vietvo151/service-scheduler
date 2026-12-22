namespace ServiceScheduler.Domain.Catalog;

public sealed class Skill
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
}