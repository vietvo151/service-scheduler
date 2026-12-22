namespace ServiceScheduler.Domain.Catalog;

public sealed class ServiceType
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required int DurationMinutes { get; init; }
    public required Guid RequiredSkillId { get; init; }
    public required Skill RequiredSkill { get; init; }
    public required BayType RequiredBayType { get; init; }
    public required bool IsActive { get; init; }
}