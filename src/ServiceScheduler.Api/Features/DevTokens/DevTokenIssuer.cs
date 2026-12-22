using System.Security.Claims;
using System.Text;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Seed;

namespace ServiceScheduler.Api.Features.DevTokens;

public sealed record DevToken(string AccessToken, DateTimeOffset ExpiresAtUtc);

public sealed class DevTokenIssuer(IConfiguration configuration, TimeProvider time)
{
    public const string Issuer = "service-scheduler-dev";
    public const string Audience = "service-scheduler";
    public const string SigningKeySetting = "DevTokens:SigningKey";
    private const int MinimumKeyBytes = 32;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public static IReadOnlyDictionary<string, Caller> SeededUsers { get; } = new Dictionary<string, Caller>(StringComparer.OrdinalIgnoreCase)
    {
        ["alice"] = Caller.Customer(DemoIds.Alice, "alice"),
        ["bob"] = Caller.Customer(DemoIds.Bob, "bob"),
        ["advisor-northside"] = Caller.Advisor(DemoIds.Northside, "advisor-northside"),
        ["advisor-rhein"] = Caller.Advisor(DemoIds.Rhein, "advisor-rhein"),
        ["admin"] = Caller.Admin(),
    };

    public static SymmetricSecurityKey SigningKey(IConfiguration configuration)
    {
        var key = Encoding.UTF8.GetBytes(configuration[SigningKeySetting] ?? string.Empty);
        if (key.Length < MinimumKeyBytes)
        {
            throw new InvalidOperationException($"{SigningKeySetting} must be at least {MinimumKeyBytes} bytes long.");
        }

        return new SymmetricSecurityKey(key);
    }

    public DevToken Issue(Caller caller)
    {
        var issuedAt = time.GetUtcNow();
        var expiresAt = issuedAt + Lifetime;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(caller.ToClaims()),
            Issuer = Issuer,
            Audience = Audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey(configuration), SecurityAlgorithms.HmacSha256),
        };

        return new DevToken(new JsonWebTokenHandler().CreateToken(descriptor), expiresAt);
    }
}