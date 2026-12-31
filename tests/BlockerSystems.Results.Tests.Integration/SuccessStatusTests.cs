using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class SuccessStatusTests(ApiFixture fixture)
{
    [Fact]
    public async Task Created_writes_the_bare_value_and_location()
    {
        using var response = await SendAsync(HttpMethod.Post, "images/200");
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location.Should().Be(new Uri("/images/cover", UriKind.Relative));
        using var json = await ReadBodyAsync(response);
        json.RootElement.EnumerateObject().Should().ContainSingle().Which.Name.Should().Be("name");
        json.RootElement.GetProperty("name").GetString().Should().Be("cover");
    }

    [Fact]
    public async Task Created_mapper_uses_the_service_success_value()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/direct-results/orders")
        {
            Content = new StringContent("""{"items":[{"quantity":2}]}""", System.Text.Encoding.UTF8, "application/json")
        };
        using var response = await fixture.GatewayClient.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location.Should().Be(new Uri("/orders/1", UriKind.Relative));
        using var json = await ReadBodyAsync(response);
        json.RootElement.GetProperty("items")[0].GetProperty("quantity").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task No_content_writes_204_and_no_body_even_when_the_result_has_a_value()
    {
        using var response = await SendAsync(HttpMethod.Delete, "images/200");
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().BeEmpty();
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("DELETE")]
    public async Task Success_mappers_preserve_local_errors(string method)
    {
        using var response = await SendAsync(new HttpMethod(method), "images/409");
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        response.Headers.Location.Should().BeNull();
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var json = await ReadBodyAsync(response);
        json.RootElement.GetProperty("detail").GetString().Should().Be("An image with this name already exists.");
    }

    [Fact]
    public async Task No_content_mapper_keeps_an_untrusted_upstream_422_private()
    {
        using var response = await SendAsync(HttpMethod.Delete, "downstream/validation");
        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var json = await ReadBodyAsync(response);
        json.RootElement.TryGetProperty("errors", out _).Should().BeFalse();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, $"/direct-results/{path}");
        return await fixture.GatewayClient.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonDocument> ReadBodyAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
}
