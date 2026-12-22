using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Json;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Api.Features.Appointments;

public static class ListAppointments
{
    private static readonly TimeSpan MaxRange = TimeSpan.FromDays(31);

    public static async Task<IResult> HandleAsync(
        Caller caller,
        Guid? dealershipId,
        [FromQuery(Name = "from")] string? fromText,
        [FromQuery(Name = "to")] string? toText,
        string? status,
        SchedulerDbContext db,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var from = ParseInstant(fromText, "from", errors);
        var to = ParseInstant(toText, "to", errors);
        if (from is { } start && to is { } end)
        {
            if (end <= start)
            {
                errors["to"] = ["to must be after from."];
            }
            else if (end - start > MaxRange)
            {
                errors["to"] = ["The range must not exceed 31 days."];
            }
        }

        AppointmentStatus? statusFilter = null;
        if (status is not null)
        {
            if (Enum.GetNames<AppointmentStatus>().Contains(status))
            {
                statusFilter = Enum.Parse<AppointmentStatus>(status);
            }
            else
            {
                errors["status"] = ["status must be Confirmed or Cancelled."];
            }
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, extensions: new Dictionary<string, object?> { ["code"] = ProblemCodes.ValidationFailed });
        }

        if (caller.IsAdvisor)
        {
            dealershipId ??= caller.DealershipId;
            if (dealershipId is null || dealershipId != caller.DealershipId)
            {
                return Problems.NotFound();
            }
        }

        var query = db.Appointments.AsNoTracking().Where(appointment => appointment.StartUtc >= from && appointment.StartUtc < to);
        if (caller.IsCustomer)
        {
            query = query.Where(appointment => appointment.CustomerId == caller.CustomerId);
        }

        if (dealershipId is { } dealership)
        {
            query = query.Where(appointment => appointment.DealershipId == dealership);
        }

        if (statusFilter is { } wanted)
        {
            query = query.Where(appointment => appointment.Status == wanted);
        }

        var appointments = await query.OrderBy(appointment => appointment.StartUtc).ThenBy(appointment => appointment.Id).ToListAsync(cancellationToken);
        var dealershipIds = appointments.Select(appointment => appointment.DealershipId).Distinct().ToList();
        var zones = await db.Dealerships
            .Where(candidate => dealershipIds.Contains(candidate.Id))
            .ToDictionaryAsync(candidate => candidate.Id, candidate => TimeZoneInfo.FindSystemTimeZoneById(candidate.TimeZone), cancellationToken);

        return TypedResults.Ok(appointments.Select(appointment => AppointmentResponse.From(appointment, zones[appointment.DealershipId])).ToList());
    }

    private static DateTimeOffset? ParseInstant(string? text, string name, Dictionary<string, string[]> errors)
    {
        if (text is null)
        {
            errors[name] = [$"{name} is required."];
        }
        else if (OffsetRequiredDateTimeOffsetConverter.TryParse(text, out var value))
        {
            return value.ToUniversalTime();
        }
        else if (text.Contains(' '))
        {
            errors[name] = [$"{name} has a space where '+' was expected: send the offset as %2B (for example 2027-01-12T00:00:00%2B01:00) or use Z."];
        }
        else
        {
            errors[name] = [$"{name} must be ISO 8601 and end in Z or an offset such as +01:00."];
        }

        return null;
    }
}