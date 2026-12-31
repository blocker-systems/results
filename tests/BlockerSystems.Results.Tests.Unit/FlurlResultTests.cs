using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Bogus;
using FluentAssertions;
using Flurl.Http;
using NSubstitute;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class FlurlResultTests
{
    [Fact]
    public async Task Flurl_response_reads_json_without_taking_ownership()
    {
        var faker = new Faker { Random = new Randomizer(42) };
        var profile = new Profile(faker.Name.FullName());
        using var message = new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(profile) };
        var response = Substitute.For<IFlurlResponse>();
        response.ResponseMessage.Returns(message);

        var result = await response.ToResultAsync<Profile>(TestContext.Current.CancellationToken);

        (result is Profile value ? value : null).Should().Be(profile);
        response.DidNotReceive().Dispose();
    }

    [Fact]
    public async Task Non_generic_response_overload_handles_no_content()
    {
        using var message = new HttpResponseMessage(HttpStatusCode.NoContent);
        var response = Substitute.For<IFlurlResponse>();
        response.ResponseMessage.Returns(message);

        var result = await response.ToResultAsync(TestContext.Current.CancellationToken);

        (result is HttpStatusCode status ? status : (HttpStatusCode?)null).Should().Be(HttpStatusCode.NoContent);
        response.DidNotReceive().Dispose();
    }

    [Fact]
    public async Task Non_generic_exception_overload_reads_and_disposes_the_failed_response()
    {
        using var message = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"detail":"Request is invalid."}""", Encoding.UTF8, "application/problem+json")
        };
        var response = Substitute.For<IFlurlResponse>();
        response.ResponseMessage.Returns(message);
        var error = new FlurlHttpException(new FlurlCall { Response = response }, "Request failed.", null);

        var result = await error.ToResultAsync(TestContext.Current.CancellationToken);

        var problem = (result is UpstreamProblem failure ? failure : null).Should().BeOfType<UpstreamProblem>().Which;
        problem.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var detail = problem.ProblemDetails?.Detail;
        detail.Should().Be("Request is invalid.");
        response.Received(1).Dispose();
    }

    [Fact]
    public async Task A_timeout_with_no_response_rethrows_the_original_exception()
    {
        var error = new FlurlHttpTimeoutException(null, new TimeoutException());
        Func<Task> convert = () => error.ToResultAsync<Profile>(TestContext.Current.CancellationToken);

        var thrown = await convert.Should().ThrowAsync<FlurlHttpTimeoutException>();

        thrown.Which.Should().BeSameAs(error);
    }

    [Fact]
    public async Task A_flurl_parse_error_on_a_successful_response_is_not_an_http_failure()
    {
        using var message = new HttpResponseMessage(HttpStatusCode.OK);
        var response = Substitute.For<IFlurlResponse>();
        response.ResponseMessage.Returns(message);
        const string url = "https://example.test/profile";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        var call = new FlurlCall
        {
            Request = new FlurlRequest(url),
            HttpRequestMessage = request,
            Response = response
        };
        var error = new FlurlParsingException(call, "JSON", new JsonException());
        Func<Task> convert = () => error.ToResultAsync<Profile>(TestContext.Current.CancellationToken);

        var thrown = await convert.Should().ThrowAsync<FlurlParsingException>();

        thrown.Which.Should().BeSameAs(error);
        response.DidNotReceive().Dispose();
    }

    public sealed record Profile(string Name);
}
