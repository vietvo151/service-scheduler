using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Seed;
using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Tests.Features.Availability;

public sealed class AvailabilityEndpointTests(PostgresFixture postgres)
{
    private const string BerlinTuesday = "2027-01-12";
    private static readonly DateTimeOffset EightUtc = DateTimeOffset.Parse("2027-01-12T08:00:00Z");

    [Fact]
    public async Task Availability_lists_free_starts_for_a_day()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, created.Dealership.Id, created.ServiceType.Id, BerlinTuesday);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(created.Dealership.Id, body.GetProperty("dealershipId").GetGuid());
        Assert.Equal(created.ServiceType.Id, body.GetProperty("serviceTypeId").GetGuid());
        Assert.Equal(BerlinTuesday, body.GetProperty("date").GetString());
        Assert.Equal("Europe/Berlin", body.GetProperty("timeZone").GetString());
        var slots = body.GetProperty("slots");
        Assert.Equal(37, slots.GetArrayLength());
        Assert.Equal(DateTimeOffset.Parse("2027-01-12T07:00:00+00:00"), slots[0].GetProperty("startUtc").GetDateTimeOffset());
        Assert.Equal(DateTimeOffset.Parse("2027-01-12T08:00:00+00:00"), slots[0].GetProperty("endUtc").GetDateTimeOffset());
        Assert.Equal("2027-01-12T08:00:00+01:00", slots[0].GetProperty("startLocal").GetString());
    }

    [Fact]
    public async Task Booked_slot_is_missing_and_back_to_back_start_is_listed()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await TestData.AddAppointmentAsync(db, created, EightUtc);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var starts = await GetStartsAsync(client, created.Dealership.Id, created.ServiceType.Id, BerlinTuesday);

        Assert.DoesNotContain(EightUtc, starts);
        Assert.DoesNotContain(EightUtc.AddMinutes(-45), starts);
        Assert.Contains(EightUtc.AddMinutes(-60), starts);
        Assert.Contains(EightUtc.AddMinutes(60), starts);
    }

    [Fact]
    public async Task Cancelled_appointment_does_not_block()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await TestData.AddAppointmentAsync(db, created, EightUtc, cancelled: true);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var starts = await GetStartsAsync(client, created.Dealership.Id, created.ServiceType.Id, BerlinTuesday);

        Assert.Equal(37, starts.Count);
        Assert.Contains(EightUtc, starts);
    }

    [Fact]
    public async Task Inactive_technician_does_not_count()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db, technicians: 1, bays: 2);
        await AddInactiveTechnicianAsync(db, created);
        await TestData.AddAppointmentAsync(db, created, EightUtc);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var starts = await GetStartsAsync(client, created.Dealership.Id, created.ServiceType.Id, BerlinTuesday);

        Assert.DoesNotContain(EightUtc, starts);
    }

    [Fact]
    public async Task Inactive_bay_does_not_count()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 1);
        await AddInactiveBayAsync(db, created);
        await TestData.AddAppointmentAsync(db, created, EightUtc);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var starts = await GetStartsAsync(client, created.Dealership.Id, created.ServiceType.Id, BerlinTuesday);

        Assert.DoesNotContain(EightUtc, starts);
    }

    [Fact]
    public async Task Booking_of_other_service_type_blocks_shared_technician()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        var otherServiceType = new ServiceType
        {
            Id = Guid.CreateVersion7(),
            Name = "Other service",
            DurationMinutes = 60,
            RequiredSkillId = created.ServiceType.RequiredSkillId,
            RequiredSkill = created.ServiceType.RequiredSkill,
            RequiredBayType = BayType.General,
            IsActive = true,
        };
        db.Add(otherServiceType);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await TestData.AddAppointmentAsync(db, created with { ServiceType = otherServiceType }, EightUtc);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var starts = await GetStartsAsync(client, created.Dealership.Id, created.ServiceType.Id, BerlinTuesday);

        Assert.DoesNotContain(EightUtc, starts);
    }

    [Theory]
    [InlineData("2027-01-17")]
    [InlineData("2027-01-04")]
    [InlineData("2027-04-20")]
    public async Task Closed_past_and_out_of_range_dates_return_empty_slots(string date)
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, created.Dealership.Id, created.ServiceType.Id, date);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(0, body.GetProperty("slots").GetArrayLength());
    }

    [Theory]
    [InlineData("0001-01-01", "Europe/Berlin")]
    [InlineData("9999-12-31", "America/Chicago")]
    public async Task Dates_at_the_edge_of_the_calendar_return_empty_slots(string date, string timeZone)
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db, timeZone: timeZone);
        await db.Set<OpeningHours>()
            .Where(hours => hours.DealershipId == created.Dealership.Id)
            .ExecuteUpdateAsync(
                update => update.SetProperty(hours => hours.OpensAt, new TimeOnly(0, 0)).SetProperty(hours => hours.ClosesAt, new TimeOnly(23, 59)),
                TestContext.Current.CancellationToken);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, created.Dealership.Id, created.ServiceType.Id, date);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(0, body.GetProperty("slots").GetArrayLength());
    }

    [Fact]
    public async Task Unknown_dealership_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, Guid.NewGuid(), created.ServiceType.Id, BerlinTuesday);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_service_type_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, created.Dealership.Id, Guid.NewGuid(), BerlinTuesday);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Inactive_service_type_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        var inactive = new ServiceType
        {
            Id = Guid.CreateVersion7(),
            Name = "Retired service",
            DurationMinutes = 60,
            RequiredSkillId = created.ServiceType.RequiredSkillId,
            RequiredSkill = created.ServiceType.RequiredSkill,
            RequiredBayType = BayType.General,
            IsActive = false,
        };
        db.Add(inactive);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, created.Dealership.Id, inactive.Id, BerlinTuesday);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("serviceTypeId={serviceTypeId}")]
    [InlineData("serviceTypeId={serviceTypeId}&date=12-01-2027")]
    [InlineData("date=2027-01-12")]
    public async Task Bad_query_returns_400_validation_failed(string query)
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await client.GetAsync(
            $"/dealerships/{created.Dealership.Id}/availability?{query.Replace("{serviceTypeId}", created.ServiceType.Id.ToString())}",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Dealership_without_suitable_bay_returns_422_service_not_offered()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        var evServiceType = new ServiceType
        {
            Id = Guid.CreateVersion7(),
            Name = "EV service",
            DurationMinutes = 60,
            RequiredSkillId = created.ServiceType.RequiredSkillId,
            RequiredSkill = created.ServiceType.RequiredSkill,
            RequiredBayType = BayType.EV,
            IsActive = true,
        };
        db.Add(evServiceType);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, created.Dealership.Id, evServiceType.Id, BerlinTuesday);

        await AssertServiceNotOfferedAsync(response);
    }

    [Fact]
    public async Task Seeded_EV_booking_slot_is_missing_from_Northside_availability()
    {
        await using var factory = await CreateSeededFactoryAsync();
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, DemoIds.Northside, DemoIds.EvBatteryCheck, BerlinTuesday);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var slots = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("slots")
            .EnumerateArray()
            .ToList();
        var starts = slots.Select(slot => slot.GetProperty("startUtc").GetDateTimeOffset()).ToList();
        Assert.DoesNotContain(starts, start => start >= DateTimeOffset.Parse("2027-01-12T14:00:00Z") && start <= DateTimeOffset.Parse("2027-01-12T16:45:00Z"));
        Assert.Equal(DateTimeOffset.Parse("2027-01-12T17:00:00Z"), starts[0]);
        Assert.Equal("2027-01-12T11:00:00-06:00", slots[0].GetProperty("startLocal").GetString());
    }

    [Fact]
    public async Task EV_check_at_Rhein_returns_422_service_not_offered()
    {
        await using var factory = await CreateSeededFactoryAsync();
        using var client = factory.CreateClient();

        var response = await GetAvailabilityAsync(client, DemoIds.Rhein, DemoIds.EvBatteryCheck, BerlinTuesday);

        await AssertServiceNotOfferedAsync(response);
    }

    [Fact]
    public async Task Availability_route_is_in_openapi_document()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.True(document.GetProperty("paths").TryGetProperty("/dealerships/{id}/availability", out _));
    }

    private static async Task AddInactiveTechnicianAsync(SchedulerDbContext db, TestDealership created)
    {
        db.Add(new Technician
        {
            Id = Guid.CreateVersion7(),
            DealershipId = created.Dealership.Id,
            Name = "Inactive technician",
            IsActive = false,
            Skills = [created.ServiceType.RequiredSkill],
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task AddInactiveBayAsync(SchedulerDbContext db, TestDealership created)
    {
        db.Add(new Bay
        {
            Id = Guid.CreateVersion7(),
            DealershipId = created.Dealership.Id,
            Name = "Inactive bay",
            BayType = BayType.General,
            IsActive = false,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<ApiFactory> CreateSeededFactoryAsync() =>
        new(
            await postgres.CreateDatabaseAsync(),
            timeProvider: new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.Parse("2027-01-11T15:00:00Z")),
            settings: new Dictionary<string, string?>
            {
                ["Database:MigrateOnStartup"] = "true",
                ["Seed:Demo"] = "true",
            });

    private static Task<HttpResponseMessage> GetAvailabilityAsync(HttpClient client, Guid dealershipId, Guid serviceTypeId, string date) =>
        client.GetAsync(
            $"/dealerships/{dealershipId}/availability?serviceTypeId={serviceTypeId}&date={date}",
            TestContext.Current.CancellationToken);

    private static async Task<IReadOnlyList<DateTimeOffset>> GetStartsAsync(HttpClient client, Guid dealershipId, Guid serviceTypeId, string date)
    {
        var response = await GetAvailabilityAsync(client, dealershipId, serviceTypeId, date);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return body.GetProperty("slots").EnumerateArray().Select(slot => slot.GetProperty("startUtc").GetDateTimeOffset()).ToList();
    }

    private static async Task AssertServiceNotOfferedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("service_not_offered", problem.GetProperty("code").GetString());
    }
}