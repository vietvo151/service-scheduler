using System.Text.Json.Serialization;

using Scalar.AspNetCore;

using ServiceScheduler.Api.Common.Health;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Telemetry;
using ServiceScheduler.Api.Features.Catalog;

var builder = WebApplication.CreateBuilder(args);

builder.AddSchedulerTelemetry();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddDbContext<SchedulerDbContext>(options =>
    SchedulerDbContext.Configure(options, builder.Configuration.GetConnectionString("Scheduler")));
builder.AddSchedulerHealthChecks();
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();

app.UseStatusCodePages();

app.MapOpenApi();
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference();
}

app.MapSchedulerHealthChecks();
app.MapCatalogEndpoints();

await app.InitializeDatabaseAsync();

app.Run();