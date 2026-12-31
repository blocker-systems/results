using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;
using Microsoft.AspNetCore.Http;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class LocalErrorTests(ApiFixture fixture)
{
    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(410)]
    [InlineData(500)]
    public async Task Local_error_in_a_result_uses_framework_defaults_without_generic_detail(int status)
    {
        var defaults = TypedResults.Problem(statusCode: status).ProblemDetails;
        var body = await GetProblemAsync($"local/{status}", status);

        body.GetProperty("title").GetString().Should().Be(defaults.Title);
        body.GetProperty("type").GetString().Should().Be(defaults.Type);
        body.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            ["type", "title", "status", "instance", "requestId", "traceId", "correlationId"]);
    }

    [Fact]
    public async Task Controller_can_return_the_error_object_without_a_union()
    {
        var problem = await GetProblemAsync("missing", 404);
        problem.GetProperty("title").GetString().Should().Be("Not Found");
    }

    [Fact]
    public async Task Local_errors_can_include_only_explicit_public_details_and_overrides()
    {
        var conflict = await GetProblemAsync("local/409", 409);
        conflict.GetProperty("detail").GetString().Should().Be("An image with this name already exists.");
        conflict.TryGetProperty("errors", out _).Should().BeFalse();
        conflict.GetProperty("title").GetString().Should().Be("Conflict");

        var custom = await GetProblemAsync("local/418", 418);
        custom.GetProperty("title").GetString().Should().Be("Wrong endpoint");
        custom.GetProperty("type").GetString().Should().Be("https://example.com/problems/wrong-endpoint");
        custom.GetProperty("detail").GetString().Should().Be("Try the other endpoint.");
        custom.TryGetProperty("errors", out _).Should().BeFalse();
    }

    [Fact]
    public async Task A_success_from_the_same_service_is_the_bare_object()
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await fixture.GatewayClient.GetAsync("/direct-results/local/200", ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        body.RootElement.EnumerateObject().Should().ContainSingle().Which.Name.Should().Be("name");
        body.RootElement.GetProperty("name").GetString().Should().Be("cover");
    }

    private async Task<JsonElement> GetProblemAsync(string path, int status)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await fixture.GatewayClient.GetAsync($"/direct-results/{path}", ct);
        response.StatusCode.Should().Be((HttpStatusCode)status);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var problem = body.RootElement;
        problem.GetProperty("status").GetInt32().Should().Be(status);
        problem.GetProperty("instance").GetString().Should().StartWith("urn:uuid:");
        problem.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        problem.GetProperty("requestId").GetString().Should().NotBeNullOrWhiteSpace();
        problem.GetProperty("correlationId").GetString().Should().Be(response.Headers.GetValues("X-Correlation-Id").Single());
        return problem.Clone();
    }
}
