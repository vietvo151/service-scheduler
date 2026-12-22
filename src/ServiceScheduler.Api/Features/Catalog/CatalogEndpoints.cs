using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Domain.Catalog;

namespace ServiceScheduler.Api.Features.Catalog;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/dealerships", ListDealerships);
        app.MapGet("/dealerships/{id:guid}", GetDealership).ProducesProblem(StatusCodes.Status404NotFound);
        app.MapGet("/service-types", ListServiceTypes);

        return app;
    }

    private static async Task<Ok<List<DealershipResponse>>> ListDealerships(SchedulerDbContext db, CancellationToken cancellationToken)
    {
        var dealerships = await db.Dealerships
            .AsNoTracking()
            .Include(dealership => dealership.OpeningHours)
            .OrderBy(dealership => dealership.Name)
            .ThenBy(dealership => dealership.Id)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(dealerships.Select(ToResponse).ToList());
    }

    private static async Task<Results<Ok<DealershipResponse>, ProblemHttpResult>> GetDealership(
        Guid id, SchedulerDbContext db, CancellationToken cancellationToken)
    {
        var dealership = await db.Dealerships
            .AsNoTracking()
            .Include(candidate => candidate.OpeningHours)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        return dealership is null ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound) : TypedResults.Ok(ToResponse(dealership));
    }

    private static async Task<Ok<List<ServiceTypeResponse>>> ListServiceTypes(SchedulerDbContext db, CancellationToken cancellationToken)
    {
        var serviceTypes = await db.ServiceTypes
            .AsNoTracking()
            .Where(serviceType => serviceType.IsActive)
            .OrderBy(serviceType => serviceType.Name)
            .ThenBy(serviceType => serviceType.Id)
            .Select(serviceType => new ServiceTypeResponse(
                serviceType.Id,
                serviceType.Name,
                serviceType.DurationMinutes,
                serviceType.RequiredSkill.Name,
                serviceType.RequiredBayType))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(serviceTypes);
    }

    private static DealershipResponse ToResponse(Dealership dealership) =>
        new(
            dealership.Id,
            dealership.Name,
            dealership.TimeZone,
            dealership.OpeningHours
                .OrderBy(hours => hours.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)hours.DayOfWeek)
                .Select(hours => new OpeningHoursResponse(hours.DayOfWeek, hours.OpensAt, hours.ClosesAt))
                .ToList());
}