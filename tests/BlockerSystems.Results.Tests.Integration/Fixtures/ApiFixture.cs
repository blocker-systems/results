using System.Net;
using BlockerSystems.Results.Common;
using BlockerSystems.Results.Exceptions;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace BlockerSystems.Results.Tests.Integration.Fixtures;

public sealed class ApiFixture : IAsyncLifetime
{
    public const string UnexpectedExceptionMessage = "Private exception detail";
    public const string UpstreamCorrelationId = "upstream-test-id";
    private WebApplication? _app;
    private WebApplication? _gateway;
    private HttpClient? _client;
    private HttpClient? _gatewayClient;

    public HttpClient Client => _client ?? throw new InvalidOperationException("The test host has not started.");
    public HttpClient GatewayClient => _gatewayClient ?? throw new InvalidOperationException("The gateway has not started.");

    public HttpClient CreateDownstreamClient() => (_app ?? throw new InvalidOperationException("The test host has not started."))
        .GetTestClient();

    public async ValueTask InitializeAsync()
    {
        var app = CreateApp();
        _app = app;
        app.MapGet("/ok", () => TypedResults.Ok());
        app.MapGet("/images", () => TypedResults.Ok(new[] { new DirectResultsController.Image("cover") }));
        app.MapGet("/bad-request", IResult () => throw new ProblemException("invalid_request", "Request is invalid."));
        app.MapGet("/validation", IResult () => throw new ValidationProblemException(
            new Dictionary<string, IEnumerable<ProblemErrorDetail>>
            {
                ["name"] = [new ProblemErrorDetail("required", "Name", "Name is required.")]
            }));
        app.MapGet("/unexpected", IResult () => throw new InvalidOperationException(UnexpectedExceptionMessage));
        app.MapGet("/upstream-failure", () => TypedResults.Problem(
            statusCode: StatusCodes.Status500InternalServerError, detail: UnexpectedExceptionMessage));

        var cancellationToken = TestContext.Current.CancellationToken;
        await app.StartAsync(cancellationToken);
        _client = app.GetTestClient();

        var gateway = CreateApp(builder =>
        {
            builder.Services.AddControllers().AddApplicationPart(typeof(DirectResultsController).Assembly);
            builder.Services.AddHttpClient("downstream", client => client.BaseAddress = Client.BaseAddress)
                .ConfigurePrimaryHttpMessageHandler(() => app.GetTestServer().CreateHandler());
        });
        _gateway = gateway;
        gateway.MapControllers();
        gateway.MapGet("/forward/{endpoint}", async Task<IResult> (string endpoint, bool? trusted,
            CancellationToken requestAborted) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Accept.ParseAdd("application/problem+json");
            request.Headers.Add("X-Correlation-Id", UpstreamCorrelationId);
            using var response = await Client.SendAsync(request, requestAborted);
            var result = await response.ToResultAsync(requestAborted);
            return result switch
            {
                HttpStatusCode status => TypedResults.StatusCode((int)status),
                UpstreamProblem problem => problem.ToProblemResult(forwardClientErrors: trusted is true)
            };
        });
        await gateway.StartAsync(cancellationToken);
        _gatewayClient = gateway.GetTestClient();
    }

    private static WebApplication CreateApp(Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        builder.Services.AddResults();
        configure?.Invoke(builder);
        var app = builder.Build();
        app.UseBlockerSystemsResults();
        return app;
    }

    public async ValueTask DisposeAsync()
    {
        _gatewayClient?.Dispose();
        if (_gateway is not null)
            await _gateway.DisposeAsync();
        _client?.Dispose();
        if (_app is not null)
            await _app.DisposeAsync();
    }
}
