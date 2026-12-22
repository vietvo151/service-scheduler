using System.ComponentModel.DataAnnotations;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Domain.Customers;

namespace ServiceScheduler.Api.Features.Customers;

public static class CustomerEndpoints
{
    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/customers/me", GetMe)
            .RequireAuthorization(Policies.Customer)
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapGet("/customers", Search)
            .RequireAuthorization(Policies.Advisor);
        app.MapPost("/customers", Create)
            .RequireAuthorization(Policies.Advisor);
        return app;
    }

    private static string NormaliseEmail(string email) => email.Trim().ToLowerInvariant();

    private static async Task<Ok<IReadOnlyList<CustomerResponse>>> Search(
        [Required] string email, SchedulerDbContext db, CancellationToken cancellationToken)
    {
        var normalisedEmail = NormaliseEmail(email);
        var customers = await db.Customers
            .AsNoTracking()
            .Where(candidate => candidate.Email == normalisedEmail)
            .OrderBy(candidate => candidate.Id)
            .Select(candidate => new CustomerResponse(candidate.Id, candidate.Name, candidate.Email, candidate.Phone))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyList<CustomerResponse>>(customers);
    }

    private static async Task<Created<CustomerResponse>> Create(
        CreateCustomerRequest request, SchedulerDbContext db, CancellationToken cancellationToken)
    {
        var customer = new Customer
        {
            Id = Guid.CreateVersion7(),
            Name = request.Name.Trim(),
            Email = NormaliseEmail(request.Email),
            Phone = request.Phone.Trim(),
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Created((string?)null, new CustomerResponse(customer.Id, customer.Name, customer.Email, customer.Phone));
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