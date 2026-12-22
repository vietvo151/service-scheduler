using ServiceScheduler.Domain.Appointments;

namespace ServiceScheduler.Domain.Tests.Appointments;

public class BookingRequestHashTests
{
    private static readonly Guid Vehicle = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Dealership = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ServiceType = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Technician = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2027-01-12T09:00:00+01:00");

    [Fact]
    public void Hash_is_stable()
    {
        var hash = BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start, null);

        Assert.Equal("aabf4f9e7e54989231f3966adc5be7f7f0abe91261ae9a92278cb391f485f616", hash);
    }

    [Fact]
    public void Same_instant_in_other_offset_hashes_the_same()
    {
        var sameInstant = DateTimeOffset.Parse("2027-01-12T08:00:00Z");

        Assert.Equal(
            BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start, null),
            BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, sameInstant, null));
    }

    [Fact]
    public void Technician_changes_the_hash()
    {
        Assert.NotEqual(
            BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start, null),
            BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start, Technician));
    }

    [Fact]
    public void Each_id_changes_the_hash()
    {
        var baseline = BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start, Technician);

        Assert.NotEqual(baseline, BookingRequestHash.Compute(Guid.NewGuid(), Dealership, ServiceType, Start, Technician));
        Assert.NotEqual(baseline, BookingRequestHash.Compute(Vehicle, Guid.NewGuid(), ServiceType, Start, Technician));
        Assert.NotEqual(baseline, BookingRequestHash.Compute(Vehicle, Dealership, Guid.NewGuid(), Start, Technician));
        Assert.NotEqual(baseline, BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start, Guid.NewGuid()));
    }

    [Fact]
    public void Start_changes_the_hash()
    {
        Assert.NotEqual(
            BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start, null),
            BookingRequestHash.Compute(Vehicle, Dealership, ServiceType, Start.AddMinutes(30), null));
    }
}