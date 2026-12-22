using Npgsql;

using ServiceScheduler.Api.Common.Persistence;

namespace ServiceScheduler.Api.Tests.Common.Persistence;

public sealed class AppointmentConstraintTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset NineOClock = DateTimeOffset.Parse("2027-01-12T09:00:00Z");

    private async Task InsertAsync(
        TestDealership dealership,
        Guid technicianId,
        Guid bayId,
        Guid vehicleId,
        DateTimeOffset start,
        DateTimeOffset end,
        string status = "Confirmed",
        string createdBy = "test",
        string? key = null)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO appointments
                (id, customer_id, vehicle_id, dealership_id, service_type_id, technician_id, bay_id,
                 start_utc, end_utc, status, created_by, idempotency_key, request_hash, created_at_utc)
            VALUES
                (@id, @customer, @vehicle, @dealership, @serviceType, @technician, @bay,
                 @start, @end, @status, @createdBy, @key, 'hash', @createdAt)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("customer", dealership.Customer.Id);
        command.Parameters.AddWithValue("vehicle", vehicleId);
        command.Parameters.AddWithValue("dealership", dealership.Dealership.Id);
        command.Parameters.AddWithValue("serviceType", dealership.ServiceType.Id);
        command.Parameters.AddWithValue("technician", technicianId);
        command.Parameters.AddWithValue("bay", bayId);
        command.Parameters.AddWithValue("start", start);
        command.Parameters.AddWithValue("end", end);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("createdBy", createdBy);
        command.Parameters.AddWithValue("key", key ?? Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("createdAt", NineOClock.AddDays(-1));
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<TestDealership> CreateDealershipAsync()
    {
        await using var db = fixture.CreateDbContext();
        return await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2, vehicles: 2);
    }

    [Fact]
    public async Task Overlapping_insert_for_same_technician_fails_with_23P01()
    {
        var dealership = await CreateDealershipAsync();
        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock.AddHours(1));

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[1].Id, dealership.Vehicles[1].Id, NineOClock.AddMinutes(30), NineOClock.AddMinutes(90)));

        Assert.Equal("23P01", exception.SqlState);
        Assert.Equal(AppointmentConstraints.TechnicianOverlap, exception.ConstraintName);
    }

    [Fact]
    public async Task Overlapping_insert_for_same_bay_fails_with_23P01()
    {
        var dealership = await CreateDealershipAsync();
        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock.AddHours(1));

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertAsync(dealership, dealership.Technicians[1].Id, dealership.Bays[0].Id, dealership.Vehicles[1].Id, NineOClock.AddMinutes(30), NineOClock.AddMinutes(90)));

        Assert.Equal("23P01", exception.SqlState);
        Assert.Equal(AppointmentConstraints.BayOverlap, exception.ConstraintName);
    }

    [Fact]
    public async Task Overlapping_insert_for_same_vehicle_fails_with_23P01()
    {
        var dealership = await CreateDealershipAsync();
        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock.AddHours(1));

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertAsync(dealership, dealership.Technicians[1].Id, dealership.Bays[1].Id, dealership.Vehicles[0].Id, NineOClock.AddMinutes(30), NineOClock.AddMinutes(90)));

        Assert.Equal("23P01", exception.SqlState);
        Assert.Equal(AppointmentConstraints.VehicleOverlap, exception.ConstraintName);
    }

    [Fact]
    public async Task Overlap_with_cancelled_appointment_is_allowed()
    {
        var dealership = await CreateDealershipAsync();
        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock.AddHours(1), status: "Cancelled");

        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock.AddHours(1));
    }

    [Fact]
    public async Task Back_to_back_appointments_are_allowed()
    {
        var dealership = await CreateDealershipAsync();
        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock.AddHours(1));

        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock.AddHours(1), NineOClock.AddHours(2));
    }

    [Fact]
    public async Task Same_idempotency_key_for_same_creator_fails_with_23505()
    {
        var dealership = await CreateDealershipAsync();
        var key = Guid.NewGuid().ToString("N");
        await InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock.AddHours(1), createdBy: "alice", key: key);

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertAsync(dealership, dealership.Technicians[1].Id, dealership.Bays[1].Id, dealership.Vehicles[1].Id, NineOClock.AddHours(2), NineOClock.AddHours(3), createdBy: "alice", key: key));

        Assert.Equal("23505", exception.SqlState);
        Assert.Equal(AppointmentConstraints.IdempotencyKey, exception.ConstraintName);

        await InsertAsync(dealership, dealership.Technicians[1].Id, dealership.Bays[1].Id, dealership.Vehicles[1].Id, NineOClock.AddHours(2), NineOClock.AddHours(3), createdBy: "bob", key: key);
    }

    [Fact]
    public async Task End_not_after_start_fails_with_23514()
    {
        var dealership = await CreateDealershipAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertAsync(dealership, dealership.Technicians[0].Id, dealership.Bays[0].Id, dealership.Vehicles[0].Id, NineOClock, NineOClock));

        Assert.Equal("23514", exception.SqlState);
        Assert.Equal(AppointmentConstraints.EndAfterStart, exception.ConstraintName);
    }
}