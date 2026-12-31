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
        body.RootElement.GetProperty("status").GetInt32().Should().Be(502);
        body.RootElement.EnumerateObject().Select(property => property.Name).Should().NotContain("errors")
            .And.NotContain("upstreamCorrelationId");
        body.RootElement.GetRawText().Should().NotContain(ApiFixture.UnexpectedExceptionMessage);
    }

    private static async Task<JsonDocument> ReadBodyAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
}
