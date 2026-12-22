using Microsoft.Extensions.Time.Testing;

namespace ServiceScheduler.Api.Tests;

public static class TestClock
{
    public static readonly DateTimeOffset Now = new(2027, 1, 11, 12, 0, 0, TimeSpan.Zero);

    public static FakeTimeProvider Create() => new(Now);
}