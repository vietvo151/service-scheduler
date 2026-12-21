using Microsoft.EntityFrameworkCore;

using Npgsql;

using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Customers;

namespace ServiceScheduler.Api.Tests.Common.Persistence;

public sealed class SchemaTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2027-01-12T08:00:00Z");

    private static Appointment NewAppointment(TestDealership data) => new()
    {
        Id = Guid.CreateVersion7(),
        CustomerId = data.Customer.Id,
        VehicleId = data.Vehicles[0].Id,
        DealershipId = data.Dealership.Id,
        ServiceTypeId = data.ServiceType.Id,
        TechnicianId = data.Technicians[0].Id,
        BayId = data.Bays[0].Id,
        StartUtc = Start,
        EndUtc = Start.AddMinutes(60),
        Status = AppointmentStatus.Confirmed,
        CreatedBy = "customer-1",
        IdempotencyKey = Guid.NewGuid().ToString("N"),
        RequestHash = "hash",
        CreatedAtUtc = Start.AddDays(-1),
    };

    [Fact]
    public async Task Full_appointment_graph_round_trips()
    {
        await using var writer = fixture.CreateDbContext();
        var data = await TestData.CreateDealershipAsync(writer);
        var appointment = NewAppointment(data);
        writer.Add(appointment);
        await writer.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var reader = fixture.CreateDbContext();
        var stored = await reader.Appointments.SingleAsync(a => a.Id == appointment.Id, TestContext.Current.CancellationToken);
        Assert.Equal(appointment.CustomerId, stored.CustomerId);
        Assert.Equal(appointment.VehicleId, stored.VehicleId);
        Assert.Equal(appointment.DealershipId, stored.DealershipId);
        Assert.Equal(appointment.ServiceTypeId, stored.ServiceTypeId);
        Assert.Equal(appointment.TechnicianId, stored.TechnicianId);
        Assert.Equal(appointment.BayId, stored.BayId);
        Assert.Equal(appointment.StartUtc, stored.StartUtc);
        Assert.Equal(appointment.EndUtc, stored.EndUtc);
        Assert.Equal(AppointmentStatus.Confirmed, stored.Status);
        Assert.Equal(appointment.CreatedBy, stored.CreatedBy);
        Assert.Equal(appointment.IdempotencyKey, stored.IdempotencyKey);
        Assert.Equal(appointment.RequestHash, stored.RequestHash);
        Assert.Equal(appointment.CreatedAtUtc, stored.CreatedAtUtc);
        Assert.Null(stored.CancelledAtUtc);
        Assert.Null(stored.CancelledBy);
        Assert.NotEqual(0u, stored.Version);

        var technician = await reader.Technicians.Include(t => t.Skills).SingleAsync(t => t.Id == data.Technicians[0].Id, TestContext.Current.CancellationToken);
        Assert.Single(technician.Skills);
    }

    [Fact]
    public async Task Enums_are_stored_as_text()
    {
        await using var db = fixture.CreateDbContext();
        var data = await TestData.CreateDealershipAsync(db);
        var appointment = NewAppointment(data);
        db.Add(appointment);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var status = await db.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM appointments WHERE id = {appointment.Id}")
            .SingleAsync(TestContext.Current.CancellationToken);
        var bayType = await db.Database
            .SqlQuery<string>($"SELECT bay_type AS \"Value\" FROM bays WHERE id = {data.Bays[0].Id}")
            .SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Confirmed", status);
        Assert.Equal("General", bayType);
    }

    [Fact]
    public async Task Duplicate_vin_fails_with_23505()
    {
        await using var db = fixture.CreateDbContext();
        var data = await TestData.CreateDealershipAsync(db);
        db.Add(new Vehicle
        {
            Id = Guid.CreateVersion7(),
            CustomerId = data.Customer.Id,
            Vin = data.Vehicles[0].Vin,
            Make = "Make",
            Model = "Other",
            Year = 2023,
        });

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));

        var postgresException = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal("23505", postgresException.SqlState);
    }
}