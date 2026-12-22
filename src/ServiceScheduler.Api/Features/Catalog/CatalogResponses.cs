using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Features.Catalog;

public sealed record OpeningHoursResponse(DayOfWeek DayOfWeek, TimeOnly OpensAt, TimeOnly ClosesAt);

public sealed record DealershipResponse(Guid Id, string Name, string TimeZone, IReadOnlyList<OpeningHoursResponse> OpeningHours);

public sealed record ServiceTypeResponse(Guid Id, string Name, int DurationMinutes, string RequiredSkill, BayType RequiredBayType);