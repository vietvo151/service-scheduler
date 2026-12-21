using Microsoft.EntityFrameworkCore;

using Npgsql;

using ServiceScheduler.Api.Common.Persistence;

using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ServiceScheduler.Api.Tests.PostgresFixture))]

namespace ServiceScheduler.Api.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await container.DisposeAsync();

    public SchedulerDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SchedulerDbContext>();
        SchedulerDbContext.Configure(options, ConnectionString);
        return new SchedulerDbContext(options.Options);
    }

    public async Task<string> CreateDatabaseAsync()
    {
        var databaseName = $"t_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
        await command.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(ConnectionString) { Database = databaseName }.ConnectionString;
    }
}