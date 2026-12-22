using System.ComponentModel.DataAnnotations;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using Npgsql;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Persistence.Configurations;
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
            .RequireAuthorization(Policies.Advisor)
            .ProducesValidationProblem();
        app.MapPost("/customers", Create)
            .RequireAuthorization(Policies.Advisor)
            .ProducesValidationProblem();
        app.MapGet("/customers/{id:guid}/vehicles", ListVehicles)
            .RequireAuthorization(Policies.CustomerOrAdvisor)
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/customers/{id:guid}/vehicles", AddVehicle)
            .RequireAuthorization(Policies.CustomerOrAdvisor)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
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

    private static async Task<bool> IsInScopeAsync(Caller caller, Guid customerId, SchedulerDbContext db, CancellationToken cancellationToken) =>
        (!caller.IsCustomer || caller.CustomerId == customerId)
        && await db.Customers.AnyAsync(candidate => candidate.Id == customerId, cancellationToken);

    private static async Task<Results<Ok<IReadOnlyList<VehicleResponse>>, ProblemHttpResult>> ListVehicles(
        Guid id, Caller caller, SchedulerDbContext db, CancellationToken cancellationToken)
    {
        if (!await IsInScopeAsync(caller, id, db, cancellationToken))
        {
            return Problems.NotFound();
        }

        var vehicles = await db.Vehicles
            .AsNoTracking()
            .Where(candidate => candidate.CustomerId == id)
            .OrderBy(candidate => candidate.Id)
            .Select(candidate => new VehicleResponse(candidate.Id, candidate.CustomerId, candidate.Vin, candidate.Make, candidate.Model, candidate.Year))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyList<VehicleResponse>>(vehicles);
    }

    private static async Task<Results<Created<VehicleResponse>, ProblemHttpResult>> AddVehicle(
        Guid id, CreateVehicleRequest request, Caller caller, SchedulerDbContext db, CancellationToken cancellationToken)
    {
        if (!await IsInScopeAsync(caller, id, db, cancellationToken))
        {
            return Problems.NotFound();
        }

        var vehicle = new Vehicle
        {
            Id = Guid.CreateVersion7(),
            CustomerId = id,
            Vin = request.Vin.ToUpperInvariant(),
            Make = request.Make.Trim(),
            Model = request.Model.Trim(),
            Year = request.Year,
        };
        db.Vehicles.Add(vehicle);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.AsPostgresException() is
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: VehicleConfiguration.VinIndex })
        {
            return Problems.WithCode(StatusCodes.Status409Conflict, ProblemCodes.VehicleAlreadyRegistered);
        }

        return TypedResults.Created((string?)null, new VehicleResponse(vehicle.Id, vehicle.CustomerId, vehicle.Vin, vehicle.Make, vehicle.Model, vehicle.Year));
    }
}