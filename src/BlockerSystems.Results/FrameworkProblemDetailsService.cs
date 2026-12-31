using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results;

internal sealed class FrameworkProblemDetailsService(IEnumerable<IProblemDetailsWriter> writers) : IProblemDetailsService
{
    // MVC's built-in writer can fall back to JSON when the registered HTTP writer declines the Accept header.
    private readonly IProblemDetailsWriter[] _writers = writers.Where(writer =>
        writer.GetType().Assembly != typeof(ApiBehaviorOptions).Assembly).ToArray();

    public async ValueTask WriteAsync(ProblemDetailsContext context)
    {
        if (!await TryWriteAsync(context))
            throw new InvalidOperationException("Unable to find a registered `IProblemDetailsWriter` that can write to the given context.");
    }

    public async ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.ProblemDetails);
        ArgumentNullException.ThrowIfNull(context.HttpContext);

        // Minimal API JSON binding writes parser diagnostics directly instead of returning an empty 400.
        if (context.Exception is JsonException && context.ProblemDetails is HttpValidationProblemDetails
            { Status: StatusCodes.Status400BadRequest })
        {
            context = new ProblemDetailsContext
            {
                HttpContext = context.HttpContext,
                AdditionalMetadata = context.AdditionalMetadata,
                ProblemDetails = ProblemResponse.Create(StatusCodes.Status400BadRequest)
            };
            if (context.HttpContext.Features.Get<IStatusCodePagesFeature>() is { } statusCodePages)
                statusCodePages.Enabled = false;
        }

        foreach (var writer in _writers)
        {
            if (!writer.CanWrite(context))
                continue;
            await writer.WriteAsync(context);
            return true;
        }

        return false;
    }
}
