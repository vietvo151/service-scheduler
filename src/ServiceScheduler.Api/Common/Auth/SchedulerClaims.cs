namespace ServiceScheduler.Api.Common.Auth;

public static class SchedulerClaims
{
    public const string Subject = "sub";
    public const string Role = "role";
    public const string CustomerId = "customer_id";
    public const string DealershipId = "dealership_id";
}

public static class Roles
{
    public const string Customer = "Customer";
    public const string ServiceAdvisor = "ServiceAdvisor";
    public const string Admin = "Admin";
}