using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Errors;

/// <summary>A local HTTP 403 problem.</summary>
public sealed class ForbiddenError(string? detail = null) : ProblemError(StatusCodes.Status403Forbidden, detail);
