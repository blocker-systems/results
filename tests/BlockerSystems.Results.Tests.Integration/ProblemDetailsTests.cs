using System.Net;
using System.Text;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class ProblemDetailsTests(ApiFixture fixture)
{
    private const string CorrelationId = "test-correlation-id";
    private const string BadRequestType = "https://tools.ietf.org/html/rfc9110#section-15.5.1";
    private const string InternalServerErrorType = "https://tools.ietf.org/html/rfc9110#section-15.6.1";
    private const string ValidationType = "https://github.com/blocker-systems/results/blob/master/docs/usage.md#validation-problem";
    private static readonly string[] RegularMembers = ["type", "title", "status", "instance", "requestId", "traceId", "correlationId"];

    [Fact]
    public async Task Regular_problem_has_only_the_public_contract_and_a_unique_occurrence_uri()
    {
        using var response = await GetAsync("/bad-request?secret=private-query", CorrelationId);
        var body = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        var instance = AssertProblemContext(response, body, BadRequestType, "Bad Request", CorrelationId);

        Members(body).Should().BeEquivalentTo(RegularMembers);
        body.GetRawText().Should().NotContain(ApiFixture.ClientExceptionMessage).And.NotContain("private-query")
            .And.NotContain("invalid_request").And.NotContain("ProblemException");

        using var repeat = await GetAsync("/bad-request?secret=private-query", CorrelationId);
        var repeatBody = await ReadProblemAsync(repeat, HttpStatusCode.BadRequest);
        repeatBody.GetProperty("instance").GetString().Should().NotBe(instance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Thrown_and_returned_validation_share_the_complete_contract(bool explain)
    {
        const string json = """{"items":[{"quantity":0}]}""";
        using var thrown = await PostAsync(fixture.Client, $"/orders?explain={explain}", json);
        using var returned = await PostAsync(fixture.GatewayClient, $"/direct-results/orders?explain={explain}", json);

        foreach (var response in new[] { thrown, returned })
        {
            var body = await ReadProblemAsync(response, HttpStatusCode.UnprocessableEntity);
            AssertProblemContext(response, body, ValidationType, "Unprocessable Entity", CorrelationId);
            Members(body).Should().BeEquivalentTo(explain ? [.. RegularMembers, "errors", "detail"] : [.. RegularMembers, "errors"]);
            if (explain)
                body.GetProperty("detail").GetString().Should().Be("The order has no purchasable items.");

            var errors = body.GetProperty("errors");
            errors.ValueKind.Should().Be(JsonValueKind.Array);
            errors.GetArrayLength().Should().Be(3);
            AssertIssue(errors[0], "#/items/0/quantity", "Quantity", "out_of_range", "Quantity must be at least 1.");
            AssertIssue(errors[1], "#/items/0/quantity", "Quantity", "not_in_pack", "Quantity must match the pack size.");
            AssertIssue(errors[2], null, "Order", "empty_selection", "Select at least one available item.");
        }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"items":[{"quantity":"invalid"}]}""")]
    public async Task Malformed_json_and_binding_errors_return_regular_problem_details(string json)
    {
        using var minimal = await PostAsync(fixture.Client, "/orders", json);
        using var mvc = await PostAsync(fixture.GatewayClient, "/direct-results/orders", json);

        foreach (var response in new[] { minimal, mvc })
        {
            var body = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertProblemContext(response, body, BadRequestType, "Bad Request", CorrelationId);
            Members(body).Should().BeEquivalentTo(RegularMembers);
        }
    }

    [Fact]
    public async Task App_supplied_problem_occurrence_uri_is_not_replaced()
    {
        using var response = await GetAsync("/app-problem", CorrelationId);
        var body = await ReadProblemAsync(response, HttpStatusCode.Conflict);

        body.GetProperty("instance").GetString().Should().Be(ApiFixture.AppProblemInstance);
        body.GetProperty("correlationId").GetString().Should().Be(CorrelationId);
    }

    [Fact]
    public async Task Unexpected_exception_returns_generic_500_in_production()
    {
        using var response = await GetAsync("/unexpected");
        var body = await ReadProblemAsync(response, HttpStatusCode.InternalServerError);

        AssertProblemContext(response, body, InternalServerErrorType, "Internal Server Error");
        Members(body).Should().BeEquivalentTo(RegularMembers);
        body.GetRawText().Should().NotContain(ApiFixture.UnexpectedExceptionMessage)
            .And.NotContain(nameof(InvalidOperationException));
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

    private static string AssertProblemContext(HttpResponseMessage response, JsonElement body, string type, string title,
        string? expectedCorrelationId = null)
    {
        body.GetProperty("type").GetString().Should().Be(type);
        body.GetProperty("title").GetString().Should().Be(title);
        var instance = body.GetProperty("instance").GetString()!;
        instance.Should().StartWith("urn:uuid:");
        Guid.TryParseExact(instance["urn:uuid:".Length..], "D", out _).Should().BeTrue();
        body.GetProperty("requestId").GetString().Should().NotBeNullOrWhiteSpace();
        body.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        var correlationId = response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which;
        body.GetProperty("correlationId").GetString().Should().Be(correlationId);
        if (expectedCorrelationId is not null)
            correlationId.Should().Be(expectedCorrelationId);
        else
            Guid.TryParse(correlationId, out _).Should().BeTrue();
        return instance;
    }

    private static void AssertIssue(JsonElement issue, string? pointer, string title, string code, string detail)
    {
        Members(issue).Should().BeEquivalentTo(pointer is null ? ["title", "code", "detail"] : ["pointer", "title", "code", "detail"]);
        if (pointer is not null)
            issue.GetProperty("pointer").GetString().Should().Be(pointer);
        issue.GetProperty("title").GetString().Should().Be(title);
        issue.GetProperty("code").GetString().Should().Be(code);
        issue.GetProperty("detail").GetString().Should().Be(detail);
    }

    private static IEnumerable<string> Members(JsonElement element) => element.EnumerateObject().Select(property => property.Name);

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/problem+json");
        request.Headers.Add("X-Correlation-Id", CorrelationId);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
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
