using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results;

/// <summary>Declares local validation responses on minimal API endpoints.</summary>
public static class ValidationProblemEndpointExtensions
{
    /// <summary>Declares a local HTTP 422 Problem Details response with an ordered array of validation issues.</summary>
    public static RouteHandlerBuilder ProducesValidationProblem(this RouteHandlerBuilder builder)
        => builder.Produces<ValidationProblemResponse>(StatusCodes.Status422UnprocessableEntity, "application/problem+json");
}
