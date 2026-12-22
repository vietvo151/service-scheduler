using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ServiceScheduler.Api.Common.Auth;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public sealed class GetAppointmentTests(PostgresFixture postgres)
{
    private const string NineBerlin = "2027-01-12T09:00:00+01:00";

    private ApiFactory CreateFactory() => new(postgres.ConnectionString, timeProvider: TestClock.Create());

    private static async Task<Guid> BookAsCustomerAsync(ApiFactory factory, TestDealership d)
    {
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var booking = await customer.BookAsync(d, NineBerlin);
        return (await booking.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, Guid id) =>
        client.GetAsync($"/appointments/{id}", TestContext.Current.CancellationToken);

    [Fact]
    public async Task Owner_gets_own_appointment()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        using var customer = factory.CreateClient(Caller.Customer(d.Customer.Id));
        var booking = await customer.BookAsync(d, NineBerlin);
        var booked = await booking.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var id = JsonDocument.Parse(booked).RootElement.GetProperty("id").GetGuid();

        var response = await GetAsync(customer, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(booked, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Advisor_of_dealership_gets_it()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var advisor = factory.CreateClient(Caller.Advisor(d.Dealership.Id));

        var response = await GetAsync(advisor, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Admin_gets_any_appointment()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var admin = factory.CreateClient(Caller.Admin());

        var response = await GetAsync(admin, id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Other_customer_gets_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var otherCustomer = factory.CreateClient(Caller.Customer(other.Customer.Id));

        var response = await GetAsync(otherCustomer, id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Advisor_of_other_dealership_gets_404()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var otherAdvisor = factory.CreateClient(Caller.Advisor(other.Dealership.Id));

        var response = await GetAsync(otherAdvisor, id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_id_returns_404()
    {
        await using var factory = CreateFactory();
        using var admin = factory.CreateClient(Caller.Admin());

        var response = await GetAsync(admin, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Missing_token_returns_401()
    {
        await using var db = postgres.CreateDbContext();
        var d = await TestData.CreateDealershipAsync(db);
        await using var factory = CreateFactory();
        var id = await BookAsCustomerAsync(factory, d);
        using var anonymous = factory.CreateClient();

        var response = await GetAsync(anonymous, id);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}