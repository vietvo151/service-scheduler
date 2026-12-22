using System.Net.Http.Headers;

using Microsoft.Extensions.DependencyInjection;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Features.DevTokens;

namespace ServiceScheduler.Api.Tests;

public static class ApiFactoryExtensions
{
    public static HttpClient CreateClient(this ApiFactory factory, Caller caller)
    {
        var token = factory.Services.GetRequiredService<DevTokenIssuer>().Issue(caller);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return client;
    }
}