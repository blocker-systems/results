using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using BlockerSystems.Middle.Middleware;
using BlockerSystems.Results.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace BlockerSystems.Results;

internal static class ProblemResponse
{
    private static readonly JsonSerializerOptions ValidationJsonOptions = new(JsonSerializerOptions.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal static ProblemDetails Create(int statusCode, string? detail = null, string? title = null, string? type = null)
    {
        var problem = TypedResults.Problem(statusCode: statusCode, detail: detail, title: title, type: type).ProblemDetails;
        problem.Type ??= "about:blank";
        if (string.IsNullOrWhiteSpace(problem.Title))
            problem.Title = $"HTTP {statusCode}";
        return problem;
    }

    internal static ProblemDetails Validation(IReadOnlyList<ProblemErrorDetail> errors, string? detail)
    {
        var problem = Create(StatusCodes.Status422UnprocessableEntity, detail, type: ValidationProblem.TypeUri);
        problem.Extensions["errors"] = JsonSerializer.SerializeToElement(errors, ValidationJsonOptions);
        return problem;
    }

    internal static Task WriteAsync(HttpContext context, ProblemDetails problem)
        => context.RequestServices.GetService<IProblemDetailsService>() is { } writer
            ? WriteAsync(writer, context, problem).AsTask()
            : TypedResults.Problem(problem).ExecuteAsync(context);

    internal static async ValueTask WriteAsync(IProblemDetailsService writer, HttpContext context, ProblemDetails problem)
    {
        // A writer declining this problem must not trigger a second attempt with a different shape.
        if (context.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
            statusCodePages.Enabled = false;
        context.Response.StatusCode = problem.Status!.Value;
        await writer.TryWriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
    }

    internal static void AddRequestContext(ProblemDetailsContext context)
    {
        var http = context.HttpContext;
        var problem = context.ProblemDetails;
        var activity = http.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current;

        problem.Instance ??= $"urn:uuid:{Guid.NewGuid():D}";
        problem.Extensions["requestId"] = http.TraceIdentifier;
        problem.Extensions["traceId"] = activity?.Id ?? http.TraceIdentifier;
        problem.Extensions["correlationId"] = CorrelationIdMiddleware.GetOrCreateCorrelationId(http);
    }
}
