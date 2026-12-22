using System.Text.Json.Serialization;

using Scalar.AspNetCore;

using ServiceScheduler.Api.Common.Auth;
using ServiceScheduler.Api.Common.Health;
using ServiceScheduler.Api.Common.Json;
using ServiceScheduler.Api.Common.OpenApi;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Problems;
using ServiceScheduler.Api.Common.Telemetry;
using ServiceScheduler.Api.Features.Appointments;
using ServiceScheduler.Api.Features.Availability;
using ServiceScheduler.Api.Features.Catalog;
using ServiceScheduler.Api.Features.Customers;
using ServiceScheduler.Api.Features.DevTokens;

var builder = WebApplication.CreateBuilder(args);

builder.AddSchedulerTelemetry();
builder.Services.AddOpenApi(options => options.AddBearerSecurity());
builder.Services.AddSchedulerProblemDetails();
builder.Services.AddValidation();
builder.AddSchedulerAuthentication();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.Converters.Add(new OffsetRequiredDateTimeOffsetConverter());
});
builder.Services.AddDbContext<SchedulerDbContext>(options =>
    SchedulerDbContext.Configure(options, builder.Configuration.GetConnectionString("Scheduler")));
builder.AddSchedulerHealthChecks();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SchedulerMetrics>();
builder.Services.AddScoped<BookAppointmentHandler>();

var app = builder.Build();

app.RequireIdentityProviderOutsideDevelopment();

app.UseSchedulerExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference();
}

app.MapSchedulerHealthChecks();
app.MapCatalogEndpoints();
app.MapAvailabilityEndpoints();
app.MapCustomerEndpoints();
app.MapAppointmentEndpoints();
if (app.Environment.IsDevelopment())
{
    app.MapDevTokenEndpoints();
}

await app.InitializeDatabaseAsync();

app.Run();