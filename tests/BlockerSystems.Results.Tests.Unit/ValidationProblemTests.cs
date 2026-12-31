using BlockerSystems.Results.Common;
using BlockerSystems.Results.Errors;
using FluentAssertions;

namespace BlockerSystems.Results.Tests.Unit;

public sealed class ValidationProblemTests
{
    [Theory]
    [InlineData("#")]
    [InlineData("#/items/0/quantity")]
    [InlineData("#/a~1b/~0id")]
    [InlineData("#/display%20name")]
    [InlineData("#%2Fquantity")]
    [InlineData("#/%C3%A9")]
    [InlineData("#/%25FF")]
    [InlineData(null)]
    public void Issue_preserves_the_callers_public_pointer(string? pointer)
    {
        var issue = new ProblemErrorDetail("required", "Quantity", "Supply a quantity.", pointer);

        issue.Pointer.Should().Be(pointer);
    }

    [Theory]
    [InlineData("Quantity")]
    [InlineData("/quantity")]
    [InlineData("#quantity")]
    [InlineData("#/a~2b")]
    [InlineData("#/a~")]
    [InlineData("#/a#b")]
    [InlineData("#/a%")]
    [InlineData("#/display name")]
    [InlineData("#/é")]
    [InlineData("#/%FF")]
    [InlineData("#/%C0%AF")]
    public void Issue_rejects_non_fragment_or_mistyped_pointers(string pointer)
    {
        var create = () => new ProblemErrorDetail("required", "Quantity", "Supply a quantity.", pointer);

        create.Should().Throw<ArgumentException>().WithParameterName("pointer");
    }

    [Fact]
    public void Problem_snapshots_its_issues_and_requires_at_least_one()
    {
        var issue = new ProblemErrorDetail("required", "Quantity", "Supply a quantity.");
        var issues = new List<ProblemErrorDetail> { issue };
        var problem = new ValidationProblem(issues);
        issues.Clear();

        problem.Errors.Should().Equal(issue);
        var createEmpty = () => new ValidationProblem(issues);
        createEmpty.Should().Throw<ArgumentException>().WithParameterName("errors");
    }

    [Fact]
    public void Custom_error_reserves_422_for_validation_problems()
    {
        var create = () => new CustomError(422);

        create.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("statusCode");
    }

    [Fact]
    public void Problem_rejects_null_issues_at_runtime()
    {
        var create = () => new ValidationProblem([null!]);

        create.Should().Throw<ArgumentException>().WithParameterName("errors");
    }
}
