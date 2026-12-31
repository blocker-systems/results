using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Errors;

/// <summary>A local HTTP 401 problem. Use an authentication challenge when one is required.</summary>
public sealed class UnauthorizedError(string? detail = null) : ProblemError(StatusCodes.Status401Unauthorized, detail);
