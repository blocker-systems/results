using System.Text.Json;
using BlockerSystems.Results.Common;
using BlockerSystems.Results.Exceptions;
using BlockerSystems.Results.Handlers;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using NSubstitute;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class ProblemExceptionHandlerTests
{
    [Fact]
    public async Task Unrecognized_exception_is_left_for_the_next_handler()
    {
        var context = new DefaultHttpContext();
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        var writer = Substitute.For<IProblemDetailsService>();
        var handler = new ProblemExceptionHandler(writer);

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException(),
            TestContext.Current.CancellationToken);

        handled.Should().BeFalse();
        await writer.DidNotReceive().TryWriteAsync(Arg.Any<ProblemDetailsContext>());
        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    [Theory]
    [InlineData(false, StatusCodes.Status400BadRequest)]
    [InlineData(true, StatusCodes.Status422UnprocessableEntity)]
    public async Task Known_exception_sets_matching_status_codes(bool validation, int expectedStatus)
    {
        var context = new DefaultHttpContext();
        var writer = Substitute.For<IProblemDetailsService>();
        ProblemDetailsContext? written = null;
        int? statusAtWrite = null;
        writer.TryWriteAsync(Arg.Any<ProblemDetailsContext>()).Returns(call =>
        {
            written = call.Arg<ProblemDetailsContext>();
            statusAtWrite = written.HttpContext.Response.StatusCode;
            return ValueTask.FromResult(true);
        });
        var handler = new ProblemExceptionHandler(writer);
        ProblemErrorDetail[] errors = [new("required", "Name", "Name is required.", "#/name")];
        Exception exception = validation
            ? new ValidationProblemException(errors, "Fix the input before retrying.")
            : new ProblemException("invalid_request", "Request is invalid.");

        var handled = await handler.TryHandleAsync(context, exception, TestContext.Current.CancellationToken);

        handled.Should().BeTrue();
        statusAtWrite.Should().Be(expectedStatus);
        var problem = written.Should().BeOfType<ProblemDetailsContext>().Which.ProblemDetails;
        problem.Status.Should().Be(expectedStatus);
        if (validation)
        {
            problem.Detail.Should().Be("Fix the input before retrying.");
            var issues = problem.Extensions.Should().ContainKey("errors").WhoseValue.Should().BeOfType<JsonElement>().Which;
            var issue = issues.EnumerateArray().ToArray().Should().ContainSingle().Which;
            issue.GetProperty("pointer").GetString().Should().Be("#/name");
            issue.GetProperty("code").GetString().Should().Be("required");
        }
        else
        {
            problem.Detail.Should().BeNull();
            problem.Extensions.Should().NotContainKey("errors");
        }
    }

    [Fact]
    public async Task Known_exception_is_handled_even_if_the_writer_declines()
    {
        var context = new DefaultHttpContext();
        var writer = Substitute.For<IProblemDetailsService>();
        writer.TryWriteAsync(Arg.Any<ProblemDetailsContext>()).Returns(ValueTask.FromResult(false));
        var handler = new ProblemExceptionHandler(writer);

        var handled = await handler.TryHandleAsync(context,
            new ProblemException("invalid_request", "Request is invalid."), TestContext.Current.CancellationToken);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        await writer.Received(1).TryWriteAsync(Arg.Any<ProblemDetailsContext>());
    }
}
