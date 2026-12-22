using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;

using Microsoft.Extensions.DependencyInjection;

using ServiceScheduler.Api.Common.Auth;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public sealed class BookingTelemetryTests(PostgresFixture postgres)
{
    private const string BookSpan = "appointments.book";
    private const string NineBerlin = "2027-01-12T09:00:00+01:00";

    private ApiFactory CreateFactory() => new(postgres.ConnectionString, timeProvider: TestClock.Create());

    [Fact]
    public async Task Successful_booking_emits_span_with_ids_and_outcome()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var traceId = ActivityTraceId.CreateRandom();
        using var spans = new SpanCapture(traceId, BookSpan);

        var response = await client.BookAsync(d, NineBerlin, traceId: traceId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var span = await spans.StoppedAsync();
        Assert.Equal(d.Dealership.Id.ToString("D"), span.GetTagItem("dealership.id"));
        Assert.Equal(d.ServiceType.Id.ToString("D"), span.GetTagItem("service_type.id"));
        Assert.Equal(1, span.GetTagItem("booking.attempts"));
        Assert.Equal("created", span.GetTagItem("booking.outcome"));
        var tagValues = span.TagObjects.Select(tag => tag.Value?.ToString() ?? string.Empty).ToList();
        Assert.DoesNotContain(tagValues, value => new[] { d.Customer.Name, d.Customer.Email, d.Customer.Phone, d.Vehicles[0].Vin }
            .Any(personal => value.Contains(personal, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Conflict_span_carries_the_code()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, vehicles: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        await client.BookAsync(d, NineBerlin);
        var traceId = ActivityTraceId.CreateRandom();
        using var spans = new SpanCapture(traceId, BookSpan);

        var response = await client.BookAsync(d, NineBerlin, vehicle: 1, traceId: traceId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var span = await spans.StoppedAsync();
        Assert.Equal("slot_unavailable", span.GetTagItem("booking.outcome"));
    }

    [Fact]
    public async Task Replay_span_has_outcome_replayed()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var key = Guid.NewGuid().ToString();
        await client.BookAsync(d, NineBerlin, idempotencyKey: key);
        var traceId = ActivityTraceId.CreateRandom();
        using var spans = new SpanCapture(traceId, BookSpan);

        var response = await client.BookAsync(d, NineBerlin, idempotencyKey: key, traceId: traceId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var span = await spans.StoppedAsync();
        Assert.Equal("replayed", span.GetTagItem("booking.outcome"));
    }

    [Fact]
    public async Task Booking_metrics_count_bookings_attempts_and_conflicts()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, vehicles: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        using var metrics = new MetricCapture(factory.Services.GetRequiredService<IMeterFactory>());

        var booked = await client.BookAsync(d, NineBerlin);
        var conflicted = await client.BookAsync(d, NineBerlin, vehicle: 1);

        Assert.Equal(HttpStatusCode.Created, booked.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflicted.StatusCode);
        Assert.Equal(1, metrics.Total("scheduler.appointments.booked"));
        Assert.Equal(1, metrics.Total("scheduler.booking.attempts"));
        Assert.Equal(1, metrics.Total("scheduler.appointments.conflicts", "slot_unavailable"));
        Assert.Equal(1, metrics.Total("scheduler.appointments.conflicts"));
    }
}