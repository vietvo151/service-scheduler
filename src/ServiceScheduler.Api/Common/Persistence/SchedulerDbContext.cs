using Microsoft.EntityFrameworkCore;

namespace ServiceScheduler.Api.Common.Persistence;

public sealed class SchedulerDbContext(DbContextOptions<SchedulerDbContext> options) : DbContext(options);