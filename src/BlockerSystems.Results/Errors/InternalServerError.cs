using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Errors;

/// <summary>A local HTTP 500 problem. Do not use exception messages as public detail.</summary>
public sealed class InternalServerError(string? detail = null) : ProblemError(StatusCodes.Status500InternalServerError, detail);
