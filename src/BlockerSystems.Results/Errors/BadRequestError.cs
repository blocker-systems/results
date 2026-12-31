using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Errors;

/// <summary>A local HTTP 400 problem.</summary>
public sealed class BadRequestError(string? detail = null) : ProblemError(StatusCodes.Status400BadRequest, detail);
