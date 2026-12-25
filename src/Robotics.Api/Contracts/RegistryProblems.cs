using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Domain.Records;

namespace Robotics.Api.Contracts;

public static class RegistryProblems
{
    public static ProblemDetails From(Exception error) => error switch
    {
        RecordVersionConflictException => new ProblemDetails
        {
            Status = 409, Title = "Record changed", Detail = "Reload the record before submitting changes."
        },
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
            new ProblemDetails { Status = 409, Title = "Conflicting record", Detail = "A record with that identifier already exists." },
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.RestrictViolation } } =>
            new ProblemDetails { Status = 409, Title = "Referenced record", Detail = "A record is still referenced and cannot be removed." },
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } } =>
            new ProblemDetails { Status = 422, Title = "Invalid reference", Detail = "A required reference is unavailable in the authorized scope." },
        ArgumentException input => new ValidationProblemDetails(new Dictionary<string, string[]>
        {
            [input.ParamName ?? "request"] = ["Invalid or unsupported value."]
        }) { Status = 400, Title = "Request validation failed" },
        _ => new ProblemDetails { Status = 500, Title = "Request failed" }
    };
}
