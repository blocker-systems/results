using BlockerSystems.Results.Exceptions;
using Bogus;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class ProblemExceptionTests
{
    [Fact]
    public void Exception_preserves_its_error_code_and_message()
    {
        var faker = new Faker { Random = new Randomizer(42) };
        var code = faker.Random.AlphaNumeric(12);
        var message = faker.Lorem.Sentence();

        var exception = new ProblemException(code, message);

        exception.Error.Should().Be(code);
        exception.Message.Should().Be(message);
    }
}
