using System.Net;
using BlockerSystems.Results.Common;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Bogus;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class HttpResponseResultTests
{
    [Fact]
    public void Payload_can_be_returned_implicitly()
    {
        var profile = CreateProfile();

        Result<Profile> result = profile;

        GetSuccess(result).Should().BeSameAs(profile);
    }

    [Fact]
    public async Task Upstream_problem_can_be_returned_implicitly()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadRequest);
        var problem = (await response.ReadUpstreamProblemAsync(TestContext.Current.CancellationToken))!;

        Result<Profile> result = problem;

        GetFailure(result).Should().BeSameAs(problem);
    }

    [Fact]
    public async Task Successful_json_becomes_a_typed_success_value()
    {
        var profile = CreateProfile();
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(profile) };

        var result = await response.ToResultAsync<Profile>(TestContext.Current.CancellationToken);

        GetSuccess(result).Should().Be(profile);
    }

    [Fact]
    public async Task Non_generic_overload_returns_the_status_for_no_content()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.NoContent);

        var result = await response.ToResultAsync(TestContext.Current.CancellationToken);

        GetSuccess(result).Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Error_response_is_read_as_a_problem_instead_of_a_success_payload()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
        {
            Content = new StringContent("""{"errors":{"name":["Name is required."]}}""", Encoding.UTF8,
                "application/problem+json")
        };

        var result = await response.ToResultAsync<Profile>(TestContext.Current.CancellationToken);

        var problem = GetFailure(result);
        problem.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        problem.ProblemDetails!.Extensions.Should().ContainKey("errors");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("not JSON")]
    public async Task Invalid_success_payload_is_not_mistaken_for_an_http_failure(string body)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        Func<Task> read = () => response.ToResultAsync<Profile>(TestContext.Current.CancellationToken);

        await read.Should().ThrowAsync<JsonException>();
    }

    private static T GetSuccess<T>(Result<T> result) where T : notnull => result switch
    {
        T value => value,
        UpstreamProblem problem => throw new InvalidOperationException($"Unexpected upstream status: {problem.StatusCode}."),
        ProblemError error => throw new InvalidOperationException($"Unexpected local status: {error.StatusCode}.")
    };

    private static UpstreamProblem GetFailure<T>(Result<T> result) where T : notnull => result switch
    {
        UpstreamProblem problem => problem,
        T or ProblemError => throw new InvalidOperationException("Expected an upstream HTTP failure.")
    };

    private static Profile CreateProfile()
    {
        var faker = new Faker { Random = new Randomizer(42) };
        return new Profile(faker.Name.FullName());
    }

    public sealed record Profile(string Name);
}
