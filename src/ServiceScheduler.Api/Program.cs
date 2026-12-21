using Microsoft.EntityFrameworkCore;

using Scalar.AspNetCore;

using ServiceScheduler.Api.Common.Health;
using ServiceScheduler.Api.Common.Persistence;
using ServiceScheduler.Api.Common.Telemetry;

var builder = WebApplication.CreateBuilder(args);

builder.AddSchedulerTelemetry();
builder.Services.AddOpenApi();
builder.Services.AddDbContext<SchedulerDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Scheduler")));
builder.AddSchedulerHealthChecks();

var app = builder.Build();

app.MapOpenApi();
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference();
}

app.MapSchedulerHealthChecks();

app.Run();