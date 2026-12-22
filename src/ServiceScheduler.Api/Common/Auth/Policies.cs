namespace ServiceScheduler.Api.Common.Auth;

public static class Policies
{
    public const string Customer = "Customer";
    public const string Advisor = "Advisor";
    public const string CustomerOrAdvisor = "CustomerOrAdvisor";
    public const string AnyRole = "AnyRole";
}