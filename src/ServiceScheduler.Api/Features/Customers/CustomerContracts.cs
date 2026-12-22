using System.ComponentModel.DataAnnotations;

namespace ServiceScheduler.Api.Features.Customers;

public sealed record CustomerResponse(Guid Id, string Name, string Email, string Phone);

public sealed record CreateCustomerRequest(
    [property: Required, StringLength(200, MinimumLength = 1)] string Name,
    [property: Required, EmailAddress, StringLength(254)] string Email,
    [property: Required, Phone, StringLength(32, MinimumLength = 1)] string Phone);