using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace ServiceScheduler.Api.Common.Persistence;

public static class PostgresErrors
{
    public static PostgresException? AsPostgresException(this DbUpdateException exception) =>
        exception.InnerException as PostgresException;
}