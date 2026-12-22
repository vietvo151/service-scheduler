using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;

namespace ServiceScheduler.Api.Tests.Features.Customers;

public sealed class CustomerSearchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Advisor_creates_walk_in_customer()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(created.Dealership.Id));
        var email = $"walk.in-{Guid.NewGuid():N}@example.test";

        var response = await client.PostAsync("/customers", Json($$"""{"name":"Walk In","email":" {{email.ToUpperInvariant()}} ","phone":"+15550100"}"""), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(email, body.GetProperty("email").GetString());
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal(7, id.Version);
        Assert.True(await db.Customers.AnyAsync(customer => customer.Id == id && customer.Email == email, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Search_by_email_ignores_case_and_whitespace()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(created.Dealership.Id));

        var response = await client.GetAsync($"/customers?email={Uri.EscapeDataString($"  {created.Customer.Email.ToUpperInvariant()} ")}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var customers = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var found = Assert.Single(customers.EnumerateArray());
        Assert.Equal(created.Customer.Id, found.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Search_without_email_returns_400_validation_failed()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(created.Dealership.Id));

        var response = await client.GetAsync("/customers", TestContext.Current.CancellationToken);

        await AssertValidationFailedAsync(response);
    }

    [Theory]
    [InlineData("""{"name":"","email":"a@b.test","phone":"+1555"}""")]
    [InlineData("""{"name":"X","email":"not-an-email","phone":"+1555"}""")]
    [InlineData("""{"name":"X","email":"a@b.test","phone":""}""")]
    public async Task Invalid_customer_body_returns_400_validation_failed(string body)
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(created.Dealership.Id));

        var response = await client.PostAsync("/customers", Json(body), TestContext.Current.CancellationToken);

        var problem = await AssertValidationFailedAsync(response);
        Assert.NotEmpty(problem.GetProperty("errors").EnumerateObject());
    }

    [Fact]
    public async Task Customer_token_cannot_search_customers_returns_403()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Customer(created.Customer.Id));

        var response = await client.GetAsync($"/customers?email={Uri.EscapeDataString(created.Customer.Email)}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Customer_search_span_does_not_contain_email()
    {
        await using var db = postgres.CreateDbContext();
        var created = await TestData.CreateDealershipAsync(db);
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(created.Dealership.Id));
        var traceId = ActivityTraceId.CreateRandom();
        var searchSpanStopped = new TaskCompletionSource<Activity>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    searchSpanStopped.TrySetResult(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/customers?email={Uri.EscapeDataString(created.Customer.Email)}");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var searchSpan = await searchSpanStopped.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var tagValues = searchSpan.TagObjects.Select(tag => tag.Value?.ToString() ?? string.Empty).ToList();
        Assert.NotEmpty(tagValues);
        Assert.DoesNotContain(tagValues, value => value.Contains(created.Customer.Email, StringComparison.OrdinalIgnoreCase)
            || value.Contains(Uri.EscapeDataString(created.Customer.Email), StringComparison.OrdinalIgnoreCase));
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> AssertValidationFailedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        return problem;
    }
}