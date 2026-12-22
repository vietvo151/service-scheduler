using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;

namespace ServiceScheduler.Api.Tests.Features.Customers;

public sealed class VehicleEndpointTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Customer_lists_own_vehicles()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db, vehicles: 3);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(created.Customer.Id));

        var response = await client.GetAsync($"/customers/{created.Customer.Id}/vehicles", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var vehicles = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(
            created.Vehicles.Select(vehicle => vehicle.Id).Order(),
            vehicles.EnumerateArray().Select(vehicle => vehicle.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Customer_adds_own_vehicle_with_uppercased_vin()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(created.Customer.Id));
        var vin = TestData.NewVin();

        var response = await client.PostAsync($"/customers/{created.Customer.Id}/vehicles", VehicleBody(vin.ToLowerInvariant()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(vin, body.GetProperty("vin").GetString());
        Assert.Equal(created.Customer.Id, body.GetProperty("customerId").GetGuid());
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal(7, id.Version);
        Assert.True(await db.Vehicles.AnyAsync(vehicle => vehicle.Id == id && vehicle.Vin == vin, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Advisor_adds_vehicle_for_any_customer()
    {
        await using var db = postgres.CreateDbContext();
        var advisorDealership = await TestData.CreateDealershipAsync(db);
        var customerDealership = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(advisorDealership.Dealership.Id));

        var response = await client.PostAsync($"/customers/{customerDealership.Customer.Id}/vehicles", VehicleBody(TestData.NewVin()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Customer_listing_another_customers_vehicles_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var own = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(own.Customer.Id));

        var response = await client.GetAsync($"/customers/{other.Customer.Id}/vehicles", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Customer_adding_vehicle_for_another_customer_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var own = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(own.Customer.Id));
        var vin = TestData.NewVin();

        var response = await client.PostAsync($"/customers/{other.Customer.Id}/vehicles", VehicleBody(vin), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(await db.Vehicles.AnyAsync(vehicle => vehicle.Vin == vin, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Unknown_customer_returns_404()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(created.Dealership.Id));
        var unknownCustomerId = Guid.CreateVersion7();

        var list = await client.GetAsync($"/customers/{unknownCustomerId}/vehicles", TestContext.Current.CancellationToken);
        var add = await client.PostAsync($"/customers/{unknownCustomerId}/vehicles", VehicleBody(TestData.NewVin()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, add.StatusCode);
    }

    [Fact]
    public async Task Registered_vin_returns_409_vehicle_already_registered()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        var other = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(other.Customer.Id));

        var response = await client.PostAsync($"/customers/{other.Customer.Id}/vehicles", VehicleBody(created.Vehicles[0].Vin), TestContext.Current.CancellationToken);

        await AssertAlreadyRegisteredAsync(response);
    }

    [Fact]
    public async Task Vin_differing_only_in_case_returns_409()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(created.Customer.Id));

        var response = await client.PostAsync($"/customers/{created.Customer.Id}/vehicles", VehicleBody(created.Vehicles[0].Vin.ToLowerInvariant()), TestContext.Current.CancellationToken);

        await AssertAlreadyRegisteredAsync(response);
    }

    [Theory]
    [InlineData("ABCDEFGH12345678", "Make", "Model", 2024)]
    [InlineData("ABCDEFGHI23456789", "Make", "Model", 2024)]
    [InlineData("ABCDEFGH123456789", "Make", "Model", 1899)]
    [InlineData("ABCDEFGH123456789", "", "Model", 2024)]
    public async Task Invalid_vehicle_body_returns_400_validation_failed(string vin, string make, string model, int year)
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(created.Customer.Id));

        var response = await client.PostAsync($"/customers/{created.Customer.Id}/vehicles", VehicleBody(vin, make, model, year), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.NotEmpty(problem.GetProperty("errors").EnumerateObject());
    }

    [Fact]
    public async Task Parallel_registrations_of_one_vin_give_one_201()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        var vin = TestData.NewVin();
        var clients = Enumerable.Range(0, 5)
            .Select(_ => factory.CreateClient(Caller.Advisor(created.Dealership.Id)))
            .ToArray();

        var responses = await ParallelRequests.SendTogetherAsync(
            clients.Length,
            index => clients[index].PostAsync($"/customers/{created.Customer.Id}/vehicles", VehicleBody(vin), TestContext.Current.CancellationToken));

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        foreach (var conflict in responses.Where(response => response.StatusCode != HttpStatusCode.Created))
        {
            await AssertAlreadyRegisteredAsync(conflict);
        }

        Assert.Equal(1, await db.Vehicles.CountAsync(vehicle => vehicle.Vin == vin, TestContext.Current.CancellationToken));
        foreach (var client in clients)
        {
            client.Dispose();
        }
    }

    [Fact]
    public async Task Missing_token_returns_401()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var list = await client.GetAsync($"/customers/{created.Customer.Id}/vehicles", TestContext.Current.CancellationToken);
        var add = await client.PostAsync($"/customers/{created.Customer.Id}/vehicles", VehicleBody(TestData.NewVin()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, add.StatusCode);
    }

    private static StringContent VehicleBody(string vin, string make = "Make", string model = "Model", int year = 2024) =>
        new(
            JsonSerializer.Serialize(new { vin, make, model, year }),
            Encoding.UTF8,
            "application/json");

    private static async Task AssertAlreadyRegisteredAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("vehicle_already_registered", problem.GetProperty("code").GetString());
    }
}