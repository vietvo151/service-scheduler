using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Seed;

namespace ServiceScheduler.Api.Common.Persistence;

public static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        var migrate = app.Configuration.GetValue<bool>("Database:MigrateOnStartup");
        var seed = app.Configuration.GetValue<bool>("Seed:Demo");
        if (!migrate && !seed)
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SchedulerDbContext>();
        if (migrate)
        {
            await db.Database.MigrateAsync();
        }

        if (seed)
        {
            await DemoSeed.SeedAsync(db, scope.ServiceProvider.GetRequiredService<TimeProvider>(), app.Lifetime.ApplicationStopping);
        }
    }
}