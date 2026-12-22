using System.Security.Claims;

namespace ServiceScheduler.Api.Common.Auth;

public sealed record Caller(string Subject, string Role, Guid? CustomerId, Guid? DealershipId)
{
    public bool IsCustomer => Role == Roles.Customer;
    public bool IsAdvisor => Role == Roles.ServiceAdvisor;
    public bool IsAdmin => Role == Roles.Admin;

    public static Caller Customer(Guid customerId, string? subject = null) =>
        new(subject ?? $"customer-{customerId}", Roles.Customer, customerId, null);

    public static Caller Advisor(Guid dealershipId, string? subject = null) =>
        new(subject ?? $"advisor-{dealershipId}", Roles.ServiceAdvisor, null, dealershipId);

    public static Caller Admin(string subject = "admin") => new(subject, Roles.Admin, null, null);

    public IEnumerable<Claim> ToClaims()
    {
        yield return new Claim(SchedulerClaims.Subject, Subject);
        yield return new Claim(SchedulerClaims.Role, Role);
        if (CustomerId is { } customerId)
        {
            yield return new Claim(SchedulerClaims.CustomerId, customerId.ToString());
        }

        if (DealershipId is { } dealershipId)
        {
            yield return new Claim(SchedulerClaims.DealershipId, dealershipId.ToString());
        }
    }

    public static ValueTask<Caller?> BindAsync(HttpContext context)
    {
        var user = context.User;
        var subject = user.FindFirstValue(SchedulerClaims.Subject);
        var role = user.FindFirstValue(SchedulerClaims.Role);
        if (subject is null || role is null)
        {
            return ValueTask.FromResult<Caller?>(null);
        }

        return ValueTask.FromResult<Caller?>(new Caller(subject, role, GuidClaim(user, SchedulerClaims.CustomerId), GuidClaim(user, SchedulerClaims.DealershipId)));
    }

    private static Guid? GuidClaim(ClaimsPrincipal user, string type) =>
        Guid.TryParse(user.FindFirstValue(type), out var value) ? value : null;
}