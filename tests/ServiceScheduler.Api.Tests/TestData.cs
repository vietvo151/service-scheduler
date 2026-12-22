using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Customers;

namespace ServiceScheduler.Api.Tests;

public sealed record TestDealership(
    Dealership Dealership,
    ServiceType ServiceType,
    IReadOnlyList<Technician> Technicians,
    IReadOnlyList<Bay> Bays,
    Customer Customer,
    IReadOnlyList<Vehicle> Vehicles);

public static class TestData
{
    public static string NewVin() => Guid.NewGuid().ToString("N")[..17].ToUpperInvariant();

    public static async Task<TestDealership> CreateDealershipAsync(
        SchedulerDbContext db,
        int technicians = 1,
        int bays = 1,
        int vehicles = 1,
        string timeZone = "Europe/Berlin")
    {
        var suffix = Guid.NewGuid().ToString("N");

        var dealership = new Dealership
        {
            Id = Guid.CreateVersion7(),
            Name = $"Dealership {suffix}",
            TimeZone = timeZone,
        };
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            dealership.OpeningHours.Add(new OpeningHours
            {
                DealershipId = dealership.Id,
                DayOfWeek = day,
                OpensAt = new TimeOnly(8, 0),
                ClosesAt = new TimeOnly(18, 0),
            });
        }

        var skill = new Skill { Id = Guid.CreateVersion7(), Name = $"Skill {suffix}" };
        var serviceType = new ServiceType
        {
            Id = Guid.CreateVersion7(),
            Name = $"Service {suffix}",
            DurationMinutes = 60,
            RequiredSkillId = skill.Id,
            RequiredSkill = skill,
            RequiredBayType = BayType.General,
            IsActive = true,
        };
        var technicianList = Enumerable.Range(1, technicians)
            .Select(number => new Technician
            {
                Id = Guid.CreateVersion7(),
                DealershipId = dealership.Id,
                Name = $"Technician {number} {suffix}",
                IsActive = true,
                Skills = [skill],
            })
            .ToList();
        var bayList = Enumerable.Range(1, bays)
            .Select(number => new Bay
            {
                Id = Guid.CreateVersion7(),
                DealershipId = dealership.Id,
                Name = $"Bay {number} {suffix}",
                BayType = BayType.General,
                IsActive = true,
            })
            .ToList();
        var customer = new Customer
        {
            Id = Guid.CreateVersion7(),
            Name = $"Customer {suffix}",
            Email = $"customer-{suffix}@example.test",
            Phone = $"+1555{suffix[..7]}",
        };
        var vehicleList = Enumerable.Range(1, vehicles)
            .Select(number => new Vehicle
            {
                Id = Guid.CreateVersion7(),
                CustomerId = customer.Id,
                Vin = NewVin(),
                Make = "Make",
                Model = $"Model {number}",
                Year = 2024,
            })
            .ToList();

        db.AddRange(dealership, serviceType, customer);
        db.AddRange(technicianList);
        db.AddRange(bayList);
        db.AddRange(vehicleList);
        await db.SaveChangesAsync();

        return new TestDealership(dealership, serviceType, technicianList, bayList, customer, vehicleList);
    }

    public static async Task<Appointment> AddAppointmentAsync(
        SchedulerDbContext db,
        TestDealership dealership,
        DateTimeOffset startUtc,
        int technician = 0,
        int bay = 0,
        int vehicle = 0,
        bool cancelled = false)
    {
        var appointment = new Appointment
        {
            Id = Guid.CreateVersion7(),
            CustomerId = dealership.Customer.Id,
            VehicleId = dealership.Vehicles[vehicle].Id,
            DealershipId = dealership.Dealership.Id,
            ServiceTypeId = dealership.ServiceType.Id,
            TechnicianId = dealership.Technicians[technician].Id,
            BayId = dealership.Bays[bay].Id,
            StartUtc = startUtc,
            EndUtc = startUtc.AddMinutes(dealership.ServiceType.DurationMinutes),
            CreatedBy = "test",
            IdempotencyKey = Guid.NewGuid().ToString("N"),
            RequestHash = "test",
            CreatedAtUtc = startUtc,
        };
        if (cancelled)
        {
            appointment.Cancel("test", startUtc.AddDays(-1));
        }
        db.Add(appointment);
        await db.SaveChangesAsync();
        return appointment;
    }
}