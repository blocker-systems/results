using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class UpstreamProblemTests
{
    [Fact]
    public async Task Successful_response_is_not_a_problem()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"name\":\"Test\"}", Encoding.UTF8, "application/json")
        };

        var problem = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);

        problem.Should().BeNull();
    }

    [Theory]
    [InlineData("application/problem+json", "not json")]
    [InlineData("application/problem+json", "")]
    [InlineData("application/json", "{\"unrelated\":true}")]
    [InlineData("text/html", "<html>Error</html>")]
    public async Task Unusable_response_body_does_not_lose_status_or_correlation_id(string contentType, string body)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };
        response.Headers.Add("X-Correlation-Id", "upstream-id");

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);

        var problem = result.Should().BeOfType<UpstreamProblem>().Which;
        problem.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        problem.CorrelationId.Should().Be("upstream-id");
        problem.ProblemDetails.Should().BeNull();
        problem.ToProblemResult().StatusCode.Should().Be(502);
    }

    [Theory]
    [InlineData("application/problem+json")]
    [InlineData("application/json")]
    public async Task Forwarding_uses_wire_status_and_retains_original_downstream_id(string contentType)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent("""
                {
                  "status": 400,
                  "type": "https://example.com/validation",
                  "title": "Validation failed",
                  "detail": "Name is required.",
                  "instance": "/upstream/internal-path",
                  "correlationId": "immediate-id",
                  "upstreamCorrelationId": "origin-id",
                  "privateExtension": "do not forward",
                  "errors": { "name": ["Name is required."] }
                }
                """, Encoding.UTF8, contentType)
        };

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);
        var problem = result.Should().BeOfType<UpstreamProblem>().Which;
        var relay = problem.ToProblemResult(forwardClientErrors: true);

        problem.CorrelationId.Should().Be("immediate-id");
        relay.StatusCode.Should().Be(422);
        relay.ProblemDetails.Status.Should().Be(422);
        relay.ProblemDetails.Type.Should().Be("https://example.com/validation");
        relay.ProblemDetails.Title.Should().Be("Validation failed");
        relay.ProblemDetails.Detail.Should().Be("Name is required.");
        relay.ProblemDetails.Instance.Should().BeNull();
        relay.ProblemDetails.Extensions.Should().Contain("upstreamCorrelationId", "origin-id")
            .And.NotContainKey("privateExtension").And.NotContainKey("correlationId");
        var errors = relay.ProblemDetails.Extensions["errors"].Should().BeOfType<JsonElement>().Which;
        errors.GetProperty("name").EnumerateArray().Select(error => error.GetString()).Should().Equal("Name is required.");
    }

    [Fact]
    public async Task Wire_server_failure_is_not_forwarded_even_when_the_body_claims_a_client_error()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("""{"status":422,"detail":"private"}""", Encoding.UTF8,
                "application/problem+json")
        };

        var result = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);
        var relay = result.Should().BeOfType<UpstreamProblem>().Which.ToProblemResult(forwardClientErrors: true);

        relay.StatusCode.Should().Be(502);
        relay.ProblemDetails.Detail.Should().BeNull();
    }
}
