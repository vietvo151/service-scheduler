using ServiceScheduler.Domain.Scheduling;

namespace ServiceScheduler.Domain.Tests.Scheduling;

public class TimeRangeTests
{
    private static readonly DateTimeOffset Nine = new(2027, 1, 12, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Adjacent_ranges_do_not_overlap()
    {
        var first = Range(0, 60);
        var second = Range(60, 120);

        Assert.False(first.Overlaps(second));
        Assert.False(second.Overlaps(first));
    }

    [Theory]
    [InlineData(0, 120, 30, 90)]
    [InlineData(0, 60, 30, 90)]
    [InlineData(30, 90, 0, 60)]
    public void Nested_and_partially_overlapping_ranges_overlap(int startA, int endA, int startB, int endB)
    {
        var a = Range(startA, endA);
        var b = Range(startB, endB);

        Assert.True(a.Overlaps(b));
        Assert.True(b.Overlaps(a));
    }

    private static TimeRange Range(int startMinutes, int endMinutes) =>
        new(Nine.AddMinutes(startMinutes), Nine.AddMinutes(endMinutes));
}