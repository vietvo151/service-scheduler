using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

using ServiceScheduler.Api.Common.Persistence;

namespace ServiceScheduler.Api.Common.Health;

public static class HealthEndpoints
{
    public const string PathPrefix = "/health";
    private const string LiveTag = "live";

    public static IHostApplicationBuilder AddSchedulerHealthChecks(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LiveTag])
            .AddDbContextCheck<SchedulerDbContext>();

        return builder;
    }

    public static WebApplication MapSchedulerHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks($"{PathPrefix}/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains(LiveTag) });
        app.MapHealthChecks($"{PathPrefix}/ready");

        return app;
    }
}