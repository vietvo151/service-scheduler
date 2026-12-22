using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Features.Appointments;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public sealed class IdempotencyTests(PostgresFixture postgres)
{
    private const string NineBerlin = "2027-01-12T09:00:00+01:00";
    private const string TenBerlin = "2027-01-12T10:00:00+01:00";

    private ApiFactory CreateFactory() => new(postgres.ConnectionString, timeProvider: TestClock.Create());

    private static async Task<Guid> IdAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("id").GetGuid();

    [Fact]
    public async Task Replay_with_same_key_and_body_returns_201_with_same_id_and_replayed_header()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var key = Guid.NewGuid().ToString();

        var first = await client.BookAsync(d, NineBerlin, idempotencyKey: key);
        var replay = await client.BookAsync(d, NineBerlin, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(await IdAsync(first), await IdAsync(replay));
        Assert.False(first.Headers.Contains(IdempotencyHeaders.Replayed));
        Assert.Equal(["true"], replay.Headers.GetValues(IdempotencyHeaders.Replayed));
        Assert.Equal(first.Headers.Location, replay.Headers.Location);
        Assert.Equal(1, await db.Appointments.CountAsync(appointment => appointment.IdempotencyKey == key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Same_key_with_different_body_returns_422_idempotency_key_reused()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var key = Guid.NewGuid().ToString();

        await client.BookAsync(d, NineBerlin, idempotencyKey: key);
        var response = await client.BookAsync(d, TenBerlin, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("idempotency_key_reused", await response.ProblemCodeAsync());
        Assert.Equal(1, await db.Appointments.CountAsync(appointment => appointment.IdempotencyKey == key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Same_key_with_equivalent_start_in_other_offset_replays()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var key = Guid.NewGuid().ToString();

        var first = await client.BookAsync(d, NineBerlin, idempotencyKey: key);
        var replay = await client.BookAsync(d, "2027-01-12T08:00:00Z", idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(await IdAsync(first), await IdAsync(replay));
        Assert.Equal(["true"], replay.Headers.GetValues(IdempotencyHeaders.Replayed));
    }

    [Fact]
    public async Task Key_is_not_consumed_by_a_409()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, vehicles: 2);
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var key = Guid.NewGuid().ToString();

        await client.BookAsync(d, NineBerlin);
        var taken = await client.BookAsync(d, NineBerlin, vehicle: 1, idempotencyKey: key);
        var retry = await client.BookAsync(d, TenBerlin, vehicle: 1, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.False(retry.Headers.Contains(IdempotencyHeaders.Replayed));
    }

    [Fact]
    public async Task Same_key_from_another_caller_books_separately()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db, vehicles: 2);
        await using var factory = CreateFactory();
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));
        var key = Guid.NewGuid().ToString();

        var customerBooking = await customer.BookAsync(d, NineBerlin, idempotencyKey: key);
        var advisorBooking = await advisor.BookAsync(d, TenBerlin, vehicle: 1, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, customerBooking.StatusCode);
        Assert.Equal(HttpStatusCode.Created, advisorBooking.StatusCode);
        Assert.NotEqual(await IdAsync(customerBooking), await IdAsync(advisorBooking));
        Assert.Equal(2, await db.Appointments.CountAsync(appointment => appointment.IdempotencyKey == key, TestContext.Current.CancellationToken));
    }
}