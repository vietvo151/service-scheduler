using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

using ServiceScheduler.Api.Features.Appointments;

namespace ServiceScheduler.Api.Tests.Features.Appointments;

public static class BookingClient
{
    public static Task<HttpResponseMessage> BookAsync(
        this HttpClient client,
        TestDealership dealership,
        string startTime,
        int vehicle = 0,
        string? idempotencyKey = null,
        Guid? technicianId = null,
        Guid? serviceTypeId = null,
        ActivityTraceId? traceId = null)
    {
        var body = new
        {
            vehicleId = dealership.Vehicles[vehicle].Id,
            dealershipId = dealership.Dealership.Id,
            serviceTypeId = serviceTypeId ?? dealership.ServiceType.Id,
            startTime,
            technicianId,
        };
        return client.PostBookingAsync(body, idempotencyKey ?? Guid.NewGuid().ToString(), traceId);
    }

    public static async Task<HttpResponseMessage> PostBookingAsync(this HttpClient client, object body, string? idempotencyKey, ActivityTraceId? traceId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/appointments") { Content = JsonContent.Create(body) };
        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation(IdempotencyHeaders.Key, idempotencyKey);
        }

        if (traceId is { } trace)
        {
            request.Headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static async Task<string?> ProblemCodeAsync(this HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return problem.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}