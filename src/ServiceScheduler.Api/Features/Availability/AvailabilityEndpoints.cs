using System.ComponentModel.DataAnnotations;
using System.Globalization;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Api.Features.Availability;

public static class AvailabilityEndpoints
{
    public static IEndpointRouteBuilder MapAvailabilityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/dealerships/{id:guid}/availability", GetAvailability)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }

    private static async Task<Results<Ok<AvailabilityResponse>, ProblemHttpResult>> GetAvailability(
        Guid id,
        Guid serviceTypeId,
        [Required] string date,
        SchedulerDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localDate))
        {
            return Problems.WithCode(StatusCodes.Status400BadRequest, ProblemCodes.ValidationFailed, "date must be formatted as YYYY-MM-DD.");
        }

        var dealership = await db.Dealerships
            .AsNoTracking()
            .Include(candidate => candidate.OpeningHours)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        var serviceType = await db.ServiceTypes
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == serviceTypeId && candidate.IsActive, cancellationToken);
        if (dealership is null || serviceType is null)
        {
            return Problems.NotFound();
        }

        var technicianIds = await db.QualifiedTechnicians(id, serviceType).Select(technician => technician.Id).ToListAsync(cancellationToken);
        var bayIds = await db.SuitableBays(id, serviceType).Select(bay => bay.Id).ToListAsync(cancellationToken);
        if (technicianIds.Count == 0 || bayIds.Count == 0)
        {
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, ProblemCodes.ServiceNotOffered);
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZone);
        var duration = TimeSpan.FromMinutes(serviceType.DurationMinutes);
        var starts = await FreeStartsAsync(db, dealership.OpeningHours, id, technicianIds, bayIds, localDate, duration, zone, time, cancellationToken);
        var slots = starts
            .Select(start => new SlotResponse(start, start + duration, TimeZoneInfo.ConvertTime(start, zone)))
            .ToList();

        return TypedResults.Ok(new AvailabilityResponse(id, serviceTypeId, localDate, dealership.TimeZone, slots));
    }

    private static async Task<IReadOnlyList<DateTimeOffset>> FreeStartsAsync(
        SchedulerDbContext db,
        IEnumerable<OpeningHours> openingHours,
        Guid dealershipId,
        List<Guid> technicianIds,
        List<Guid> bayIds,
        DateOnly date,
        TimeSpan duration,
        TimeZoneInfo zone,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!IsNearBookableRange(date, time.GetUtcNow()))
        {
            return [];
        }

        if (BookingRules.OpeningWindow(date, zone, openingHours) is not { } window)
        {
            return [];
        }

        var appointments = await db.BlockingAppointments(window)
            .Where(appointment => appointment.DealershipId == dealershipId)
            .Select(appointment => new { appointment.TechnicianId, appointment.BayId, appointment.StartUtc, appointment.EndUtc })
            .ToListAsync(cancellationToken);
        var byTechnician = appointments.ToLookup(a => a.TechnicianId, a => new TimeRange(a.StartUtc, a.EndUtc));
        var byBay = appointments.ToLookup(a => a.BayId, a => new TimeRange(a.StartUtc, a.EndUtc));

        return AvailabilityCalculator.FreeStarts(
            date,
            duration,
            zone,
            openingHours,
            technicianIds.Select(technicianId => (IReadOnlyList<TimeRange>)byTechnician[technicianId].ToList()).ToList(),
            bayIds.Select(bayId => (IReadOnlyList<TimeRange>)byBay[bayId].ToList()).ToList(),
            time);
    }

    private static bool IsNearBookableRange(DateOnly date, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        return date >= today.AddDays(-1) && date <= today.AddDays((int)BookingRules.Horizon.TotalDays + 1);
    }
}