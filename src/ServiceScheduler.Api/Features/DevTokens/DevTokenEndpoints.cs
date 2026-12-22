using Microsoft.AspNetCore.Http.HttpResults;

using ServiceScheduler.Api.Common.Problems;

namespace ServiceScheduler.Api.Features.DevTokens;

public static class DevTokenEndpoints
{
    public static IEndpointRouteBuilder MapDevTokenEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/dev/tokens/{seededUser}", IssueToken).ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    private static Results<Ok<DevToken>, ProblemHttpResult> IssueToken(string seededUser, DevTokenIssuer issuer) =>
        DevTokenIssuer.SeededUsers.TryGetValue(seededUser, out var caller)
            ? TypedResults.Ok(issuer.Issue(caller))
            : Problems.NotFound();
}