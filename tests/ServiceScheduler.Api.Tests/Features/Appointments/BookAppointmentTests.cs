using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public sealed class BookAppointmentTests(PostgresFixture postgres)
{
    private const string NineBerlin = "2027-01-12T09:00:00+01:00";

    private ApiFactory CreateFactory() => new(postgres.ConnectionString, timeProvider: TestClock.Create());

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    [Fact]
    public async Task Customer_books_own_vehicle_and_gets_201_with_location()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await BodyAsync(response);
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal($"/appointments/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(d.Customer.Id, body.GetProperty("customerId").GetGuid());
        Assert.Equal(d.Vehicles[0].Id, body.GetProperty("vehicleId").GetGuid());
        Assert.Equal(d.Dealership.Id, body.GetProperty("dealershipId").GetGuid());
        Assert.Equal(d.ServiceType.Id, body.GetProperty("serviceTypeId").GetGuid());
        Assert.Equal(d.Technicians[0].Id, body.GetProperty("technicianId").GetGuid());
        Assert.Equal(d.Bays[0].Id, body.GetProperty("bayId").GetGuid());
        Assert.Equal("2027-01-12T08:00:00+00:00", body.GetProperty("startUtc").GetString());
        Assert.Equal("2027-01-12T09:00:00+00:00", body.GetProperty("endUtc").GetString());
        Assert.Equal("2027-01-12T09:00:00+01:00", body.GetProperty("startLocal").GetString());
        Assert.Equal("Confirmed", body.GetProperty("status").GetString());
        var row = await db.Appointments.AsNoTracking().SingleAsync(appointment => appointment.Id == id, TestContext.Current.CancellationToken);
        Assert.Equal($"customer-{d.Customer.Id}", row.CreatedBy);
        Assert.Matches("^[0-9a-f]{64}$", row.RequestHash);
    }

    [Fact]
    public async Task Auto_assignment_picks_technicians_and_bays_in_name_order()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2, vehicles: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var first = await BodyAsync(await client.BookAsync(d, NineBerlin));
        var second = await BodyAsync(await client.BookAsync(d, NineBerlin, vehicle: 1));

        Assert.Equal(d.Technicians[0].Id, first.GetProperty("technicianId").GetGuid());
        Assert.Equal(d.Bays[0].Id, first.GetProperty("bayId").GetGuid());
        Assert.Equal(d.Technicians[1].Id, second.GetProperty("technicianId").GetGuid());
        Assert.Equal(d.Bays[1].Id, second.GetProperty("bayId").GetGuid());
    }

    [Fact]
    public async Task Auto_assignment_orders_by_name_not_creation_order()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var suffix = Guid.NewGuid().ToString("N");
        var firstByName = await AddTechnicianAsync(db, d, isActive: true, skilled: true, name: $"A technician {suffix}");
        var bayFirstByName = new Bay
        {
            Id = Guid.CreateVersion7(),
            DealershipId = d.Dealership.Id,
            Name = $"A bay {suffix}",
            BayType = BayType.General,
            IsActive = true,
        };
        db.Add(bayFirstByName);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var body = await BodyAsync(await client.BookAsync(d, NineBerlin));

        Assert.Equal(firstByName.Id, body.GetProperty("technicianId").GetGuid());
        Assert.Equal(bayFirstByName.Id, body.GetProperty("bayId").GetGuid());
    }

    [Fact]
    public async Task Advisor_books_with_named_technician()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var response = await client.BookAsync(d, NineBerlin, technicianId: d.Technicians[1].Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(d.Technicians[1].Id, (await BodyAsync(response)).GetProperty("technicianId").GetGuid());
    }

    [Fact]
    public async Task Back_to_back_bookings_on_one_technician_succeed()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, vehicles: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var first = await client.BookAsync(d, NineBerlin);
        var second = await client.BookAsync(d, "2027-01-12T10:00:00+01:00", vehicle: 1);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
    }

    [Fact]
    public async Task Booking_taken_slot_returns_409_slot_unavailable()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 1, vehicles: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        await client.BookAsync(d, NineBerlin);
        var response = await client.BookAsync(d, NineBerlin, vehicle: 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slot_unavailable", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Overlapping_booking_for_same_vehicle_returns_409_vehicle_busy()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        await client.BookAsync(d, NineBerlin);
        var response = await client.BookAsync(d, "2027-01-12T09:30:00+01:00");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("vehicle_busy", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Vehicle_busy_at_another_dealership_returns_409_vehicle_busy()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        using var otherAdvisor = factory.CreateClient(Caller.Advisor(other.Dealership.Id));

        await customer.BookAsync(d, NineBerlin);
        var response = await otherAdvisor.BookAsync(other with { Vehicles = d.Vehicles }, "2027-01-12T09:30:00+01:00");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("vehicle_busy", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Named_busy_technician_returns_409_technician_busy()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2, vehicles: 2);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var first = await BodyAsync(await advisor.BookAsync(d, NineBerlin));
        var response = await advisor.BookAsync(d, NineBerlin, vehicle: 1, technicianId: d.Technicians[0].Id);

        Assert.Equal(d.Technicians[0].Id, first.GetProperty("technicianId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("technician_busy", await response.ProblemCodeAsync());
    }

    [Theory]
    [InlineData("2027-01-12T09:10:00+01:00", "not_on_grid")]
    [InlineData("2027-01-12T09:00:30+01:00", "not_on_grid")]
    [InlineData("2027-01-11T09:00:00+01:00", "in_the_past")]
    [InlineData("2027-04-13T09:00:00+02:00", "beyond_horizon")]
    [InlineData("2027-01-12T17:30:00+01:00", "outside_opening_hours")]
    [InlineData("2027-01-17T10:00:00+01:00", "outside_opening_hours")]
    public async Task Rule_violations_return_422_with_code(string startTime, string code)
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, startTime);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(code, await response.ProblemCodeAsync());
    }

    [Theory]
    [InlineData("9999-12-31T23:45:00Z", "beyond_horizon")]
    [InlineData("0001-01-01T00:00:00Z", "in_the_past")]
    public async Task Start_time_at_the_edge_of_the_calendar_returns_422_with_code(string startTime, string code)
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, startTime);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(code, await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Dealership_without_suitable_bay_returns_422_service_not_offered()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var evService = new ServiceType
        {
            Id = Guid.CreateVersion7(),
            Name = $"EV service {Guid.NewGuid():N}",
            DurationMinutes = 60,
            RequiredSkillId = d.ServiceType.RequiredSkillId,
            RequiredSkill = d.ServiceType.RequiredSkill,
            RequiredBayType = BayType.EV,
            IsActive = true,
        };
        db.Add(evService);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin, serviceTypeId: evService.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("service_not_offered", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Dealership_without_qualified_technician_returns_422_service_not_offered()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 0);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("service_not_offered", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Named_unqualified_technician_returns_422_technician_not_qualified()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var unqualified = await AddTechnicianAsync(db, d, isActive: true, skilled: false);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var response = await advisor.BookAsync(d, NineBerlin, technicianId: unqualified.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("technician_not_qualified", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Named_technician_of_other_dealership_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var response = await advisor.BookAsync(d, NineBerlin, technicianId: other.Technicians[0].Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Inactive_named_technician_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var inactive = await AddTechnicianAsync(db, d, isActive: false, skilled: true);
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var response = await advisor.BookAsync(d, NineBerlin, technicianId: inactive.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Missing_idempotency_key_returns_400_idempotency_key_missing()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.PostBookingAsync(ValidBody(d), idempotencyKey: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("idempotency_key_missing", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Blank_idempotency_key_returns_400_idempotency_key_missing()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin, idempotencyKey: "   ");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("idempotency_key_missing", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Idempotency_key_longer_than_255_returns_400_validation_failed()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin, idempotencyKey: new string('k', 256));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", await response.ProblemCodeAsync());
    }

    [Theory]
    [InlineData("key with space")]
    [InlineData("key\twith-tab")]
    public async Task Idempotency_key_outside_printable_ascii_returns_400_validation_failed(string idempotencyKey)
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin, idempotencyKey: idempotencyKey);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Start_time_without_offset_returns_400_validation_failed()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, "2027-01-12T09:00:00");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Missing_vehicle_id_returns_400_validation_failed()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var body = new { dealershipId = d.Dealership.Id, serviceTypeId = d.ServiceType.Id, startTime = NineBerlin };

        var response = await client.PostBookingAsync(body, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Customer_naming_a_technician_returns_400_validation_failed()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin, technicianId: d.Technicians[0].Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", await response.ProblemCodeAsync());
    }

    [Fact]
    public async Task Customer_booking_another_customers_vehicle_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var otherCustomer = factory.CreateClient(Caller.Customer(other.Customer.Id));

        var response = await otherCustomer.BookAsync(d, NineBerlin);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Advisor_booking_at_other_dealership_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var otherAdvisor = factory.CreateClient(Caller.Advisor(other.Dealership.Id));

        var response = await otherAdvisor.BookAsync(d, NineBerlin);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_service_type_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await client.BookAsync(d, NineBerlin, serviceTypeId: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Missing_token_returns_401()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.BookAsync(d, NineBerlin);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_book_returns_403()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Admin());

        var response = await client.BookAsync(d, NineBerlin);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Booking_route_is_in_openapi_document()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var post = document.RootElement.GetProperty("paths").GetProperty("/appointments").GetProperty("post");
        Assert.Contains(
            post.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "Idempotency-Key" && parameter.GetProperty("in").GetString() == "header");
    }

    private static object ValidBody(TestDealership d) => new
    {
        vehicleId = d.Vehicles[0].Id,
        dealershipId = d.Dealership.Id,
        serviceTypeId = d.ServiceType.Id,
        startTime = NineBerlin,
    };

    private static async Task<Technician> AddTechnicianAsync(
        SchedulerDbContext db, TestDealership d, bool isActive, bool skilled, string? name = null)
    {
        var skill = await db.Skills.SingleAsync(candidate => candidate.Id == d.ServiceType.RequiredSkillId, TestContext.Current.CancellationToken);
        var technician = new Technician
        {
            Id = Guid.CreateVersion7(),
            DealershipId = d.Dealership.Id,
            Name = name ?? $"Extra technician {Guid.NewGuid():N}",
            IsActive = isActive,
            Skills = skilled ? [skill] : [],
        };
        db.Add(technician);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return technician;
    }
}