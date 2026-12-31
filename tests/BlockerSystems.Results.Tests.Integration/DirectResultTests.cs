using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class DirectResultTests(ApiFixture fixture)
{
    [Fact]
    public async Task Controller_can_return_a_union_to_write_its_success_payload()
    {
        using var response = await fixture.GatewayClient.GetAsync("/direct-results/images",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        mediaType.Should().Be("application/json");
        using var body = await ReadBodyAsync(response);
        var image = body.RootElement.EnumerateArray().ToArray().Should().ContainSingle().Which;
        image.GetProperty("name").GetString().Should().Be("cover");
    }

    [Theory]
    [InlineData("validation")]
    [InlineData("upstream-failure")]
    public async Task Controller_can_return_a_union_without_exposing_upstream_error_details(string endpoint)
    {
        using var response = await fixture.GatewayClient.GetAsync($"/direct-results/{endpoint}",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        mediaType.Should().Be("application/problem+json");
        using var body = await ReadBodyAsync(response);
        var problem = body.RootElement;
        problem.GetProperty("status").GetInt32().Should().Be(502);
        problem.GetProperty("type").GetString().Should().Be("https://tools.ietf.org/html/rfc9110#section-15.6.3");
        problem.GetProperty("title").GetString().Should().Be("Bad Gateway");
        problem.GetProperty("instance").GetString().Should().StartWith("urn:uuid:");
        problem.GetProperty("requestId").GetString().Should().NotBeNullOrWhiteSpace();
        problem.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        problem.GetProperty("correlationId").GetString().Should().Be(response.Headers.GetValues("X-Correlation-Id").Single());
        problem.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            ["type", "title", "status", "instance", "requestId", "traceId", "correlationId"]);
        problem.GetRawText().Should().NotContain(ApiFixture.UnexpectedExceptionMessage);
    }

    private static async Task<JsonDocument> ReadBodyAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
}
