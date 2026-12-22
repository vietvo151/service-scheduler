using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.IdentityModel.JsonWebTokens;

using ServiceScheduler.Api.Common.Seed;

namespace ServiceScheduler.Api.Tests.Features.DevTokens;

public sealed class DevTokenEndpointTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Dev_token_carries_role_and_scope_claims()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/dev/tokens/advisor-northside", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("2027-01-11T20:00:00+00:00", body.GetProperty("expiresAtUtc").GetString());
        var token = new JsonWebTokenHandler().ReadJsonWebToken(body.GetProperty("accessToken").GetString());
        Assert.Equal("service-scheduler-dev", token.Issuer);
        Assert.Equal("service-scheduler", Assert.Single(token.Audiences));
        Assert.Equal("advisor-northside", token.Subject);
        Assert.Equal("ServiceAdvisor", token.GetClaim("role").Value);
        Assert.Equal(DemoIds.Northside.ToString(), token.GetClaim("dealership_id").Value);
        Assert.False(token.TryGetClaim("customer_id", out _));
        Assert.Equal(TimeSpan.FromHours(8), token.ValidTo - token.IssuedAt);
    }

    [Fact]
    public async Task Unknown_seeded_user_returns_404()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/dev/tokens/mallory", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Dev_token_for_alice_works_on_customers_me()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var settings = new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "true", ["Seed:Demo"] = "true" };
        await using var factory = new ApiFactory(connectionString, timeProvider: TestClock.Create(), settings: settings);
        using var client = factory.CreateClient();
        var tokenResponse = await client.PostAsync("/dev/tokens/alice", null, TestContext.Current.CancellationToken);
        var token = (await tokenResponse.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var customer = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(DemoIds.Alice, customer.GetProperty("id").GetGuid());
        Assert.Equal("alice@example.com", customer.GetProperty("email").GetString());
    }
}