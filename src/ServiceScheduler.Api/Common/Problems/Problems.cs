using System.Diagnostics;

using Microsoft.AspNetCore.Http.HttpResults;

namespace ServiceScheduler.Api.Common.Problems;

public static class Problems
{
    public static ProblemHttpResult WithCode(int statusCode, string code, string? detail = null) =>
        TypedResults.Problem(
            statusCode: statusCode,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    public static ProblemHttpResult NotFound() => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound);

    public static IServiceCollection AddSchedulerProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var problem = context.ProblemDetails;
            if (problem.Status == StatusCodes.Status400BadRequest && !problem.Extensions.ContainsKey("code"))
            {
                problem.Extensions["code"] = ProblemCodes.ValidationFailed;
            }
        });
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        return services;
    }

    public static WebApplication UseSchedulerExceptionHandler(this WebApplication app)
    {
        app.UseExceptionHandler(handler => handler.Run(context =>
            TypedResults.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                extensions: new Dictionary<string, object?> { ["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier })
            .ExecuteAsync(context)));
        return app;
    }
}