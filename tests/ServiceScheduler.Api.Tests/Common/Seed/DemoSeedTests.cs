using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Seed;
using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Tests.Common.Seed;

public sealed class DemoSeedTests(PostgresFixture postgres)
{
    private const string Monday = "2027-01-11T12:00:00Z";

    [Fact]
    public async Task Seed_creates_the_demo_dealerships()
    {
        await using var factory = CreateFactory(await postgres.CreateDatabaseAsync(), Monday);
        using var client = factory.CreateClient();

        var dealerships = await client.GetFromJsonAsync<JsonElement>("/dealerships", TestContext.Current.CancellationToken);

        Assert.Equal(2, dealerships.GetArrayLength());
        var northside = dealerships.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == DemoIds.Northside);
        var rhein = dealerships.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == DemoIds.Rhein);
        Assert.Equal("Northside Motors", northside.GetProperty("name").GetString());
        Assert.Equal("America/Chicago", northside.GetProperty("timeZone").GetString());
        Assert.Equal("Europe/Berlin", rhein.GetProperty("timeZone").GetString());
        foreach (var dealership in new[] { northside, rhein })
        {
            var hours = dealership.GetProperty("openingHours").EnumerateArray().ToList();
            Assert.Equal(6, hours.Count);
            Assert.DoesNotContain(hours, row => row.GetProperty("dayOfWeek").GetString() == "Sunday");
            var saturday = hours.Single(row => row.GetProperty("dayOfWeek").GetString() == "Saturday");
            Assert.Equal("09:00:00", saturday.GetProperty("opensAt").GetString());
            Assert.Equal("13:00:00", saturday.GetProperty("closesAt").GetString());
        }
    }

    [Fact]
    public async Task Seed_creates_the_service_catalogue()
    {
        await using var factory = CreateFactory(await postgres.CreateDatabaseAsync(), Monday);
        using var client = factory.CreateClient();

        var serviceTypes = await client.GetFromJsonAsync<JsonElement>("/service-types", TestContext.Current.CancellationToken);

        var summary = serviceTypes.EnumerateArray()
            .Select(item => (
                item.GetProperty("name").GetString(),
                item.GetProperty("durationMinutes").GetInt32(),
                item.GetProperty("requiredBayType").GetString()))
            .Order()
            .ToList();
        Assert.Equal(
            [
                ("Brake pads", 90, "General"),
                ("Diagnostics", 60, "General"),
                ("EV battery check", 120, "EV"),
                ("Oil & filter", 45, "General"),
                ("Wheel alignment", 60, "Alignment"),
            ],
            summary);
    }

    [Fact]
    public async Task Seed_creates_bays_technicians_and_customers()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString, Monday);
        using var client = factory.CreateClient();
        await using var db = CreateDbContext(connectionString);

        var bays = await db.Bays.ToListAsync(TestContext.Current.CancellationToken);
        var technicians = await db.Technicians.Include(technician => technician.Skills).ToListAsync(TestContext.Current.CancellationToken);
        var vehicles = await db.Vehicles.ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal([3, 1, 1], BayCounts(bays, DemoIds.Northside));
        Assert.Equal([2, 1, 0], BayCounts(bays, DemoIds.Rhein));
        var northsideTechnicians = technicians.Where(technician => technician.DealershipId == DemoIds.Northside).ToList();
        Assert.Equal(4, northsideTechnicians.Count);
        Assert.Single(northsideTechnicians, technician => technician.Skills.Any(skill => skill.Id == DemoIds.EvHighVoltageSkill));
        Assert.Equal(3, technicians.Count(technician => technician.DealershipId == DemoIds.Rhein));
        Assert.Equal(2, vehicles.Count(vehicle => vehicle.CustomerId == DemoIds.Alice));
        Assert.Equal(1, vehicles.Count(vehicle => vehicle.CustomerId == DemoIds.Bob));
        Assert.All(vehicles, vehicle => Assert.True(HasValidCheckDigit(vehicle.Vin), vehicle.Vin));
    }

    [Theory]
    [InlineData("2027-01-16T03:00:00Z", "2027-01-18T15:00:00Z")]
    [InlineData("2027-03-12T18:00:00Z", "2027-03-15T14:00:00Z")]
    public async Task Seed_books_EV_check_on_next_business_day_at_9_local(string now, string expectedStartUtc)
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = CreateFactory(connectionString, now);
        using var client = factory.CreateClient();
        await using var db = CreateDbContext(connectionString);

        var appointment = await db.Appointments.SingleAsync(TestContext.Current.CancellationToken);

        var expectedStart = DateTimeOffset.Parse(expectedStartUtc);
        Assert.Equal(DemoIds.SeededEvCheck, appointment.Id);
        Assert.Equal(expectedStart, appointment.StartUtc);
        Assert.Equal(expectedStart.AddMinutes(120), appointment.EndUtc);
        Assert.Equal(DemoIds.NorthsideEvTechnician, appointment.TechnicianId);
        Assert.Equal(DemoIds.NorthsideEvBay, appointment.BayId);
        Assert.Equal(DemoIds.AliceEv, appointment.VehicleId);
        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
        Assert.Equal(DateTimeOffset.Parse(now), appointment.CreatedAtUtc);
    }

    [Fact]
    public async Task Seed_is_skipped_when_database_is_not_empty()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using (var first = CreateFactory(connectionString, Monday))
        {
            using var client = first.CreateClient();
        }

        await using var second = CreateFactory(connectionString, Monday);
        using var secondClient = second.CreateClient();
        await using var db = CreateDbContext(connectionString);

        Assert.Equal(2, await db.Dealerships.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, await db.Appointments.CountAsync(TestContext.Current.CancellationToken));
    }

    private static ApiFactory CreateFactory(string connectionString, string now) =>
        new(
            connectionString,
            timeProvider: new FakeTimeProvider(DateTimeOffset.Parse(now)),
            settings: new Dictionary<string, string?>
            {
                ["Database:MigrateOnStartup"] = "true",
                ["Seed:Demo"] = "true",
            });

    private static SchedulerDbContext CreateDbContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<SchedulerDbContext>();
        SchedulerDbContext.Configure(options, connectionString);
        return new SchedulerDbContext(options.Options);
    }

    private static int[] BayCounts(IEnumerable<Bay> bays, Guid dealershipId) =>
        [.. new[] { BayType.General, BayType.Alignment, BayType.EV }
            .Select(bayType => bays.Count(bay => bay.DealershipId == dealershipId && bay.BayType == bayType))];

    private static bool HasValidCheckDigit(string vin)
    {
        const string Letters = "ABCDEFGHJKLMNPRSTUVWXYZ";
        int[] letterValues = [1, 2, 3, 4, 5, 6, 7, 8, 1, 2, 3, 4, 5, 7, 9, 2, 3, 4, 5, 6, 7, 8, 9];
        int[] weights = [8, 7, 6, 5, 4, 3, 2, 10, 0, 9, 8, 7, 6, 5, 4, 3, 2];
        if (vin.Length != 17)
        {
            return false;
        }

        var sum = 0;
        for (var index = 0; index < 17; index++)
        {
            var value = char.IsDigit(vin[index]) ? vin[index] - '0' : letterValues[Letters.IndexOf(vin[index])];
            sum += value * weights[index];
        }

        var remainder = sum % 11;
        return vin[8] == (remainder == 10 ? 'X' : (char)('0' + remainder));
    }
}