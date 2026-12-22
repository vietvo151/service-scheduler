using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

using ServiceScheduler.Api.Features.DevTokens;

namespace ServiceScheduler.Api.Common.Auth;

public static class AuthenticationSetup
{
    public const string AuthoritySetting = "Authentication:Authority";
    public const string AudienceSetting = "Authentication:Audience";

    public static WebApplicationBuilder AddSchedulerAuthentication(this WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters.NameClaimType = SchedulerClaims.Subject;
            options.TokenValidationParameters.RoleClaimType = SchedulerClaims.Role;
        });
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Customer, policy => policy.RequireRole(Roles.Customer).RequireClaim(SchedulerClaims.CustomerId))
            .AddPolicy(Policies.Advisor, policy => policy.RequireRole(Roles.ServiceAdvisor).RequireClaim(SchedulerClaims.DealershipId))
            .AddPolicy(Policies.CustomerOrAdvisor, policy => policy.RequireAssertion(context => IsCustomer(context) || IsAdvisor(context)))
            .AddPolicy(Policies.AnyRole, policy => policy.RequireAssertion(context => IsCustomer(context) || IsAdvisor(context) || context.User.IsInRole(Roles.Admin)));

        if (builder.Environment.IsDevelopment())
        {
            AddDevelopmentTokenValidation(builder);
        }
        else
        {
            AddIdentityProviderTokenValidation(builder);
        }

        return builder;
    }

    public static WebApplication RequireIdentityProviderOutsideDevelopment(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(app.Configuration[AuthoritySetting]))
        {
            throw new InvalidOperationException($"{AuthoritySetting} must be set to the identity provider's URL outside Development.");
        }

        return app;
    }

    private static void AddIdentityProviderTokenValidation(WebApplicationBuilder builder)
    {
        var authority = builder.Configuration[AuthoritySetting];
        var audience = builder.Configuration[AudienceSetting] ?? DevTokenIssuer.Audience;
        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure(options =>
            {
                options.Authority = authority;
                options.Audience = audience;
            });
    }

    private static void AddDevelopmentTokenValidation(WebApplicationBuilder builder)
    {
        var signingKey = DevTokenIssuer.SigningKey(builder.Configuration);
        builder.Services.AddSingleton<DevTokenIssuer>();
        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<TimeProvider>((options, time) =>
            {
                var parameters = options.TokenValidationParameters;
                parameters.IssuerSigningKey = signingKey;
                parameters.ValidAlgorithms = [SecurityAlgorithms.HmacSha256];
                parameters.ValidIssuer = DevTokenIssuer.Issuer;
                parameters.ValidAudience = DevTokenIssuer.Audience;
                parameters.LifetimeValidator = (notBefore, expires, _, validation) => IsWithinLifetime(time.GetUtcNow(), notBefore, expires, validation.ClockSkew);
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