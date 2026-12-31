using BlockerSystems.Results.Exceptions;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class ProblemExceptionTests
{
    [Fact]
    public void Exception_preserves_its_error_code_and_message()
    {
        var exception = new ProblemException("invalid_request", "Request is invalid.");

        Assert.Equal("invalid_request", exception.Error);
        Assert.Equal("Request is invalid.", exception.Message);
    }
}
