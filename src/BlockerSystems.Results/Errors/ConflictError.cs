using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Errors;

/// <summary>A local HTTP 409 problem.</summary>
public sealed class ConflictError(string? detail = null) : ProblemError(StatusCodes.Status409Conflict, detail);
