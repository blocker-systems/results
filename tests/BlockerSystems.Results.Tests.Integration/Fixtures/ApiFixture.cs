using BlockerSystems.Results.Common;
using BlockerSystems.Results.Exceptions;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;

[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace BlockerSystems.Results.Tests.Integration.Fixtures;

public sealed class ApiFixture : IAsyncLifetime
{
    public const string UnexpectedExceptionMessage = "Private exception detail";
    private WebApplication? _app;
    private HttpClient? _client;

    public HttpClient Client => _client ?? throw new InvalidOperationException("The test host has not started.");

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        builder.Services.AddBlockerSystemsResults();

        var app = builder.Build();
        _app = app;
        app.UseBlockerSystemsResults();
        app.MapGet("/ok", () => TypedResults.Ok());
        app.MapGet("/bad-request", IResult () => throw new ProblemException("invalid_request", "Request is invalid."));
        app.MapGet("/validation", IResult () => throw new ValidationProblemException(
            new Dictionary<string, IEnumerable<ProblemErrorDetail>>
            {
                ["name"] = [new ProblemErrorDetail("required", "Name", "Name is required.")]
            }));
        app.MapGet("/unexpected", IResult () => throw new InvalidOperationException(UnexpectedExceptionMessage));

        await app.StartAsync(TestContext.Current.CancellationToken);
        _client = app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
            await _app.DisposeAsync();
    }
}
