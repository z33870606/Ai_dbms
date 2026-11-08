using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Errors;
using TableMint.Application.Records;

namespace TableMint.WebApi.Runtime;

public sealed class ApiExceptionHandler(IProblemDetailsService problemDetailsService)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            RequestValidationException error => CreateProblem(
                StatusCodes.Status400BadRequest,
                "Invalid request",
                error.Message,
                error.Code),
            ForbiddenException error => CreateProblem(
                StatusCodes.Status403Forbidden,
                "Forbidden",
                error.Message,
                error.Code),
            NotFoundException error => CreateProblem(
                StatusCodes.Status404NotFound,
                "Not found",
                error.Message,
                error.Code),
            ConflictException error => CreateConflictProblem(error),
            RecordValidationException error => CreateRecordValidationProblem(error),
            BatchValidationException error => CreateBatchProblem(error),
            SchemaChangeRejectedException error => CreateSchemaChangeProblem(error),
            _ => null,
        };

        if (problem is null)
        {
            return false;
        }

        httpContext.Response.StatusCode = problem.Status!.Value;

        return await problemDetailsService.TryWriteAsync(
            new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem,
            });
    }

    private static ProblemDetails CreateProblem(
        int status,
        string title,
        string detail,
        string code)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
        };
        problem.Extensions["code"] = code;
        return problem;
    }

    private static ProblemDetails CreateConflictProblem(ConflictException exception)
    {
        var problem = CreateProblem(
            StatusCodes.Status409Conflict,
            "Conflict",
            exception.Message,
            exception.Code);
        foreach (var (key, value) in exception.Details)
        {
            problem.Extensions[key] = value;
        }
        return problem;
    }

    private static ProblemDetails CreateRecordValidationProblem(
        RecordValidationException exception)
    {
        var problem = CreateProblem(
            StatusCodes.Status422UnprocessableEntity,
            "Record validation failed",
            exception.Message,
            "record_validation_failed");
        problem.Extensions["errors"] = exception.Errors;
        return problem;
    }

    private static ProblemDetails CreateBatchProblem(BatchValidationException exception)
    {
        var problem = CreateProblem(
            exception.Code == "batch_version_conflict"
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status422UnprocessableEntity,
            "Batch rejected",
            exception.Message,
            exception.Code);
        problem.Extensions["rows"] = exception.Rows;
        return problem;
    }

    private static ProblemDetails CreateSchemaChangeProblem(
        SchemaChangeRejectedException exception)
    {
        var problem = CreateProblem(
            StatusCodes.Status409Conflict,
            "Schema change rejected",
            exception.Message,
            "schema_change_would_invalidate_records");
        problem.Extensions["affectedRecordCount"] = exception.AffectedRecordCount;
        return problem;
    }
}
