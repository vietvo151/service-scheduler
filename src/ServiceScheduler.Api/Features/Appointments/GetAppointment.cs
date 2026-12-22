using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Api.Features.Appointments;

public static class GetAppointment
{
    public static async Task<IResult> HandleAsync(Guid id, Caller caller, SchedulerDbContext db, CancellationToken cancellationToken)
    {
        var appointment = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (appointment is null || !caller.CanAccess(appointment))
        {
            return Problems.NotFound();
        }

        return TypedResults.Ok(await db.ToResponseAsync(appointment, cancellationToken));
    }

    internal static async Task<AppointmentResponse> ToResponseAsync(this SchedulerDbContext db, Appointment appointment, CancellationToken cancellationToken)
    {
        var timeZone = await db.Dealerships
            .Where(dealership => dealership.Id == appointment.DealershipId)
            .Select(dealership => dealership.TimeZone)
            .SingleAsync(cancellationToken);
        return AppointmentResponse.From(appointment, TimeZoneInfo.FindSystemTimeZoneById(timeZone));
    }
}