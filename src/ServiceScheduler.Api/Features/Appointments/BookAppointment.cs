using System.Diagnostics;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Api.Common.Telemetry;
using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Customers;
using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Api.Features.Appointments;

public sealed class BookAppointmentHandler(SchedulerDbContext db, TimeProvider time, SchedulerMetrics metrics)
{
    private const int MaxIdempotencyKeyLength = 255;

    private int insertsTried;

    public async Task<IResult> HandleAsync(Caller caller, string? idempotencyKey, BookAppointmentRequest request, CancellationToken cancellationToken)
    {
        using var activity = SchedulerTelemetry.ActivitySource.StartActivity("appointments.book");
        activity?.SetTag("dealership.id", request.DealershipId.ToString("D"));
        activity?.SetTag("service_type.id", request.ServiceTypeId.ToString("D"));

        IResult result;
        try
        {
            result = await BookAsync(caller, idempotencyKey, request, cancellationToken);
        }
        catch
        {
            activity?.SetTag("booking.outcome", BookingOutcomes.Error);
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
        finally
        {
            activity?.SetTag("booking.attempts", insertsTried);
        }

        var outcome = OutcomeOf(result);
        activity?.SetTag("booking.outcome", outcome);
        if (result is ProblemHttpResult { StatusCode: StatusCodes.Status409Conflict })
        {
            metrics.Conflict(outcome);
        }
        else if (outcome == BookingOutcomes.Created)
        {
            metrics.Booked();
        }

        return result;
    }

    private async Task<IResult> BookAsync(Caller caller, string? idempotencyKey, BookAppointmentRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Problems.WithCode(StatusCodes.Status400BadRequest, ProblemCodes.IdempotencyKeyMissing, $"The {IdempotencyHeaders.Key} header is required.");
        }

        if (!IsWellFormed(idempotencyKey))
        {
            return Problems.WithCode(StatusCodes.Status400BadRequest, ProblemCodes.ValidationFailed, $"{IdempotencyHeaders.Key} must be at most {MaxIdempotencyKeyLength} printable ASCII characters.");
        }

        if (caller.IsCustomer && request.TechnicianId is not null)
        {
            return Problems.WithCode(StatusCodes.Status400BadRequest, ProblemCodes.ValidationFailed, "Only a service advisor may name a technician.");
        }

        var vehicle = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == request.VehicleId, cancellationToken);
        if (vehicle is null || !IsInScope(caller, vehicle, request.DealershipId))
        {
            return Problems.NotFound();
        }

        var requestHash = BookingRequestHash.Compute(request.VehicleId, request.DealershipId, request.ServiceTypeId, request.StartTime, request.TechnicianId);
        if (await ExistingBookingAsync(caller, idempotencyKey, requestHash, cancellationToken) is { } existing)
        {
            return existing;
        }

