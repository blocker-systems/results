using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Errors;

/// <summary>A local problem with a caller-selected 4xx or 5xx status and optional public text.</summary>
/// <remarks>Use <see cref="ValidationProblem"/> for HTTP 422.</remarks>
public sealed class CustomError(int statusCode, string? detail = null, string? title = null, string? type = null)
    : ProblemError(statusCode == StatusCodes.Status422UnprocessableEntity
        ? throw new ArgumentOutOfRangeException(nameof(statusCode), "Use ValidationProblem for HTTP 422.")
        : statusCode, detail, title, type);
