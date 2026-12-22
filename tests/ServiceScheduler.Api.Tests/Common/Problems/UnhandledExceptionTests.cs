using System.Net;
using System.Text.Json;

namespace ServiceScheduler.Api.Tests.Common.Problems;

public sealed class UnhandledExceptionTests
{
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=scheduler;Username=scheduler;Password=scheduler;Timeout=2";

    [Theory]
    [InlineData("Development", "application/json")]
    [InlineData("Development", "text/html")]
    [InlineData("Production", "application/json")]
    [InlineData("Production", "text/html")]
    public async Task Unhandled_exception_returns_500_problem_details_with_trace_id_and_no_exception_details(string environment, string accept)
    {
        await using var factory = new ApiFactory(UnreachableDatabase, environment);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/dealerships");
        request.Headers.Add("Accept", accept);

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var problem = JsonDocument.Parse(body).RootElement;
        Assert.Equal(500, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
        Assert.False(problem.TryGetProperty("exception", out _));
        Assert.False(problem.TryGetProperty("detail", out _));
        Assert.DoesNotContain("Npgsql", body);
    }
}