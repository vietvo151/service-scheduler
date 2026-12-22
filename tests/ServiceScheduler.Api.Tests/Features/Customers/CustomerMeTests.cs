using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ServiceScheduler.Api.Common.Auth;

namespace ServiceScheduler.Api.Tests.Features.Customers;

public sealed class CustomerMeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Customer_me_returns_own_profile()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(created.Customer.Id));

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var customer = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(created.Customer.Id, customer.GetProperty("id").GetGuid());
        Assert.Equal(created.Customer.Name, customer.GetProperty("name").GetString());
        Assert.Equal(created.Customer.Email, customer.GetProperty("email").GetString());
        Assert.Equal(created.Customer.Phone, customer.GetProperty("phone").GetString());
    }

    [Fact]
    public async Task Customer_me_for_unknown_customer_returns_404()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(Guid.CreateVersion7()));

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}