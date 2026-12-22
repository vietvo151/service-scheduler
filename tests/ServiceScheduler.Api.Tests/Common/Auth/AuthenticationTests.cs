using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Features.DevTokens;

namespace ServiceScheduler.Api.Tests.Common.Auth;

public sealed class AuthenticationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Missing_token_returns_401()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_signed_with_another_key_returns_401()
    {
        var otherKey = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [DevTokenIssuer.SigningKeySetting] = new string('k', 64) })
            .Build();
        var time = TestClock.Create();
        var forgedToken = new DevTokenIssuer(otherKey, time).Issue(Caller.Customer(Guid.CreateVersion7()));
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: time);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forgedToken.AccessToken);

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Expired_token_returns_401()
    {
        var time = TestClock.Create();
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: time);
        using var client = factory.CreateClient(Caller.Customer(Guid.CreateVersion7()));
        time.Advance(TimeSpan.FromHours(8) + TimeSpan.FromMinutes(6));

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Advisor_token_on_customer_route_returns_403()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: TestClock.Create());
        using var client = factory.CreateClient(Caller.Advisor(Guid.CreateVersion7()));

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Token_not_yet_valid_returns_401()
    {
        var time = TestClock.Create();
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: time);
        var aheadClock = new FakeTimeProvider(TestClock.Now + TimeSpan.FromHours(1));
        var futureToken = new DevTokenIssuer(factory.Services.GetRequiredService<IConfiguration>(), aheadClock).Issue(Caller.Customer(Guid.CreateVersion7()));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", futureToken.AccessToken);

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_signed_with_another_algorithm_returns_401()
    {
        var time = TestClock.Create();
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: time);
        var now = time.GetUtcNow().UtcDateTime;
        var hs384Token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(Caller.Customer(Guid.CreateVersion7()).ToClaims()),
            Issuer = DevTokenIssuer.Issuer,
            Audience = DevTokenIssuer.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + DevTokenIssuer.Lifetime,
            SigningCredentials = new SigningCredentials(
                DevTokenIssuer.SigningKey(factory.Services.GetRequiredService<IConfiguration>()),
                SecurityAlgorithms.HmacSha384),
        });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", hs384Token);

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}