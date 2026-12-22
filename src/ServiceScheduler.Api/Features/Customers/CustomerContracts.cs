using System.ComponentModel.DataAnnotations;

namespace ServiceScheduler.Api.Features.Customers;

public sealed record CustomerResponse(Guid Id, string Name, string Email, string Phone);

public sealed record CreateCustomerRequest(
    [property: Required, StringLength(200, MinimumLength = 1)] string Name,
    [property: Required, EmailAddress, StringLength(254)] string Email,
    [property: Required, Phone, StringLength(32, MinimumLength = 1)] string Phone);

public sealed record VehicleResponse(Guid Id, Guid CustomerId, string Vin, string Make, string Model, int Year);

public sealed record CreateVehicleRequest(
    [property: Required, RegularExpression("^[A-HJ-NPR-Za-hj-npr-z0-9]{17}$")] string Vin,
    [property: Required, StringLength(50, MinimumLength = 1)] string Make,
    [property: Required, StringLength(50, MinimumLength = 1)] string Model,
    [property: Range(1900, 2100)] int Year);