using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Features.Appointments;
using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public sealed class BookingConcurrencyTests(PostgresFixture postgres)
{
    private const string NineBerlin = "2027-01-12T09:00:00+01:00";
    private static readonly DateTimeOffset EightUtc = new(2027, 1, 12, 8, 0, 0, TimeSpan.Zero);

    private ApiFactory CreateFactory() => new(postgres.ConnectionString, timeProvider: TestClock.Create());

    private static async Task<string?[]> ConflictCodesAsync(IEnumerable<HttpResponseMessage> responses) =>
        await Task.WhenAll(responses.Where(response => response.StatusCode == HttpStatusCode.Conflict).Select(response => response.ProblemCodeAsync()));

    [Fact]
    public async Task Twenty_parallel_bookings_for_one_slot_give_exactly_one_201()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 1, bays: 2, vehicles: 20);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var responses = await ParallelRequests.SendTogetherAsync(20, index => advisor.BookAsync(d, NineBerlin, vehicle: index));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Equal(Enumerable.Repeat<string?>("slot_unavailable", 19), await ConflictCodesAsync(responses));
        Assert.Equal(1, await db.Appointments.CountAsync(
            appointment => appointment.DealershipId == d.Dealership.Id && appointment.Status != AppointmentStatus.Cancelled && appointment.StartUtc == EightUtc,
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ten_parallel_requests_with_same_key_create_one_appointment()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var key = Guid.NewGuid().ToString();

        var responses = await ParallelRequests.SendTogetherAsync(10, _ => client.BookAsync(d, NineBerlin, idempotencyKey: key));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var ids = await Task.WhenAll(responses.Select(async response =>
            (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("id").GetGuid()));
        Assert.Single(ids.Distinct());
        Assert.Single(responses, response => !response.Headers.Contains(IdempotencyHeaders.Replayed));
        Assert.Equal(1, await db.Appointments.CountAsync(appointment => appointment.IdempotencyKey == key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Six_parallel_requests_with_two_technicians_and_two_bays_book_exactly_two()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2, vehicles: 6);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var responses = await ParallelRequests.SendTogetherAsync(6, index => advisor.BookAsync(d, NineBerlin, vehicle: index));

        Assert.Equal(2, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(Enumerable.Repeat<string?>("slot_unavailable", 4), await ConflictCodesAsync(responses));
        var rows = await db.Appointments.AsNoTracking()
            .Where(appointment => appointment.DealershipId == d.Dealership.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows.Select(row => row.TechnicianId).Distinct().Count());
        Assert.Equal(2, rows.Select(row => row.BayId).Distinct().Count());
    }

    [Fact]
    public async Task Twelve_parallel_bookings_with_six_technicians_and_six_bays_book_exactly_six()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 6, bays: 6, vehicles: 12);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var responses = await ParallelRequests.SendTogetherAsync(12, index => advisor.BookAsync(d, NineBerlin, vehicle: index));

        Assert.Equal(6, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(Enumerable.Repeat<string?>("slot_unavailable", 6), await ConflictCodesAsync(responses));
        var rows = await db.Appointments.AsNoTracking()
            .Where(appointment => appointment.DealershipId == d.Dealership.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(6, rows.Count);
        Assert.Equal(6, rows.Select(row => row.TechnicianId).Distinct().Count());
        Assert.Equal(6, rows.Select(row => row.BayId).Distinct().Count());
    }

    [Fact]
    public async Task Parallel_bookings_of_one_vehicle_at_different_dealerships_give_one_201_and_vehicle_busy()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var dealerships = new List<TestDealership> { d };
        for (var other = 1; other < 6; other++)
        {
            dealerships.Add(await TestData.CreateDealershipAsync(db) with { Vehicles = d.Vehicles });
        }

        await using var factory = CreateFactory();
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var responses = await ParallelRequests.SendTogetherAsync(6, index => customer.BookAsync(dealerships[index], NineBerlin));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Equal(Enumerable.Repeat<string?>("vehicle_busy", 5), await ConflictCodesAsync(responses));
        Assert.Equal(1, await db.Appointments.CountAsync(appointment => appointment.VehicleId == d.Vehicles[0].Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Parallel_bookings_naming_one_technician_give_one_201_and_technician_busy()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2, vehicles: 6);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var responses = await ParallelRequests.SendTogetherAsync(
            6,
            index => advisor.BookAsync(d, NineBerlin, vehicle: index, technicianId: d.Technicians[0].Id));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Equal(Enumerable.Repeat<string?>("technician_busy", 5), await ConflictCodesAsync(responses));
        Assert.Equal(1, await db.Appointments.CountAsync(appointment => appointment.DealershipId == d.Dealership.Id, TestContext.Current.CancellationToken));
    }
}