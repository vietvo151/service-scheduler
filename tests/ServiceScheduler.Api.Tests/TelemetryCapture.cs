using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

using ServiceScheduler.Api.Common.Telemetry;

namespace ServiceScheduler.Api.Tests;

public sealed class SpanCapture : IDisposable
{
    private readonly TaskCompletionSource<Activity> stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ActivityListener listener;

    public SpanCapture(ActivityTraceId traceId, string spanName)
    {
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is SchedulerTelemetry.Name or "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId && activity.OperationName == spanName)
                {
                    stopped.TrySetResult(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
    }

    public Task<Activity> StoppedAsync() => stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

    public void Dispose() => listener.Dispose();
}

public sealed class MetricCapture : IDisposable
{
    private readonly ConcurrentQueue<(string Instrument, long Value, string? Reason)> measurements = new();
    private readonly MeterListener listener = new();

    public MetricCapture(IMeterFactory scope)
    {
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Scope == scope && instrument.Meter.Name == SchedulerTelemetry.Name)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            string? reason = null;
            foreach (var tag in tags)
            {
                if (tag.Key == "reason")
                {
                    reason = tag.Value?.ToString();
                }
            }

            measurements.Enqueue((instrument.Name, value, reason));
        });
        listener.Start();
    }

    public long Total(string instrument, string? reason = null) => measurements
        .Where(measurement => measurement.Instrument == instrument && (reason is null || measurement.Reason == reason))
        .Sum(measurement => measurement.Value);

    public void Dispose() => listener.Dispose();
}