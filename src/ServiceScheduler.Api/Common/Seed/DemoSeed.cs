using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Domain.Appointments;
using ServiceScheduler.Domain.Catalog;
using ServiceScheduler.Domain.Customers;

namespace ServiceScheduler.Api.Common.Seed;

public static class DemoSeed
{
    private const string NorthsideTimeZoneId = "America/Chicago";
    private const string RheinTimeZoneId = "Europe/Berlin";

    public static async Task SeedAsync(SchedulerDbContext db, TimeProvider time, CancellationToken ct)
    {
        if (await db.Dealerships.AnyAsync(ct))
        {
            return;
        }

        var skills = new Dictionary<Guid, Skill>
        {
            [DemoIds.GeneralMaintenanceSkill] = new() { Id = DemoIds.GeneralMaintenanceSkill, Name = "General maintenance" },
            [DemoIds.BrakesSkill] = new() { Id = DemoIds.BrakesSkill, Name = "Brakes" },
            [DemoIds.AlignmentSkill] = new() { Id = DemoIds.AlignmentSkill, Name = "Alignment" },
            [DemoIds.EvHighVoltageSkill] = new() { Id = DemoIds.EvHighVoltageSkill, Name = "EV high voltage" },
            [DemoIds.DiagnosticsSkill] = new() { Id = DemoIds.DiagnosticsSkill, Name = "Diagnostics" },
        };

        var northsideEvTechnician = Technician(DemoIds.NorthsideEvTechnician, DemoIds.Northside, "Noah Ellis", skills, DemoIds.EvHighVoltageSkill);
        var serviceTypes = new[]
        {
            ServiceType(DemoIds.OilAndFilter, "Oil & filter", 45, skills[DemoIds.GeneralMaintenanceSkill], BayType.General),
            ServiceType(DemoIds.BrakePads, "Brake pads", 90, skills[DemoIds.BrakesSkill], BayType.General),
            ServiceType(DemoIds.WheelAlignment, "Wheel alignment", 60, skills[DemoIds.AlignmentSkill], BayType.Alignment),
            ServiceType(DemoIds.EvBatteryCheck, "EV battery check", 120, skills[DemoIds.EvHighVoltageSkill], BayType.EV),
            ServiceType(DemoIds.Diagnostics, "Diagnostics", 60, skills[DemoIds.DiagnosticsSkill], BayType.General),
        };
        var evBatteryCheck = serviceTypes.Single(serviceType => serviceType.Id == DemoIds.EvBatteryCheck);

        var alice = Customer(DemoIds.Alice, "Alice Johnson", "alice@example.com", "+13125550101");
        var bob = Customer(DemoIds.Bob, "Bob Miller", "bob@example.com", "+13125550102");
        var aliceEv = Vehicle(DemoIds.AliceEv, alice, "5YJ3E1EA2KF317000", "Tesla", "Model 3", 2023);

        db.AddRange(skills.Values);
        db.AddRange(serviceTypes);
        db.AddRange(
            Dealership(DemoIds.Northside, "Northside Motors", NorthsideTimeZoneId),
            Dealership(DemoIds.Rhein, "Rhein Autohaus", RheinTimeZoneId));
        db.AddRange(
            Bay(DemoIds.NorthsideGeneralBay1, DemoIds.Northside, "General bay 1", BayType.General),
            Bay(DemoIds.NorthsideGeneralBay2, DemoIds.Northside, "General bay 2", BayType.General),
            Bay(DemoIds.NorthsideGeneralBay3, DemoIds.Northside, "General bay 3", BayType.General),
            Bay(DemoIds.NorthsideAlignmentBay, DemoIds.Northside, "Alignment bay", BayType.Alignment),
            Bay(DemoIds.NorthsideEvBay, DemoIds.Northside, "EV bay", BayType.EV),
            Bay(DemoIds.RheinGeneralBay1, DemoIds.Rhein, "General bay 1", BayType.General),
            Bay(DemoIds.RheinGeneralBay2, DemoIds.Rhein, "General bay 2", BayType.General),
            Bay(DemoIds.RheinAlignmentBay, DemoIds.Rhein, "Alignment bay", BayType.Alignment));
        db.AddRange(
            Technician(DemoIds.NorthsideTechnician1, DemoIds.Northside, "Maria Lopez", skills, DemoIds.GeneralMaintenanceSkill, DemoIds.BrakesSkill, DemoIds.DiagnosticsSkill),
            Technician(DemoIds.NorthsideTechnician2, DemoIds.Northside, "James Carter", skills, DemoIds.GeneralMaintenanceSkill, DemoIds.BrakesSkill, DemoIds.AlignmentSkill),
            Technician(DemoIds.NorthsideTechnician3, DemoIds.Northside, "Priya Nair", skills, DemoIds.GeneralMaintenanceSkill, DemoIds.AlignmentSkill, DemoIds.DiagnosticsSkill),
            northsideEvTechnician,
            Technician(DemoIds.RheinTechnician1, DemoIds.Rhein, "Lukas Bauer", skills, DemoIds.GeneralMaintenanceSkill, DemoIds.BrakesSkill, DemoIds.DiagnosticsSkill),
            Technician(DemoIds.RheinTechnician2, DemoIds.Rhein, "Anna Keller", skills, DemoIds.GeneralMaintenanceSkill, DemoIds.AlignmentSkill),
            Technician(DemoIds.RheinEvTechnician, DemoIds.Rhein, "Jonas Weber", skills, DemoIds.GeneralMaintenanceSkill, DemoIds.EvHighVoltageSkill));
        db.AddRange(alice, bob);
        db.AddRange(
            Vehicle(DemoIds.AliceCar, alice, "JTDKN3DU6A0123456", "Toyota", "Prius", 2019),
            aliceEv,
            Vehicle(DemoIds.BobCar, bob, "1FTFW1E55NFA12345", "Ford", "F-150", 2022));
        db.Add(EvCheckOnNextBusinessDay(time, evBatteryCheck, aliceEv, northsideEvTechnician));

        await db.SaveChangesAsync(ct);
    }

