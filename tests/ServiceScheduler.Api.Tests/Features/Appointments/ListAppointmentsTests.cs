using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Features.DevTokens;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public sealed class ListAppointmentsTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Jan12At0800 = new(2027, 1, 12, 8, 0, 0, TimeSpan.Zero);

    private sealed record Seeded(TestDealership D1, TestDealership D2, Guid[] D1Ids, Guid CancelledId);

    private ApiFactory CreateFactory() => new(postgres.ConnectionString, timeProvider: TestClock.Create());

    private async Task<Seeded> SeedAsync()
    {
        await using var db = postgres.CreateDbContext();
        var d1 = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2, vehicles: 2);
        var d2 = await TestData.CreateDealershipAsync(db, technicians: 2, bays: 2, vehicles: 2);
        var first = await TestData.AddAppointmentAsync(db, d1, Jan12At0800);
        var second = await TestData.AddAppointmentAsync(db, d1, Jan12At0800.AddHours(2));
        var nextDay = await TestData.AddAppointmentAsync(db, d1, Jan12At0800.AddDays(1));
        await TestData.AddAppointmentAsync(db, d2, Jan12At0800);
        var cancelled = await TestData.AddAppointmentAsync(db, d1, Jan12At0800.AddHours(4), cancelled: true);
        return new Seeded(d1, d2, [first.Id, second.Id, cancelled.Id, nextDay.Id], cancelled.Id);
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    private static async Task<List<Guid>> IdsAsync(HttpResponseMessage response) =>
        (await BodyAsync(response)).EnumerateArray().Select(item => item.GetProperty("id").GetGuid()).ToList();

    private static Task<HttpResponseMessage> ListAsync(HttpClient client, string query) =>
        client.GetAsync($"/appointments?{query}", TestContext.Current.CancellationToken);

    [Fact]
    public async Task Customer_lists_only_own_appointments()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var customer = factory.CreateClient(Caller.Customer(seeded.D1.Customer.Id));

        var response = await ListAsync(customer, "from=2027-01-12T00:00:00Z&to=2027-01-14T00:00:00Z");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(seeded.D1Ids.Order(), (await IdsAsync(response)).Order());
    }

    [Fact]
    public async Task Advisor_day_sheet_lists_own_dealership_in_start_order()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, $"dealershipId={seeded.D1.Dealership.Id}&from=2027-01-12T00:00:00%2B01:00&to=2027-01-13T00:00:00%2B01:00");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await BodyAsync(response)).EnumerateArray().ToList();
        Assert.Equal(
            [Jan12At0800, Jan12At0800.AddHours(2), Jan12At0800.AddHours(4)],
            items.Select(item => item.GetProperty("startUtc").GetDateTimeOffset()));
        Assert.All(items, item => Assert.Equal(seeded.D1.Dealership.Id, item.GetProperty("dealershipId").GetGuid()));
    }

    [Fact]
    public async Task Range_start_is_inclusive_and_end_is_exclusive()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, "from=2027-01-12T08:00:00Z&to=2027-01-12T10:00:00Z");

        Assert.Equal(1, (await BodyAsync(response)).GetArrayLength());
    }

    [Fact]
    public async Task Advisor_without_dealership_id_gets_own_dealership()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, "from=2027-01-12T00:00:00Z&to=2027-01-14T00:00:00Z");

        Assert.Equal(seeded.D1Ids.Order(), (await IdsAsync(response)).Order());
    }

    [Fact]
    public async Task Advisor_asking_for_other_dealership_returns_404()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, $"dealershipId={seeded.D2.Dealership.Id}&from=2027-01-12T00:00:00Z&to=2027-01-14T00:00:00Z");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Advisor_with_malformed_dealership_claim_gets_404()
    {
        await SeedAsync();
        var time = TestClock.Create();
        await using var factory = new ApiFactory(postgres.ConnectionString, timeProvider: time);
        var now = time.GetUtcNow().UtcDateTime;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim(SchedulerClaims.Subject, "advisor-malformed"),
                new Claim(SchedulerClaims.Role, Roles.ServiceAdvisor),
                new Claim(SchedulerClaims.DealershipId, "x"),
            ]),
            Issuer = DevTokenIssuer.Issuer,
            Audience = DevTokenIssuer.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + DevTokenIssuer.Lifetime,
            SigningCredentials = new SigningCredentials(
                DevTokenIssuer.SigningKey(factory.Services.GetRequiredService<IConfiguration>()),
                SecurityAlgorithms.HmacSha256),
        });
        using var advisor = factory.CreateClient();
        advisor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await ListAsync(advisor, "from=2027-01-12T00:00:00Z&to=2027-01-14T00:00:00Z");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("startUtc", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Admin_lists_any_dealership()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var admin = factory.CreateClient(Caller.Admin());

        var response = await ListAsync(admin, $"dealershipId={seeded.D2.Dealership.Id}&from=2027-01-12T00:00:00Z&to=2027-01-14T00:00:00Z");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, (await BodyAsync(response)).GetArrayLength());
    }

    [Fact]
    public async Task Status_filter_returns_only_matching()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, "from=2027-01-12T00:00:00Z&to=2027-01-14T00:00:00Z&status=Cancelled");

        Assert.Equal([seeded.CancelledId], await IdsAsync(response));
    }

    [Fact]
    public async Task Range_of_exactly_31_days_is_accepted()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, "from=2027-01-12T00:00:00Z&to=2027-02-12T00:00:00Z");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Range_over_31_days_returns_400_validation_failed()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, "from=2027-01-12T00:00:00Z&to=2027-02-12T00:00:01Z");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", (await BodyAsync(response)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("to=2027-01-13T00:00:00Z")]
    [InlineData("from=2027-01-12T00:00:00Z")]
    [InlineData("from=2027-01-12T00:00:00Z&to=2027-01-12T00:00:00Z")]
    [InlineData("from=2027-01-13T00:00:00Z&to=2027-01-12T00:00:00Z")]
    [InlineData("from=2027-01-12T00:00:00&to=2027-01-13T00:00:00Z")]
    [InlineData("from=2027-01-12T00:00:00Z&to=2027-01-13T00:00:00Z&status=Done")]
    public async Task Bad_range_returns_400_validation_failed(string query)
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", (await BodyAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unencoded_plus_offset_returns_400_with_hint()
    {
        var seeded = await SeedAsync();
        await using var factory = CreateFactory();
        using var advisor = factory.CreateClient(Caller.Advisor(seeded.D1.Dealership.Id));

        var response = await ListAsync(advisor, "from=2027-01-12T00:00:00+01:00&to=2027-01-13T00:00:00Z");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await BodyAsync(response);
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.Contains("%2B", problem.GetProperty("errors").GetProperty("from")[0].GetString());
    }

    [Fact]
    public async Task Missing_token_returns_401()
    {
        await using var factory = CreateFactory();
        using var anonymous = factory.CreateClient();

        var response = await ListAsync(anonymous, "from=2027-01-12T00:00:00Z&to=2027-01-13T00:00:00Z");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task List_route_is_in_openapi_document()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(document.RootElement.GetProperty("paths").GetProperty("/appointments").TryGetProperty("get", out _));
    }
}