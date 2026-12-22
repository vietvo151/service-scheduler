using Microsoft.AspNetCore.Mvc;

using ServiceScheduler.Api.Common.Auth;

namespace ServiceScheduler.Api.Features.Appointments;

public static class AppointmentEndpoints
{
    public static IEndpointRouteBuilder MapAppointmentEndpoints(this IEndpointRouteBuilder app)
    {
        var appointments = app.MapGroup("/appointments");
        appointments.MapPost("", Book)
            .RequireAuthorization(Policies.CustomerOrAdvisor)
            .Produces<AppointmentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return app;
    }

    private static Task<IResult> Book(
        [FromHeader(Name = IdempotencyHeaders.Key)] string? idempotencyKey,
        BookAppointmentRequest request,
        Caller caller,
        BookAppointmentHandler handler,
        CancellationToken cancellationToken) =>
        handler.HandleAsync(caller, idempotencyKey, request, cancellationToken);
}