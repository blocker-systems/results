using BlockerSystems.Results.Common;
using BlockerSystems.Results.Exceptions;
using BlockerSystems.Results.Handlers;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class ProblemExceptionHandlerTests
{
    [Fact]
    public async Task Unrecognized_exception_is_left_for_the_next_handler()
    {
        var context = new DefaultHttpContext();
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        var writer = new RecordingProblemDetailsService();
        var handler = new ProblemExceptionHandler(writer);

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException(),
            TestContext.Current.CancellationToken);

        Assert.False(handled);
        Assert.Null(writer.Context);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
    }

    [Theory]
    [InlineData(false, StatusCodes.Status400BadRequest)]
    [InlineData(true, StatusCodes.Status422UnprocessableEntity)]
    public async Task Known_exception_sets_matching_status_codes(bool validation, int expectedStatus)
    {
        var context = new DefaultHttpContext();
        var writer = new RecordingProblemDetailsService();
        var handler = new ProblemExceptionHandler(writer);
        var errors = new Dictionary<string, IEnumerable<ProblemErrorDetail>>
        {
            ["name"] = [new ProblemErrorDetail("required", "Name", "Name is required.")]
        };
        Exception exception = validation
            ? new ValidationProblemException(errors)
            : new ProblemException("invalid_request", "Request is invalid.");

        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        Assert.True(handled);
        Assert.Equal(expectedStatus, writer.StatusAtWrite);
        var problem = Assert.IsType<ProblemDetailsContext>(writer.Context).ProblemDetails;
        Assert.Equal(expectedStatus, problem.Status);
        Assert.Equal(exception.Message, problem.Detail);
        if (validation)
            Assert.Same(errors, problem.Extensions["errors"]);
        else
            Assert.False(problem.Extensions.ContainsKey("errors"));
    }

    [Fact]
    public async Task Exception_is_not_claimed_if_the_writer_declines()
    {
        var writer = new RecordingProblemDetailsService { CanWrite = false };
        var handler = new ProblemExceptionHandler(writer);

        var handled = await handler.TryHandleAsync(new DefaultHttpContext(),
            new ProblemException("invalid_request", "Request is invalid."), TestContext.Current.CancellationToken);

        Assert.False(handled);
        Assert.NotNull(writer.Context);
    }

    private sealed class RecordingProblemDetailsService : IProblemDetailsService
    {
        public bool CanWrite { get; init; } = true;
        public ProblemDetailsContext? Context { get; private set; }
        public int? StatusAtWrite { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context) => throw new NotSupportedException();

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Context = context;
            StatusAtWrite = context.HttpContext.Response.StatusCode;
            return ValueTask.FromResult(CanWrite);
        }
    }
}
