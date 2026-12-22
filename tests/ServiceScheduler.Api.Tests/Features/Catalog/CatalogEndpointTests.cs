using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Tests.Features.Catalog;

public sealed class CatalogEndpointTests(PostgresFixture postgres)
{
    private const string ProblemJson = "application/problem+json";

    [Fact]
    public async Task Dealerships_list_contains_created_dealership_with_its_hours()
    {
        var created = await CreateDealershipAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/dealerships", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dealerships = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var dealership = dealerships.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == created.Dealership.Id);
        Assert.Equal("Europe/Berlin", dealership.GetProperty("timeZone").GetString());
        var openingHours = dealership.GetProperty("openingHours");
        Assert.Equal(5, openingHours.GetArrayLength());
        Assert.Equal("""{"dayOfWeek":"Monday","opensAt":"08:00:00","closesAt":"18:00:00"}""", openingHours[0].GetRawText());
    }

    [Fact]
    public async Task Dealership_by_id_returns_it()
    {
        var created = await CreateDealershipAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/dealerships/{created.Dealership.Id}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dealership = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(created.Dealership.Id, dealership.GetProperty("id").GetGuid());
        Assert.Equal(created.Dealership.Name, dealership.GetProperty("name").GetString());
        Assert.Equal(5, dealership.GetProperty("openingHours").GetArrayLength());
    }

    [Fact]
    public async Task Unknown_dealership_returns_404_problem()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/dealerships/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Malformed_dealership_id_returns_404()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/dealerships/not-a-guid", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Service_types_lists_active_types_with_skill_name()
    {
        var created = await CreateDealershipAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/service-types", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var serviceTypes = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var serviceType = serviceTypes.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == created.ServiceType.Id);
        Assert.Equal(created.ServiceType.Name, serviceType.GetProperty("name").GetString());
        Assert.Equal(60, serviceType.GetProperty("durationMinutes").GetInt32());
        Assert.Equal(created.ServiceType.RequiredSkill.Name, serviceType.GetProperty("requiredSkill").GetString());
        Assert.Equal("General", serviceType.GetProperty("requiredBayType").GetString());
    }

    [Fact]
    public async Task Inactive_service_type_is_not_listed()
    {
        var inactive = await CreateInactiveServiceTypeAsync();
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/service-types", TestContext.Current.CancellationToken);

        var serviceTypes = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(serviceTypes.EnumerateArray(), item => item.GetProperty("id").GetGuid() == inactive.Id);
    }

    [Fact]
    public async Task Catalog_routes_are_in_openapi_document()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        var document = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var paths = document.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/dealerships", out _));
        Assert.True(paths.TryGetProperty("/dealerships/{id}", out var dealershipPath));
        Assert.True(dealershipPath.GetProperty("get").GetProperty("responses").TryGetProperty("404", out _));
        Assert.True(paths.TryGetProperty("/service-types", out _));
    }

    private async Task<TestDealership> CreateDealershipAsync()
    {
        await using var db = postgres.CreateDbContext();
        return await TestData.CreateDealershipAsync(db);
    }

    private async Task<ServiceType> CreateInactiveServiceTypeAsync()
    {
        await using var db = postgres.CreateDbContext();
        var skill = new Skill { Id = Guid.CreateVersion7(), Name = $"Skill {Guid.NewGuid():N}" };
        var inactive = new ServiceType
        {
            Id = Guid.CreateVersion7(),
            Name = $"Retired service {Guid.NewGuid():N}",
            DurationMinutes = 30,
            RequiredSkillId = skill.Id,
            RequiredSkill = skill,
            RequiredBayType = BayType.General,
            IsActive = false,
        };
        db.Add(inactive);
        await db.SaveChangesAsync();
        return inactive;
    }
}