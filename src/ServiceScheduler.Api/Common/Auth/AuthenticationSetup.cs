using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

using ServiceScheduler.Api.Features.DevTokens;

namespace ServiceScheduler.Api.Common.Auth;

public static class AuthenticationSetup
{
    public static WebApplicationBuilder AddSchedulerAuthentication(this WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Customer, policy => policy.RequireRole(Roles.Customer).RequireClaim(SchedulerClaims.CustomerId))
            .AddPolicy(Policies.Advisor, policy => policy.RequireRole(Roles.ServiceAdvisor).RequireClaim(SchedulerClaims.DealershipId))
            .AddPolicy(Policies.CustomerOrAdvisor, policy => policy.RequireAssertion(context => IsCustomer(context) || IsAdvisor(context)))
            .AddPolicy(Policies.AnyRole, policy => policy.RequireAssertion(context => IsCustomer(context) || IsAdvisor(context) || context.User.IsInRole(Roles.Admin)));

        if (builder.Environment.IsDevelopment())
        {
            AddDevelopmentTokenValidation(builder);
        }

        return builder;
    }

    private static void AddDevelopmentTokenValidation(WebApplicationBuilder builder)
    {
        var signingKey = DevTokenIssuer.SigningKey(builder.Configuration);
        builder.Services.AddSingleton<DevTokenIssuer>();
        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<TimeProvider>((options, time) =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    IssuerSigningKey = signingKey,
                    ValidIssuer = DevTokenIssuer.Issuer,
                    ValidAudience = DevTokenIssuer.Audience,
                    NameClaimType = SchedulerClaims.Subject,
                    RoleClaimType = SchedulerClaims.Role,
                    LifetimeValidator = (notBefore, expires, _, parameters) => IsWithinLifetime(time.GetUtcNow(), notBefore, expires, parameters.ClockSkew),
                };
            });
    }

    private static bool IsWithinLifetime(DateTimeOffset now, DateTime? notBefore, DateTime? expires, TimeSpan clockSkew) =>
        expires is not null
        && now <= new DateTimeOffset(expires.Value, TimeSpan.Zero) + clockSkew
        && (notBefore is null || now >= new DateTimeOffset(notBefore.Value, TimeSpan.Zero) - clockSkew);

    private static bool IsCustomer(AuthorizationHandlerContext context) =>
        context.User.IsInRole(Roles.Customer) && context.User.HasClaim(claim => claim.Type == SchedulerClaims.CustomerId);

    private static bool IsAdvisor(AuthorizationHandlerContext context) =>
        context.User.IsInRole(Roles.ServiceAdvisor) && context.User.HasClaim(claim => claim.Type == SchedulerClaims.DealershipId);
}