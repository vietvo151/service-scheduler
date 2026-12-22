using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Api.Common.Telemetry;
using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Api.Features.Appointments;

public static class CancelAppointment
{
    public static async Task<IResult> HandleAsync(
        Guid id,
        Caller caller,
        SchedulerDbContext db,
        TimeProvider time,
        SchedulerMetrics metrics,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        for (var attempt = 1; ; attempt++)
        {
            var appointment = await db.Appointments.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
            if (appointment is null || !caller.CanAccess(appointment))
            {
                return Problems.NotFound();
            }

            var outcome = appointment.Cancel(caller.Subject, now);
            if (outcome == CancelOutcome.TooLate)
            {
                return Problems.WithCode(StatusCodes.Status422UnprocessableEntity, ProblemCodes.AppointmentAlreadyStarted);
            }

            if (outcome == CancelOutcome.Cancelled)
            {
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                    metrics.Cancelled();
                }
                catch (DbUpdateConcurrencyException) when (attempt == 1)
                {
                    db.ChangeTracker.Clear();
                    continue;
                }
            }

            return TypedResults.Ok(await db.ToResponseAsync(appointment, cancellationToken));
        }
    }
}