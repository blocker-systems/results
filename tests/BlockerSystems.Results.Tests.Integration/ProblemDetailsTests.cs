using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class ProblemDetailsTests(ApiFixture fixture)
{
    [Fact]
    public async Task Client_problem_returns_bad_request()
    {
        using var response = await GetAsync("/bad-request");
        var body = await ReadProblemAsync(response, HttpStatusCode.BadRequest);

        body.GetProperty("detail").GetString().Should().Be("Request is invalid.");
        body.EnumerateObject().Select(property => property.Name).Should().NotContain("errors");
    }

    [Fact]
    public async Task Validation_problem_returns_422_with_field_errors_and_correlation_header()
    {
        using var response = await GetAsync("/validation", "test-correlation-id");
        var body = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity);

        var correlationId = response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which;
        correlationId.Should().Be("test-correlation-id");
        body.GetProperty("correlationId").GetString().Should().Be(correlationId);
        var error = body.GetProperty("errors").GetProperty("name").EnumerateArray().ToArray()
            .Should().ContainSingle().Which;
        error.GetProperty("code").GetString().Should().Be("required");
        error.GetProperty("detail").GetString().Should().Be("Name is required.");
    }

    [Fact]
    public async Task Unexpected_exception_returns_generic_500_in_production()
    {
        using var response = await GetAsync("/unexpected");
        var body = await ReadProblemAsync(response, HttpStatusCode.InternalServerError);

        body.GetRawText().Should().NotContain(ApiFixture.UnexpectedExceptionMessage)
            .And.NotContain(nameof(InvalidOperationException));
        var correlationId = response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which;
        Guid.TryParse(correlationId, out _).Should().BeTrue();
        body.GetProperty("correlationId").GetString().Should().Be(correlationId);
    }

    [Theory]
    [InlineData("/bad-request", HttpStatusCode.BadRequest)]
    [InlineData("/validation", HttpStatusCode.UnprocessableEntity)]
    [InlineData("/unexpected", HttpStatusCode.InternalServerError)]
    public async Task Unsupported_accept_header_preserves_status_without_a_problem_body(
        string path, HttpStatusCode expectedStatus)
    {
        using var response = await GetAsync(path, accept: "text/html");

        response.StatusCode.Should().Be(expectedStatus);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().BeEmpty();
    }

    [Fact]
    public async Task Successful_request_also_gets_a_correlation_header()
    {
        using var response = await GetAsync("/ok");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var correlationId = response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which;
        Guid.TryParse(correlationId, out _).Should().BeTrue();
    }

    private async Task<HttpResponseMessage> GetAsync(
        string path, string? correlationId = null, string accept = "application/problem+json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd(accept);
        if (correlationId is not null)
            request.Headers.Add("X-Correlation-Id", correlationId);

        return await fixture.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        response.StatusCode.Should().Be(expectedStatus);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        mediaType.Should().Be("application/problem+json");
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(json);
        body.RootElement.GetProperty("status").GetInt32().Should().Be((int)expectedStatus);
        return body.RootElement.Clone();
    }
}
