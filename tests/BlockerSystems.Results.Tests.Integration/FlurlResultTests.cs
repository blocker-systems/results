using System.Net;
using System.Text.Json;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using FluentAssertions;
using Flurl.Http;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class FlurlResultTests(ApiFixture fixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Flurl_response_and_exception_both_preserve_upstream_validation_errors(bool allowErrorStatus)
    {
        using var client = new FlurlClient(fixture.CreateDownstreamClient());
        var cancellationToken = TestContext.Current.CancellationToken;
        var request = client.Request("validation").WithHeader("Accept", "application/problem+json");
        Result<JsonElement> result;
        if (allowErrorStatus)
        {
            using var response = await request.AllowAnyHttpStatus().GetAsync(cancellationToken: cancellationToken);
            result = await response.ToResultAsync<JsonElement>(cancellationToken);
        }
        else
        {
            Func<Task> send = async () =>
            {
                using var unexpected = await request.GetAsync(cancellationToken: cancellationToken);
            };
            var failure = (await send.Should().ThrowAsync<FlurlHttpException>()).Which;
            result = await failure.ToResultAsync<JsonElement>(cancellationToken);
        }

        var problem = (result is UpstreamProblem error ? error : null).Should().BeOfType<UpstreamProblem>().Which;
        problem.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var document = problem.ProblemDetails.Should().BeOfType<Microsoft.AspNetCore.Mvc.ProblemDetails>().Which;
        var errors = document.Extensions["errors"].Should().BeOfType<JsonElement>().Which;
        errors.ValueKind.Should().Be(JsonValueKind.Array);
        var fieldError = errors[0];
        fieldError.GetProperty("pointer").GetString().Should().Be("#/items/0/quantity");
        fieldError.GetProperty("code").GetString().Should().Be("out_of_range");
        fieldError.GetProperty("detail").GetString().Should().Be("Quantity must be at least 1.");
    }
}
