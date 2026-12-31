using System.Net;
using BlockerSystems.Results.Errors;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class ResultTests
{
    [Fact]
    public void Try_get_value_returns_true_for_a_success_including_zero()
    {
        Result<int> result = 0;

        result.TryGetValue(out var value).Should().BeTrue();
        value.Should().Be(0);
    }

    [Fact]
    public void Try_get_value_returns_false_for_a_local_error()
    {
        var error = new NotFoundError();
        Result<string> result = error;

        result.TryGetValue(out var value).Should().BeFalse();
        value.Should().BeNull();
        result.ToCreatedResult(_ => throw new InvalidOperationException("Location is only needed on success."))
            .Should().BeSameAs(error);
    }

    [Fact]
    public async Task Try_get_value_returns_false_for_an_upstream_failure()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.UnprocessableEntity);
        var result = await response.ToResultAsync<object>(TestContext.Current.CancellationToken);

        result.TryGetValue(out var value).Should().BeFalse();
        value.Should().BeNull();
        result.ToCreatedResult(_ => throw new InvalidOperationException("Location is only needed on success."))
            .Should().BeAssignableTo<IStatusCodeHttpResult>().Which.StatusCode.Should().Be(502);
    }

    [Fact]
    public void A_broad_success_type_does_not_read_a_local_error_as_a_value()
    {
        var error = new NotFoundError();
        Result<object> result = error;

        result.TryGetValue(out _).Should().BeFalse();
        result.ToNoContentResult().Should().BeSameAs(error);
    }

    [Fact]
    public async Task An_uninitialized_result_is_not_a_success_and_cannot_write_a_response()
    {
        Result<int> result = default;

        result.TryGetValue(out var value).Should().BeFalse();
        value.Should().Be(0);
        var created = () => result.ToCreatedResult("/images/cover");
        var noContent = () => result.ToNoContentResult();
        var execute = () => ((IResult)result).ExecuteAsync(new DefaultHttpContext());
        created.Should().Throw<InvalidOperationException>().WithMessage("*uninitialized result*");
        noContent.Should().Throw<InvalidOperationException>().WithMessage("*uninitialized result*");
        await execute.Should().ThrowAsync<InvalidOperationException>().WithMessage("*uninitialized result*");
    }

    [Fact]
    public void Created_accepts_a_known_location()
    {
        Result<string> result = "cover";

        var created = result.ToCreatedResult("/images/cover").Should().BeOfType<Created<string>>().Which;
        created.Location.Should().Be("/images/cover");
        created.Value.Should().Be("cover");
    }
}
