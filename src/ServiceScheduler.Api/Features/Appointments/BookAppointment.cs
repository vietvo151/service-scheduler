using Microsoft.EntityFrameworkCore;

using Npgsql;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Customers;
using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Api.Features.Appointments;

public sealed class BookAppointmentHandler(SchedulerDbContext db, TimeProvider time)
{
    private const int MaxIdempotencyKeyLength = 255;

    public async Task<IResult> HandleAsync(Caller caller, string? idempotencyKey, BookAppointmentRequest request, CancellationToken cancellationToken)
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
        var range = new TimeRange(start, start + duration);
        if (BookingRules.Validate(start, duration, zone, dealership.OpeningHours, time) is { } violation)
        {
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, RuleViolationCode(violation));
        }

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
        if (!await technicians.AnyAsync(cancellationToken))
        {
            var code = request.TechnicianId is null ? ProblemCodes.ServiceNotOffered : ProblemCodes.TechnicianNotQualified;
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, code);
        }

        if (!await bays.AnyAsync(cancellationToken))
        {
            return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, ProblemCodes.ServiceNotOffered);
        }

        return await AttemptAsync(caller, idempotencyKey, request, vehicle, range, zone, technicians, bays, cancellationToken);
    }

    private async Task<IResult> AttemptAsync(
        Caller caller,
        string idempotencyKey,
        BookAppointmentRequest request,
        Vehicle vehicle,
        TimeRange range,
        TimeZoneInfo zone,
        IQueryable<Technician> technicians,
        IQueryable<Bay> bays,
        CancellationToken cancellationToken)
    {
        var blocking = db.BlockingAppointments(range);
        if (await blocking.AnyAsync(appointment => appointment.VehicleId == vehicle.Id, cancellationToken))
        {
            return Conflict(ProblemCodes.VehicleBusy);
        }

        var technicianId = await technicians
            .Where(technician => !blocking.Any(appointment => appointment.TechnicianId == technician.Id))
            .OrderBy(technician => technician.Name)
            .ThenBy(technician => technician.Id)
            .Select(technician => (Guid?)technician.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (technicianId is null)
        {
            return Conflict(request.TechnicianId is null ? ProblemCodes.SlotUnavailable : ProblemCodes.TechnicianBusy);
        }

        var bayId = await bays
            .Where(bay => !blocking.Any(appointment => appointment.BayId == bay.Id))
            .OrderBy(bay => bay.Name)
            .ThenBy(bay => bay.Id)
            .Select(bay => (Guid?)bay.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (bayId is null)
        {
            return Conflict(ProblemCodes.SlotUnavailable);
        }

        var now = time.GetUtcNow();
        var appointment = new Appointment
        {
            Id = Guid.CreateVersion7(now),
            CustomerId = vehicle.CustomerId,
            VehicleId = vehicle.Id,
            DealershipId = request.DealershipId,
            ServiceTypeId = request.ServiceTypeId,
            TechnicianId = technicianId.Value,
            BayId = bayId.Value,
            StartUtc = range.Start,
            EndUtc = range.End,
            Status = AppointmentStatus.Confirmed,
            CreatedBy = caller.Subject,
            IdempotencyKey = idempotencyKey,
            RequestHash = BookingRequestHash.Compute(request.VehicleId, request.DealershipId, request.ServiceTypeId, request.StartTime, request.TechnicianId),
            CreatedAtUtc = now,
        };
        db.Appointments.Add(appointment);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.AsPostgresException() is { SqlState: PostgresErrorCodes.ExclusionViolation } overlap)
        {
            return Conflict(OverlapCode(overlap.ConstraintName, request.TechnicianId is not null));
        }

        return TypedResults.Created($"/appointments/{appointment.Id}", AppointmentResponse.From(appointment, zone));
    }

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

    private static string OverlapCode(string? constraintName, bool technicianNamed) => constraintName switch
    {
        AppointmentConstraints.VehicleOverlap => ProblemCodes.VehicleBusy,
        AppointmentConstraints.TechnicianOverlap when technicianNamed => ProblemCodes.TechnicianBusy,
        _ => ProblemCodes.SlotUnavailable,
    };
}