    private static Appointment EvCheckOnNextBusinessDay(TimeProvider time, ServiceType evBatteryCheck, Vehicle vehicle, Technician technician)
    {
        var now = time.GetUtcNow();
        var northsideZone = TimeZoneInfo.FindSystemTimeZoneById(NorthsideTimeZoneId);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, northsideZone).DateTime).AddDays(1);
        while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            date = date.AddDays(1);
        }

        var localStart = date.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Unspecified);
        var startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart, northsideZone), TimeSpan.Zero);
        return new Appointment
        {
            Id = DemoIds.SeededEvCheck,
            CustomerId = vehicle.CustomerId,
            VehicleId = vehicle.Id,
            DealershipId = DemoIds.Northside,
            ServiceTypeId = evBatteryCheck.Id,
            TechnicianId = technician.Id,
            BayId = DemoIds.NorthsideEvBay,
            StartUtc = startUtc,
            EndUtc = startUtc.AddMinutes(evBatteryCheck.DurationMinutes),
            Status = AppointmentStatus.Confirmed,
            CreatedBy = "seed",
            IdempotencyKey = "seed-ev-check",
            RequestHash = "seed",
            CreatedAtUtc = now,
        };
    }

    private static Dealership Dealership(Guid id, string name, string timeZone)
    {
        var dealership = new Dealership { Id = id, Name = name, TimeZone = timeZone };
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            dealership.OpeningHours.Add(OpeningHours(id, day, new TimeOnly(8, 0), new TimeOnly(18, 0)));
        }

        dealership.OpeningHours.Add(OpeningHours(id, DayOfWeek.Saturday, new TimeOnly(9, 0), new TimeOnly(13, 0)));
        return dealership;
    }

    private static OpeningHours OpeningHours(Guid dealershipId, DayOfWeek day, TimeOnly opensAt, TimeOnly closesAt) =>
        new() { DealershipId = dealershipId, DayOfWeek = day, OpensAt = opensAt, ClosesAt = closesAt };

    private static Bay Bay(Guid id, Guid dealershipId, string name, BayType bayType) =>
        new() { Id = id, DealershipId = dealershipId, Name = name, BayType = bayType, IsActive = true };

    private static Technician Technician(Guid id, Guid dealershipId, string name, Dictionary<Guid, Skill> skills, params Guid[] skillIds) =>
        new() { Id = id, DealershipId = dealershipId, Name = name, IsActive = true, Skills = [.. skillIds.Select(skillId => skills[skillId])] };

    private static ServiceType ServiceType(Guid id, string name, int durationMinutes, Skill requiredSkill, BayType requiredBayType) =>
        new()
        {
            Id = id,
            Name = name,
            DurationMinutes = durationMinutes,
            RequiredSkillId = requiredSkill.Id,
            RequiredSkill = requiredSkill,
            RequiredBayType = requiredBayType,
            IsActive = true,
        };

    private static Customer Customer(Guid id, string name, string email, string phone) =>
        new() { Id = id, Name = name, Email = email, Phone = phone };

    private static Vehicle Vehicle(Guid id, Customer customer, string vin, string make, string model, int year) =>
        new() { Id = id, CustomerId = customer.Id, Vin = vin, Make = make, Model = model, Year = year };
}