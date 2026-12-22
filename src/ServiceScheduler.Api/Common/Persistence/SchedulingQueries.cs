using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Api.Common.Persistence;

public static class SchedulingQueries
{
    public static IQueryable<Technician> QualifiedTechnicians(this SchedulerDbContext db, Guid dealershipId, ServiceType serviceType) =>
        db.Technicians.Where(technician =>
            technician.DealershipId == dealershipId
            && technician.IsActive
            && technician.Skills.Any(skill => skill.Id == serviceType.RequiredSkillId));

    public static IQueryable<Bay> SuitableBays(this SchedulerDbContext db, Guid dealershipId, ServiceType serviceType) =>
        db.Bays.Where(bay =>
            bay.DealershipId == dealershipId
            && bay.IsActive
            && bay.BayType == serviceType.RequiredBayType);

    public static IQueryable<Appointment> BlockingAppointments(this SchedulerDbContext db, TimeRange range) =>
        db.Appointments.Where(appointment =>
            appointment.Status != AppointmentStatus.Cancelled
            && appointment.StartUtc < range.End
            && appointment.EndUtc > range.Start);
}