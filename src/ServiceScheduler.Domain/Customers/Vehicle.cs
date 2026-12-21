namespace ServiceScheduler.Domain.Customers;

public sealed class Vehicle
{
    public required Guid Id { get; init; }
    public required Guid CustomerId { get; init; }
    public required string Vin { get; init; }
    public required string Make { get; init; }
    public required string Model { get; init; }
    public required int Year { get; init; }
}