        var dealership = await db.Dealerships
            .AsNoTracking()
            .Include(candidate => candidate.OpeningHours)
            .SingleOrDefaultAsync(candidate => candidate.Id == request.DealershipId, cancellationToken);
        var serviceType = await db.ServiceTypes
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.ServiceTypeId && candidate.IsActive, cancellationToken);
        if (dealership is null || serviceType is null)
        {
            return Problems.NotFound();
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZone);
        var start = request.StartTime.ToUniversalTime();
        var duration = TimeSpan.FromMinutes(serviceType.DurationMinutes);
        if (BookingRules.Validate(start, duration, zone, dealership.OpeningHours, time) is { } violation)
        {
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, RuleViolationCode(violation));
        }

        var range = new TimeRange(start, start + duration);

        var technicians = db.QualifiedTechnicians(dealership.Id, serviceType);
        if (request.TechnicianId is { } namedTechnicianId)
        {
            var namedTechnicianExists = await db.Technicians.AnyAsync(
                technician => technician.Id == namedTechnicianId && technician.DealershipId == dealership.Id && technician.IsActive,
                cancellationToken);
            if (!namedTechnicianExists)
            {
                return Problems.NotFound();
            }

            technicians = technicians.Where(technician => technician.Id == namedTechnicianId);
        }

        var bays = db.SuitableBays(dealership.Id, serviceType);
        var technicianCount = await technicians.CountAsync(cancellationToken);
        if (technicianCount == 0)
        {
            var code = request.TechnicianId is null ? ProblemCodes.ServiceNotOffered : ProblemCodes.TechnicianNotQualified;
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, code);
        }

        var bayCount = await bays.CountAsync(cancellationToken);
        if (bayCount == 0)
        {
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, ProblemCodes.ServiceNotOffered);
        }

        // Each lost INSERT means a committed booking now holds a candidate technician, bay or the vehicle (docs/DESIGN.md section 4).
        for (var attempt = 1; ; attempt++)
        {
            var (assignment, busyCode) = await FindFreeAssignmentAsync(vehicle.Id, range, technicians, bays, request.TechnicianId is not null, cancellationToken);
            if (assignment is null || attempt > technicianCount + bayCount)
            {
                return await ExistingBookingAsync(caller, idempotencyKey, requestHash, cancellationToken) ?? Conflict(busyCode ?? ProblemCodes.SlotUnavailable);
            }

            if (await InsertAsync(caller, idempotencyKey, requestHash, request, vehicle, range, zone, assignment, cancellationToken) is { } result)
            {
                return result;
            }
        }
    }

    private async Task<(Assignment? Free, string? BusyCode)> FindFreeAssignmentAsync(
        Guid vehicleId,
        TimeRange range,
        IQueryable<Technician> technicians,
        IQueryable<Bay> bays,
        bool technicianNamed,
        CancellationToken cancellationToken)
    {
        var blocking = db.BlockingAppointments(range);
        if (await blocking.AnyAsync(appointment => appointment.VehicleId == vehicleId, cancellationToken))
        {
            return (null, ProblemCodes.VehicleBusy);
        }

        var technicianId = await technicians
            .Where(technician => !blocking.Any(appointment => appointment.TechnicianId == technician.Id))
            .OrderBy(technician => technician.Name)
            .ThenBy(technician => technician.Id)
            .Select(technician => (Guid?)technician.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (technicianId is null)
        {
            return (null, technicianNamed ? ProblemCodes.TechnicianBusy : ProblemCodes.SlotUnavailable);
        }

        var bayId = await bays
            .Where(bay => !blocking.Any(appointment => appointment.BayId == bay.Id))
            .OrderBy(bay => bay.Name)
            .ThenBy(bay => bay.Id)
            .Select(bay => (Guid?)bay.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return bayId is null ? (null, ProblemCodes.SlotUnavailable) : (new Assignment(technicianId.Value, bayId.Value), null);
    }

    private async Task<IResult?> InsertAsync(
        Caller caller,
        string idempotencyKey,
        string requestHash,
        BookAppointmentRequest request,
        Vehicle vehicle,
        TimeRange range,
        TimeZoneInfo zone,
        Assignment assignment,
        CancellationToken cancellationToken)
    {
        insertsTried++;
        metrics.BookingAttempt();
        var now = time.GetUtcNow();
        var appointment = new Appointment
        {
            Id = Guid.CreateVersion7(now),
            CustomerId = vehicle.CustomerId,
            VehicleId = vehicle.Id,
            DealershipId = request.DealershipId,
            ServiceTypeId = request.ServiceTypeId,
            TechnicianId = assignment.TechnicianId,
            BayId = assignment.BayId,
            StartUtc = range.Start,
            EndUtc = range.End,
            CreatedBy = caller.Subject,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            CreatedAtUtc = now,
        };
        // ON CONFLICT DO NOTHING, not a plain INSERT: contending plain INSERTs deadlock in the exclusion checks (docs/DESIGN.md section 1).
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO appointments (id, customer_id, vehicle_id, dealership_id, service_type_id, technician_id, bay_id, start_utc, end_utc, status, created_by, idempotency_key, request_hash, created_at_utc)
            VALUES ({appointment.Id}, {appointment.CustomerId}, {appointment.VehicleId}, {appointment.DealershipId}, {appointment.ServiceTypeId}, {appointment.TechnicianId}, {appointment.BayId}, {appointment.StartUtc}, {appointment.EndUtc}, {appointment.Status.ToString()}, {appointment.CreatedBy}, {appointment.IdempotencyKey}, {appointment.RequestHash}, {appointment.CreatedAtUtc})
            ON CONFLICT DO NOTHING
            """, cancellationToken);
        if (inserted == 0)
        {
            return await ExistingBookingAsync(caller, idempotencyKey, requestHash, cancellationToken);
        }

        return TypedResults.Created($"/appointments/{appointment.Id}", AppointmentResponse.From(appointment, zone));
    }

    private async Task<IResult?> ExistingBookingAsync(Caller caller, string idempotencyKey, string requestHash, CancellationToken cancellationToken)
    {
        var existing = await db.Appointments
            .AsNoTracking()
            .SingleOrDefaultAsync(appointment => appointment.CreatedBy == caller.Subject && appointment.IdempotencyKey == idempotencyKey, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (existing.RequestHash != requestHash)
        {
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, ProblemCodes.IdempotencyKeyReused);
        }

        var timeZone = await db.Dealerships
            .Where(dealership => dealership.Id == existing.DealershipId)
            .Select(dealership => dealership.TimeZone)
            .SingleAsync(cancellationToken);
        var response = AppointmentResponse.From(existing, TimeZoneInfo.FindSystemTimeZoneById(timeZone));
        return new ReplayedResult(TypedResults.Created($"/appointments/{existing.Id}", response));
    }

    private static string OutcomeOf(IResult result) => result switch
    {
        ReplayedResult => BookingOutcomes.Replayed,
        ProblemHttpResult problem => problem.ProblemDetails.Extensions.TryGetValue("code", out var code) ? (string)code! : BookingOutcomes.NotFound,
        Created<AppointmentResponse> => BookingOutcomes.Created,
        _ => throw new UnreachableException(),
    };

    private static IResult Conflict(string code) => Problems.WithCode(StatusCodes.Status409Conflict, code);

    private static bool IsWellFormed(string idempotencyKey) =>
        idempotencyKey.Length <= MaxIdempotencyKeyLength && idempotencyKey.All(character => character is >= '!' and <= '~');

    private static bool IsInScope(Caller caller, Vehicle vehicle, Guid dealershipId) =>
        (!caller.IsCustomer || vehicle.CustomerId == caller.CustomerId)
        && (!caller.IsAdvisor || dealershipId == caller.DealershipId);

    private static string RuleViolationCode(BookingRuleViolation violation) => violation switch
    {
        BookingRuleViolation.NotOnGrid => ProblemCodes.NotOnGrid,
        BookingRuleViolation.InThePast => ProblemCodes.InThePast,
        BookingRuleViolation.BeyondHorizon => ProblemCodes.BeyondHorizon,
        BookingRuleViolation.OutsideOpeningHours => ProblemCodes.OutsideOpeningHours,
        _ => throw new ArgumentOutOfRangeException(nameof(violation), violation, null),
    };

    private sealed record Assignment(Guid TechnicianId, Guid BayId);

    private sealed class ReplayedResult(IResult created) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers[IdempotencyHeaders.Replayed] = "true";
            return created.ExecuteAsync(httpContext);
        }
    }
}

internal static class BookingOutcomes
{
    public const string Created = "created";
    public const string Replayed = "replayed";
    public const string NotFound = "not_found";
    public const string Error = "error";
}