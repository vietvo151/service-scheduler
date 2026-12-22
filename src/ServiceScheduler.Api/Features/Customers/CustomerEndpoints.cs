using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;

namespace ServiceScheduler.Api.Features.Customers;

public static class CustomerEndpoints
{
    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/customers/me", GetMe)
            .RequireAuthorization(Policies.Customer)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    private static async Task<Results<Ok<CustomerResponse>, ProblemHttpResult>> GetMe(
        Caller caller, SchedulerDbContext db, CancellationToken cancellationToken)
    {
        var customer = await db.Customers
            .AsNoTracking()
            .Where(candidate => candidate.Id == caller.CustomerId)
            .Select(candidate => new CustomerResponse(candidate.Id, candidate.Name, candidate.Email, candidate.Phone))
            .SingleOrDefaultAsync(cancellationToken);

        return customer is null ? Problems.NotFound() : TypedResults.Ok(customer);
    }
}