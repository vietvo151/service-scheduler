using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Domain.Tests.Appointments;

public class AppointmentCancelTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2027-01-12T08:00:00Z");
    private static readonly DateTimeOffset BeforeStart = DateTimeOffset.Parse("2027-01-11T12:00:00Z");

    private static Appointment NewAppointment() => new()
    {
        Id = Guid.CreateVersion7(),
        CustomerId = Guid.CreateVersion7(),
        VehicleId = Guid.CreateVersion7(),
        DealershipId = Guid.CreateVersion7(),
        ServiceTypeId = Guid.CreateVersion7(),
        TechnicianId = Guid.CreateVersion7(),
        BayId = Guid.CreateVersion7(),
        StartUtc = Start,
        EndUtc = Start.AddHours(1),
        CreatedBy = "customer",
        IdempotencyKey = "key",
        RequestHash = "hash",
        CreatedAtUtc = BeforeStart.AddDays(-1),
    };

    [Fact]
    public void New_appointment_is_confirmed()
    {
        var appointment = NewAppointment();

        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
        Assert.Null(appointment.CancelledAtUtc);
        Assert.Null(appointment.CancelledBy);
    }

    [Fact]
    public void Cancel_before_start_sets_status_time_and_actor()
    {
        var appointment = NewAppointment();

        var outcome = appointment.Cancel("alice", BeforeStart);

        Assert.Equal(CancelOutcome.Cancelled, outcome);
        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status);
        Assert.Equal(BeforeStart, appointment.CancelledAtUtc);
        Assert.Equal("alice", appointment.CancelledBy);
    }

    [Fact]
    public void Cancel_one_tick_before_start_is_allowed()
    {
        var appointment = NewAppointment();

        var outcome = appointment.Cancel("alice", Start.AddTicks(-1));

        Assert.Equal(CancelOutcome.Cancelled, outcome);
        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status);
    }

    [Fact]
    public void Cancel_at_start_is_too_late()
    {
        var appointment = NewAppointment();

        var outcome = appointment.Cancel("alice", Start);

        Assert.Equal(CancelOutcome.TooLate, outcome);
        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
        Assert.Null(appointment.CancelledAtUtc);
        Assert.Null(appointment.CancelledBy);
    }

    [Fact]
    public void Cancel_after_start_is_too_late()
    {
        var appointment = NewAppointment();

        var outcome = appointment.Cancel("alice", Start.AddMinutes(1));

        Assert.Equal(CancelOutcome.TooLate, outcome);
        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
        Assert.Null(appointment.CancelledAtUtc);
        Assert.Null(appointment.CancelledBy);
    }

    [Fact]
    public void Second_cancel_is_a_no_op_keeping_first_time_and_actor()
    {
        var appointment = NewAppointment();
        appointment.Cancel("alice", BeforeStart);

        var outcome = appointment.Cancel("admin", BeforeStart.AddHours(1));

        Assert.Equal(CancelOutcome.AlreadyCancelled, outcome);
        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status);
        Assert.Equal(BeforeStart, appointment.CancelledAtUtc);
        Assert.Equal("alice", appointment.CancelledBy);
    }

    [Fact]
    public void Second_cancel_after_start_is_still_a_no_op()
    {
        var appointment = NewAppointment();
        appointment.Cancel("alice", BeforeStart);

        var outcome = appointment.Cancel("admin", Start.AddHours(1));

        Assert.Equal(CancelOutcome.AlreadyCancelled, outcome);
    }
}