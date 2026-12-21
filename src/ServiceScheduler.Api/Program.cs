using Microsoft.EntityFrameworkCore;

using ServiceScheduler.Api.Common.Health;
using ServiceScheduler.Api.Common.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddDbContext<SchedulerDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Scheduler")));
builder.AddSchedulerHealthChecks();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapSchedulerHealthChecks();

app.Run();