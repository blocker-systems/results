using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class UpstreamProblemTests(ApiFixture fixture)
{
    private const string CallerCorrelationId = "caller-test-id";

    [Fact]
    public async Task Trusted_validation_error_reaches_the_caller_through_another_api()
    {
        using var response = await CallGatewayAsync("/forward/validation?trusted=true");
        using var body = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity);

        body.RootElement.GetProperty("detail").GetString().Should().Be("Validation Errors");
        var fieldError = body.RootElement.GetProperty("errors").GetProperty("name").EnumerateArray().ToArray()
            .Should().ContainSingle().Which;
        fieldError.GetProperty("code").GetString().Should().Be("required");
        fieldError.GetProperty("detail").GetString().Should().Be("Name is required.");
        response.Headers.GetValues("X-Correlation-Id").Should().Equal(CallerCorrelationId);
        body.RootElement.GetProperty("correlationId").GetString().Should().Be(CallerCorrelationId);
        body.RootElement.GetProperty("upstreamCorrelationId").GetString().Should().Be(ApiFixture.UpstreamCorrelationId);
        body.RootElement.GetProperty("instance").GetString().Should().StartWith("GET /forward/validation");
    }

    [Theory]
    [InlineData("/forward/upstream-failure?trusted=true")]
    [InlineData("/forward/validation")]
    public async Task Gateway_hides_details_from_server_failures_and_untrusted_client_errors(string path)
    {
        using var response = await CallGatewayAsync(path);
        using var body = await ReadProblemAsync(response, HttpStatusCode.BadGateway);

        body.RootElement.GetRawText().Should().NotContain(ApiFixture.UnexpectedExceptionMessage);
        body.RootElement.EnumerateObject().Select(property => property.Name).Should().NotContain("errors")
            .And.NotContain("upstreamCorrelationId");
        body.RootElement.GetProperty("correlationId").GetString().Should().Be(CallerCorrelationId);
    }

    private async Task<HttpResponseMessage> CallGatewayAsync(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("application/problem+json");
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
        return body;
    }
}
