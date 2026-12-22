using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Features.DevTokens;

namespace ServiceScheduler.Api.Tests.Common.Auth;

public sealed class ProductionAuthenticationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Dev_tokens_route_is_absent_outside_development()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, "Production");
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/dev/tokens/alice", content: null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var document = await ReadOpenApiDocumentAsync(client);
        Assert.False(document.RootElement.GetProperty("paths").TryGetProperty("/dev/tokens/{seededUser}", out _));
    }

    [Fact]
    public async Task Dev_tokens_route_is_in_openapi_in_development()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var document = await ReadOpenApiDocumentAsync(client);

        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/dev/tokens/{seededUser}", out _));
        Assert.True(paths.TryGetProperty("/customers/me", out _));
    }

    [Fact]
    public async Task Production_startup_fails_without_identity_provider_authority()
    {
        await using var factory = new ApiFactory(
            postgres.ConnectionString,
            "Production",
            settings: new Dictionary<string, string?> { ["Authentication:Authority"] = string.Empty });

        var failure = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("Authentication:Authority", failure.Message);
    }

    [Fact]
    public async Task Production_rejects_dev_token()
    {
        var demoKey = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [DevTokenIssuer.SigningKeySetting] = "service-scheduler-demo-key-accepted-only-in-development-0123456789" })
            .Build();
        var devToken = new DevTokenIssuer(demoKey, TestClock.Create()).Issue(Caller.Customer(Guid.CreateVersion7()));
        await using var factory = new ApiFactory(postgres.ConnectionString, "Production", TestClock.Create());
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", devToken.AccessToken);

        var response = await client.GetAsync("/customers/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task OpenApi_declares_bearer_scheme_on_protected_operations()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString);
        using var client = factory.CreateClient();

        using var document = await ReadOpenApiDocumentAsync(client);

        var root = document.RootElement;
        var bearer = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
        var paths = root.GetProperty("paths");
        Assert.NotEqual(0, paths.GetProperty("/customers/me").GetProperty("get").GetProperty("security").GetArrayLength());
        Assert.False(paths.GetProperty("/dealerships").GetProperty("get").TryGetProperty("security", out _));
    }

    private static async Task<JsonDocument> ReadOpenApiDocumentAsync(HttpClient client)
    {
        var json = await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        return JsonDocument.Parse(json);
    }

    [Fact]
    public async Task Production_binds_identity_provider_options_from_configuration()
    {
        await using var factory = new ApiFactory(postgres.ConnectionString, "Production");

        var options = factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.Equal("https://idp.example.test/", options.Authority);
        Assert.Equal(DevTokenIssuer.Audience, options.Audience);
        Assert.False(options.MapInboundClaims);
        Assert.Null(options.TokenValidationParameters.IssuerSigningKey);
        Assert.Null(options.TokenValidationParameters.ValidIssuer);
    }
}