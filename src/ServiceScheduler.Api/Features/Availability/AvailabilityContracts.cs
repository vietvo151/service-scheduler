namespace ServiceScheduler.Api.Features.Availability;

public sealed record SlotResponse(DateTimeOffset StartUtc, DateTimeOffset EndUtc, DateTimeOffset StartLocal);

public sealed record AvailabilityResponse(
    Guid DealershipId,
    Guid ServiceTypeId,
    DateOnly Date,
    string TimeZone,
    IReadOnlyList<SlotResponse> Slots);