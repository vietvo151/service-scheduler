using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Api.Features.Appointments;

public static class AppointmentScope
{
    public static bool CanAccess(this Caller caller, Appointment appointment) =>
        caller.IsAdmin
        || (caller.IsCustomer && appointment.CustomerId == caller.CustomerId)
        || (caller.IsAdvisor && appointment.DealershipId == caller.DealershipId);
}