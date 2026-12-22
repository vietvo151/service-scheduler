using System.Diagnostics;

namespace ServiceScheduler.Api.Common.Telemetry;

public static class SchedulerTelemetry
{
    public const string Name = "ServiceScheduler";

    public static readonly ActivitySource ActivitySource = new(Name);
}