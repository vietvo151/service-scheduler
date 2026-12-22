namespace ServiceScheduler.Api.Tests;

public static class ParallelRequests
{
    public static async Task<HttpResponseMessage[]> SendTogetherAsync(int count, Func<int, Task<HttpResponseMessage>> send)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var started = new CountdownEvent(count);
        var requests = Enumerable.Range(0, count)
            .Select(index => Task.Run(async () =>
            {
                started.Signal();
                await gate.Task;
                return await send(index);
            }))
            .ToArray();

        started.Wait();
        gate.SetResult();
        return await Task.WhenAll(requests);
    }
}