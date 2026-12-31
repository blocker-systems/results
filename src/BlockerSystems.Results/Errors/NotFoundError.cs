using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Errors;

/// <summary>A local HTTP 404 problem.</summary>
public sealed class NotFoundError(string? detail = null) : ProblemError(StatusCodes.Status404NotFound, detail);
