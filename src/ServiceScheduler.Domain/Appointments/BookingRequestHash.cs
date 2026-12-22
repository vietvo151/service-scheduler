using System.Security.Cryptography;
using System.Text;

namespace ServiceScheduler.Domain.Appointments;

public static class BookingRequestHash
{
    public static string Compute(Guid vehicleId, Guid dealershipId, Guid serviceTypeId, DateTimeOffset start, Guid? technicianId)
    {
        var canonical = $"{vehicleId:D}|{dealershipId:D}|{serviceTypeId:D}|{start.UtcDateTime:O}|{technicianId:D}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}