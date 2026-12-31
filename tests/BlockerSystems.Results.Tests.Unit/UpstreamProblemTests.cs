using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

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
        problem.TryGetValidationProblem(out var validation).Should().BeFalse();
        validation.Should().BeNull();
        problem.ToProblemResult().Should().BeAssignableTo<IStatusCodeHttpResult>().Which.StatusCode.Should().Be(502);
    }

    [Theory]
    [InlineData("application/problem+json", """{ "name": ["Name is required."] }""")]
    [InlineData("application/json", """[{ "code": "required", "title": "Name", "detail": "Name is required." }]""")]
    public async Task Trusted_client_error_preserves_public_fields_and_original_id_but_not_errors(string contentType, string errors)
    {
        var problem = await ReadProblemAsync(HttpStatusCode.Conflict, $$"""
            {
              "status": 400,
              "type": "https://example.com/conflict",
              "title": "Name conflict",
              "detail": "Name is already taken.",
              "instance": "/upstream/internal-path",
              "correlationId": "immediate-id",
              "upstreamCorrelationId": "origin-id",
              "privateExtension": "do not forward",
              "errors": {{errors}}
            }
            """, contentType);
        var relay = await WriteProblemAsync(problem.ToProblemResult(forwardClientErrors: true), 409);

        problem.CorrelationId.Should().Be("immediate-id");
        relay.Status.Should().Be(409);
        relay.Type.Should().Be("https://example.com/conflict");
        relay.Title.Should().Be("Name conflict");
        relay.Detail.Should().Be("Name is already taken.");
        relay.Instance.Should().BeNull();
        relay.Extensions.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, object?>("upstreamCorrelationId", "origin-id"));
    }

    [Fact]
    public async Task Trusted_non_422_cannot_relay_the_dedicated_validation_type()
    {
        var upstream = await ReadProblemAsync(HttpStatusCode.BadRequest, $$"""{"type":"{{ValidationProblem.TypeUri}}"}""");
        var relay = await WriteProblemAsync(upstream.ToProblemResult(forwardClientErrors: true), 400);

        relay.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.1");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Generic_mapping_never_relays_wire_422_even_with_the_shared_schema(bool forwardClientErrors)
    {
        var upstream = await ReadProblemAsync(HttpStatusCode.UnprocessableEntity, $$"""
            {
              "status": 422,
              "type": "{{ValidationProblem.TypeUri}}",
              "title": "Private title",
              "detail": "Private detail",
              "instance": "/upstream/internal-path",
              "correlationId": "immediate-id",
              "upstreamCorrelationId": "origin-id",
              "errors": [{"code":"required","title":"Name","detail":"Name is required."}]
            }
            """);
        var result = upstream.ToProblemResult(forwardClientErrors);
        result.Should().BeAssignableTo<IStatusCodeHttpResult>().Which.StatusCode.Should().Be(502);
        var relay = await WriteProblemAsync(result, 502);

        relay.Status.Should().Be(502);
        relay.Type.Should().NotBe(ValidationProblem.TypeUri);
        relay.Title.Should().Be("Bad Gateway");
        relay.Detail.Should().BeNull();
        relay.Instance.Should().BeNull();
        relay.Extensions.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryGetValidationProblem_rebuilds_ordered_issues_as_a_local_problem(bool includeStatusAndDetail)
    {
        const string explanation = "Check the order before resubmitting.";
        var upstream = await ReadProblemAsync(HttpStatusCode.UnprocessableEntity, $$"""
            {
              {{(includeStatusAndDetail ? $"\"status\":422,\"detail\":\"{explanation}\"," : "")}}
              "type": "{{ValidationProblem.TypeUri}}",
              "title": "Upstream title",
              "instance": "/upstream/internal-path",
              "requestId": "upstream-request",
              "traceId": "upstream-trace",
              "correlationId": "\uD800",
              "upstreamCorrelationId": "origin-id",
              "privateExtension": "do not forward",
              "errors": [
                {"code":"required","title":"Quantity","detail":"Supply a quantity.","pointer":"#/items/0/quantity","private":true},
                {"code":"empty_selection","title":"Order","detail":"Select at least one available item."}
              ]
            }
            """);

        upstream.CorrelationId.Should().BeNull();
        Assert.True(upstream.TryGetValidationProblem(out var validation));
        var local = await WriteProblemAsync(validation, 422);

        local.Type.Should().Be(ValidationProblem.TypeUri);
        local.Title.Should().Be("Unprocessable Entity");
        local.Detail.Should().Be(includeStatusAndDetail ? explanation : null);
        local.Instance.Should().BeNull();
        local.Extensions.Keys.Should().Equal("errors");
        var errors = local.Extensions["errors"].Should().BeOfType<JsonElement>().Which;
        errors.EnumerateArray().Select(error => error.GetProperty("code").GetString()).Should().Equal("required", "empty_selection");
        errors[0].GetProperty("title").GetString().Should().Be("Quantity");
        errors[0].GetProperty("detail").GetString().Should().Be("Supply a quantity.");
        errors[0].GetProperty("pointer").GetString().Should().Be("#/items/0/quantity");
        errors[0].TryGetProperty("private", out _).Should().BeFalse();
        errors[1].TryGetProperty("pointer", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, 422, ValidationProblem.TypeUri)]
    [InlineData(HttpStatusCode.InternalServerError, 422, ValidationProblem.TypeUri)]
    [InlineData(HttpStatusCode.UnprocessableEntity, 400, ValidationProblem.TypeUri)]
    [InlineData(HttpStatusCode.UnprocessableEntity, 422, null)]
    [InlineData(HttpStatusCode.UnprocessableEntity, 422, "https://tools.ietf.org/html/rfc4918#section-11.2")]
    [InlineData(HttpStatusCode.UnprocessableEntity, 422, ValidationProblem.TypeUri + "/")]
    public async Task TryGetValidationProblem_requires_matching_wire_status_and_exact_type(HttpStatusCode wireStatus, int status, string? type)
    {
        var upstream = await ReadProblemAsync(wireStatus, $$"""
            {"status":{{status}},"type":{{JsonSerializer.Serialize(type)}},"errors":[{"code":"required","title":"Name","detail":"Supply a name."}]}
            """);

        upstream.TryGetValidationProblem(out var validation).Should().BeFalse();
        validation.Should().BeNull();
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"name":["Required"]}""")]
    [InlineData("""[null]""")]
    [InlineData("""[{"title":"Name","detail":"Supply a name."}]""")]
    [InlineData("""[{"code": " ", "title":"Name","detail":"Supply a name."}]""")]
    [InlineData("""[{"code":"required","title":1,"detail":"Supply a name."}]""")]
    [InlineData("""[{"code":"required","Title":"Name","detail":"Supply a name."}]""")]
    [InlineData("""[{"code":"required","title":"Name","detail":"\t"}]""")]
    [InlineData("""[{"code":"required","title":"Name","detail":"\uD800"}]""")]
    [InlineData("""[{"code":"required","title":"Name","detail":"Supply a name.","pointer":null}]""")]
    [InlineData("""[{"code":"required","title":"Name","detail":"Supply a name.","pointer":[]}]""")]
    [InlineData("""[{"code":"required","title":"Name","detail":"Supply a name.","pointer":"/name"}]""")]
    [InlineData("""[{"code":"required","title":"Name","title":"Alias","detail":"Supply a name."}]""")]
    [InlineData("""[{"code":"required","title":"Name","detail":"Supply a name."},{}]""")]
    public async Task TryGetValidationProblem_rejects_the_entire_array_when_issues_are_invalid(string errors)
    {
        var upstream = await ReadProblemAsync(HttpStatusCode.UnprocessableEntity, $$"""
            {"type":"{{ValidationProblem.TypeUri}}","errors":{{errors}}}
            """);

        upstream.TryGetValidationProblem(out var validation).Should().BeFalse();
        validation.Should().BeNull();
    }

    [Fact]
    public async Task TryGetValidationProblem_requires_an_errors_member()
    {
        var upstream = await ReadProblemAsync(HttpStatusCode.UnprocessableEntity, $$"""{"type":"{{ValidationProblem.TypeUri}}"}""");

        upstream.TryGetValidationProblem(out var validation).Should().BeFalse();
        validation.Should().BeNull();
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
        var problem = await WriteProblemAsync(relay, 502);

        problem.Status.Should().Be(502);
        problem.Detail.Should().BeNull();
    }

    private static async Task<UpstreamProblem> ReadProblemAsync(HttpStatusCode status, string body,
        string contentType = "application/problem+json")
    {
        using var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };
        var problem = await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken);
        return problem.Should().NotBeNull().And.BeOfType<UpstreamProblem>().Which;
    }

    private static async Task<ProblemDetails> WriteProblemAsync(IResult result, int expectedStatus)
    {
        var writer = Substitute.For<IProblemDetailsService>();
        ProblemDetails? written = null;
        writer.TryWriteAsync(Arg.Do<ProblemDetailsContext>(context => written = context.ProblemDetails))
            .Returns(ValueTask.FromResult(true));
        using var services = new ServiceCollection().AddSingleton(writer).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };

        await result.ExecuteAsync(http);

        http.Response.StatusCode.Should().Be(expectedStatus);
        return written.Should().NotBeNull().And.BeOfType<ProblemDetails>().Which;
    }
}
