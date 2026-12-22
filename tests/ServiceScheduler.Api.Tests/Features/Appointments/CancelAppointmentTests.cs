using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Features.Appointments;
using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public sealed class CancelAppointmentTests(PostgresFixture postgres)
{
    private const string NineBerlin = "2027-01-12T09:00:00+01:00";
    private const string CancelledAtTestClockNow = "2027-01-11T12:00:00+00:00";

    private static ApiFactory CreateFactory(PostgresFixture postgres, FakeTimeProvider clock) => new(postgres.ConnectionString, timeProvider: clock);

    private ApiFactory CreateFactory() => CreateFactory(postgres, TestClock.Create());

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    private static async Task<Guid> BookAsCustomerAsync(ApiFactory factory, TestDealership d)
    {
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        return (await BodyAsync(await customer.BookAsync(d, NineBerlin))).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid id) =>
        client.PostAsync($"/appointments/{id}/cancel", null, TestContext.Current.CancellationToken);

    private async Task<string?> CancelledByAsync(Guid id)
    {
        await using var db = postgres.CreateDbContext();
        return await db.Appointments.AsNoTracking()
            .Where(appointment => appointment.Id == id)
            .Select(appointment => appointment.CancelledBy)
            .SingleAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Owner_cancels_before_start_and_gets_200_cancelled()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await CancelAsync(customer, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response);
        Assert.Equal(id, body.GetProperty("id").GetGuid());
        Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        Assert.Equal(CancelledAtTestClockNow, body.GetProperty("cancelledAtUtc").GetString());
        Assert.Equal($"customer-{d.Customer.Id}", await CancelledByAsync(id));
    }

    [Fact]
    public async Task Repeated_cancel_returns_200_and_changes_nothing()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var clock = TestClock.Create();
        await using var factory = CreateFactory(postgres, clock);
        var id = await BookAsCustomerAsync(factory, d);
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        using var admin = factory.CreateClient(Caller.Admin());
        await CancelAsync(customer, id);
        clock.Advance(TimeSpan.FromHours(1));

        var response = await CancelAsync(admin, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response);
        Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        Assert.Equal(CancelledAtTestClockNow, body.GetProperty("cancelledAtUtc").GetString());
        Assert.Equal($"customer-{d.Customer.Id}", await CancelledByAsync(id));
    }

    [Fact]
    public async Task Cancel_at_start_returns_422_appointment_already_started()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var clock = TestClock.Create();
        await using var factory = CreateFactory(postgres, clock);
        var id = await BookAsCustomerAsync(factory, d);
        clock.SetUtcNow(new DateTimeOffset(2027, 1, 12, 8, 0, 0, TimeSpan.Zero));
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));

        var response = await CancelAsync(customer, id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("appointment_already_started", await response.ProblemCodeAsync());
        var current = await customer.GetAsync($"/appointments/{id}", TestContext.Current.CancellationToken);
        Assert.Equal("Confirmed", (await BodyAsync(current)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Advisor_of_dealership_cancels_customer_booking()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var response = await CancelAsync(advisor, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelled", (await BodyAsync(response)).GetProperty("status").GetString());
        Assert.Equal($"advisor-{d.Dealership.Id}", await CancelledByAsync(id));
    }

    [Fact]
    public async Task Other_customer_cancel_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var otherCustomer = factory.CreateClient(Caller.Customer(other.Customer.Id));

        var response = await CancelAsync(otherCustomer, id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(await CancelledByAsync(id));
    }

    [Fact]
    public async Task Advisor_of_other_dealership_cancel_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var otherAdvisor = factory.CreateClient(Caller.Advisor(other.Dealership.Id));

        var response = await CancelAsync(otherAdvisor, id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(await CancelledByAsync(id));
    }

    [Fact]
    public async Task Unknown_id_cancel_returns_404()
    {
        await using var factory = CreateFactory();
        using var admin = factory.CreateClient(Caller.Admin());

        var response = await CancelAsync(admin, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Cancelled_slot_can_be_booked_again()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, technicians: 1, bays: 1, vehicles: 2);
        await using var factory = CreateFactory();
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var first = await BodyAsync(await customer.BookAsync(d, NineBerlin));
        await CancelAsync(customer, first.GetProperty("id").GetGuid());

        var rebooking = await customer.BookAsync(d, NineBerlin, vehicle: 1);

        Assert.Equal(HttpStatusCode.Created, rebooking.StatusCode);
        var second = await BodyAsync(rebooking);
        Assert.Equal(first.GetProperty("technicianId").GetGuid(), second.GetProperty("technicianId").GetGuid());
        Assert.Equal(first.GetProperty("bayId").GetGuid(), second.GetProperty("bayId").GetGuid());
    }

    [Fact]
    public async Task Replay_after_cancel_returns_cancelled_appointment_without_rebooking()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var key = Guid.NewGuid().ToString();
        var id = (await BodyAsync(await customer.BookAsync(d, NineBerlin, idempotencyKey: key))).GetProperty("id").GetGuid();
        await CancelAsync(customer, id);

        var replay = await customer.BookAsync(d, NineBerlin, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(["true"], replay.Headers.GetValues(IdempotencyHeaders.Replayed));
        var body = await BodyAsync(replay);
        Assert.Equal(id, body.GetProperty("id").GetGuid());
        Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        Assert.Equal(1, await db.Appointments.CountAsync(appointment => appointment.IdempotencyKey == key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ten_parallel_cancels_cancel_once()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        using var metrics = new MetricCapture(factory.Services.GetRequiredService<IMeterFactory>());

        var responses = await ParallelRequests.SendTogetherAsync(10, _ => CancelAsync(customer, id));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var stored = await db.Appointments.AsNoTracking()
            .Where(appointment => appointment.Id == id)
            .Select(appointment => new { appointment.Status, appointment.CancelledBy })
            .SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AppointmentStatus.Cancelled, stored.Status);
        Assert.Equal($"customer-{d.Customer.Id}", stored.CancelledBy);
        Assert.Equal(1, metrics.Total("scheduler.appointments.cancelled"));
    }

    [Fact]
    public async Task Missing_token_on_cancel_returns_401()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var anonymous = factory.CreateClient();

        var response = await CancelAsync(anonymous, id);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(await CancelledByAsync(id));
    }

    [Fact]
    public async Task Get_and_cancel_routes_are_in_openapi_document()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.GetProperty("/appointments/{id}").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/appointments/{id}/cancel").TryGetProperty("post", out _));
    }
}