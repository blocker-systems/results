using System.Net;
using System.Text;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class UpstreamProblemBodyTests
{
    private const int BodyBudget = 64 * 1024;

    [Theory]
    [InlineData(null, false)]
    [InlineData(32L, false)]
    [InlineData(32L, true)]
    public async Task ReadUpstreamProblemAsync_ignores_oversized_body_even_without_an_accurate_length(
        long? declaredLength, bool alreadyBuffered)
    {
        var body = Encoding.UTF8.GetBytes("""{"title":"Too long","correlationId":"body-id"}""".PadRight(BodyBudget));
        var finishedWriting = false;
        using var response = CreateFailureResponse(new CallbackContent(async (destination, token) =>
        {
            await destination.WriteAsync(body, token);
            await destination.WriteAsync(" "u8.ToArray(), token);
            finishedWriting = true;
        }));
        response.Content.Headers.ContentLength = declaredLength;
        if (alreadyBuffered)
            await response.Content.LoadIntoBufferAsync(TestContext.Current.CancellationToken);

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);

        AssertWireFailure(result);
        finishedWriting.Should().Be(alreadyBuffered);
    }

    [Fact]
    public async Task ReadUpstreamProblemAsync_accepts_a_problem_at_the_byte_budget()
    {
        var body = Encoding.UTF8.GetBytes("""{"title":"At the limit"}""".PadRight(BodyBudget));
        using var response = CreateFailureResponse(new CallbackContent((destination, token) =>
            destination.WriteAsync(body, token).AsTask()));

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);

        result!.ProblemDetails!.Title.Should().Be("At the limit");
    }

    [Fact]
    public async Task ReadUpstreamProblemAsync_does_not_read_a_declared_oversized_body()
    {
        using var response = CreateFailureResponse(new CallbackContent((_, _) =>
            throw new InvalidOperationException("The body should not be read.")));
        response.Content.Headers.ContentLength = BodyBudget + 1;

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);

        AssertWireFailure(result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadUpstreamProblemAsync_preserves_wire_metadata_when_the_body_read_fails(bool httpFailure)
    {
        using var response = CreateFailureResponse(new CallbackContent((_, _) => Task.FromException(httpFailure
            ? new HttpRequestException("Failed to read response content.")
            : new IOException("Failed to read response content."))));

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);

        AssertWireFailure(result);
    }

    [Fact]
    public async Task ReadUpstreamProblemAsync_propagates_caller_cancellation_during_a_body_read()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var response = CreateFailureResponse(new CallbackContent((_, token) =>
        {
            token.Should().Be(cancellation.Token);
            cancellation.Cancel();
            return Task.FromCanceled(token);
        }));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            response.ReadUpstreamProblemAsync(cancellation.Token));

        exception.CancellationToken.Should().Be(cancellation.Token);
    }

    [Fact]
    public async Task ReadUpstreamProblemAsync_does_not_read_a_success_body()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new CallbackContent((_, _) => throw new InvalidOperationException("The body should not be read."))
        };
        response.Content.Headers.ContentType = new("application/json");

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);

        result.Should().BeNull();
    }

    private static HttpResponseMessage CreateFailureResponse(HttpContent content)
    {
        content.Headers.ContentType = new("application/problem+json");
        var response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) { Content = content };
        response.Headers.Add("X-Correlation-Id", "header-id");
        return response;
    }

    private static void AssertWireFailure(UpstreamProblem? result)
    {
        var problem = result.Should().BeOfType<UpstreamProblem>().Which;
        problem.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        problem.CorrelationId.Should().Be("header-id");
        problem.ProblemDetails.Should().BeNull();
    }

    private sealed class CallbackContent(Func<Stream, CancellationToken, Task> serialize) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context,
            CancellationToken cancellationToken) => serialize(stream, cancellationToken);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
