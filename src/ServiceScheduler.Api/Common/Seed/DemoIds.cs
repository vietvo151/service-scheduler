namespace ServiceScheduler.Api.Common.Seed;

public static class DemoIds
{
    public static readonly Guid Northside = Id(1, 1);
    public static readonly Guid Rhein = Id(1, 2);

    public static readonly Guid NorthsideGeneralBay1 = Id(2, 1);
    public static readonly Guid NorthsideGeneralBay2 = Id(2, 2);
    public static readonly Guid NorthsideGeneralBay3 = Id(2, 3);
    public static readonly Guid NorthsideAlignmentBay = Id(2, 4);
    public static readonly Guid NorthsideEvBay = Id(2, 5);
    public static readonly Guid RheinGeneralBay1 = Id(2, 6);
    public static readonly Guid RheinGeneralBay2 = Id(2, 7);
    public static readonly Guid RheinAlignmentBay = Id(2, 8);

    public static readonly Guid GeneralMaintenanceSkill = Id(3, 1);
    public static readonly Guid BrakesSkill = Id(3, 2);
    public static readonly Guid AlignmentSkill = Id(3, 3);
    public static readonly Guid EvHighVoltageSkill = Id(3, 4);
    public static readonly Guid DiagnosticsSkill = Id(3, 5);

    public static readonly Guid NorthsideTechnician1 = Id(4, 1);
    public static readonly Guid NorthsideTechnician2 = Id(4, 2);
    public static readonly Guid NorthsideTechnician3 = Id(4, 3);
    public static readonly Guid NorthsideEvTechnician = Id(4, 4);
    public static readonly Guid RheinTechnician1 = Id(4, 5);
    public static readonly Guid RheinTechnician2 = Id(4, 6);
    public static readonly Guid RheinEvTechnician = Id(4, 7);

    public static readonly Guid OilAndFilter = Id(5, 1);
    public static readonly Guid BrakePads = Id(5, 2);
    public static readonly Guid WheelAlignment = Id(5, 3);
    public static readonly Guid EvBatteryCheck = Id(5, 4);
    public static readonly Guid Diagnostics = Id(5, 5);

    public static readonly Guid Alice = Id(6, 1);
    public static readonly Guid Bob = Id(6, 2);

    public static readonly Guid AliceCar = Id(7, 1);
    public static readonly Guid AliceEv = Id(7, 2);
    public static readonly Guid BobCar = Id(7, 3);

    public static readonly Guid SeededEvCheck = Id(8, 1);

    private static Guid Id(int group, int number) => Guid.Parse($"00000000-0000-7000-8000-00000000{group:D2}{number:D2}");
}