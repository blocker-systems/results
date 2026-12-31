using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class UpstreamProblemTests(ApiFixture fixture)
{
    private const string CallerCorrelationId = "caller-test-id";

    [Theory]
    [InlineData("/relay-validation")]
    [InlineData("/relay-validation-via-middle")]
    public async Task Checked_validation_error_reaches_the_caller_with_local_diagnostics(string path)
    {
        using var response = await CallGatewayAsync(path);
        using var body = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity);

        body.RootElement.GetProperty("type").GetString().Should().Be(ValidationProblem.TypeUri);
        body.RootElement.GetProperty("title").GetString().Should().Be("Unprocessable Entity");
        var issues = body.RootElement.GetProperty("errors");
        issues.EnumerateArray().Select(issue => issue.GetProperty("code").GetString())
            .Should().Equal("out_of_range", "not_in_pack", "empty_selection");
        issues[0].GetProperty("pointer").GetString().Should().Be("#/items/0/quantity");
        issues[0].GetProperty("title").GetString().Should().Be("Quantity");
        issues[0].GetProperty("detail").GetString().Should().Be("Quantity must be at least 1.");
        issues[2].TryGetProperty("pointer", out _).Should().BeFalse();
        body.RootElement.TryGetProperty("upstreamCorrelationId", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("/forward/upstream-failure")]
    [InlineData("/forward/validation")]
    [InlineData("/relay-foreign-validation")]
    [InlineData("/trusted-validation-status")]
    public async Task Gateway_hides_failures_that_are_not_explicitly_checked_validation(string path)
    {
        using var response = await CallGatewayAsync(path);
        using var body = await ReadProblemAsync(response, HttpStatusCode.BadGateway);

        body.RootElement.GetProperty("title").GetString().Should().Be("Bad Gateway");
        body.RootElement.GetRawText().Should().NotContain(ApiFixture.UnexpectedExceptionMessage);
        body.RootElement.EnumerateObject().Select(property => property.Name).Should().NotContain("errors")
            .And.NotContain("detail").And.NotContain("upstreamCorrelationId");
    }

    [Theory]
    [InlineData("/forward/validation", HttpStatusCode.BadGateway)]
    [InlineData("/relay-validation", HttpStatusCode.UnprocessableEntity)]
    public async Task Unsupported_accept_header_preserves_gateway_status_without_a_problem_body(
        string path, HttpStatusCode expectedStatus)
    {
        using var response = await CallGatewayAsync(path, accept: "text/html");

        response.StatusCode.Should().Be(expectedStatus);
        response.Headers.GetValues("X-Correlation-Id").Should().Equal(CallerCorrelationId);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().BeEmpty();
    }

    private async Task<HttpResponseMessage> CallGatewayAsync(string path, string accept = "application/problem+json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd(accept);
        request.Headers.Add("X-Correlation-Id", CallerCorrelationId);
        return await fixture.GatewayClient.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        response.StatusCode.Should().Be(expectedStatus);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        mediaType.Should().Be("application/problem+json");
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        body.RootElement.GetProperty("status").GetInt32().Should().Be((int)expectedStatus);
        body.RootElement.GetProperty("instance").GetString().Should().StartWith("urn:uuid:");
        body.RootElement.GetProperty("requestId").GetString().Should().NotBeNullOrWhiteSpace();
        body.RootElement.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        body.RootElement.GetProperty("correlationId").GetString().Should().Be(CallerCorrelationId);
        response.Headers.GetValues("X-Correlation-Id").Should().Equal(CallerCorrelationId);
        return body;
    }
}
