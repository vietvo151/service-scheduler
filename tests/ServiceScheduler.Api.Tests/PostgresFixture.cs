using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ServiceScheduler.Api.Tests.PostgresFixture))]

namespace ServiceScheduler.Api.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync() => await container.StartAsync();

    public async ValueTask DisposeAsync() => await container.DisposeAsync();
}