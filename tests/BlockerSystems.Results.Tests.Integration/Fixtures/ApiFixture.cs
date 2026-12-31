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
    public const string ClientExceptionMessage = "Private client exception detail";
    public const string UpstreamCorrelationId = "upstream-test-id";
    internal const string AppProblemInstance = "/problems/app-defined-occurrence";
    internal static IReadOnlyList<ProblemErrorDetail> OrderErrors { get; } =
    [
        new("out_of_range", "Quantity", "Quantity must be at least 1.", "#/items/0/quantity"),
        new("not_in_pack", "Quantity", "Quantity must match the pack size.", "#/items/0/quantity"),
        new("empty_selection", "Order", "Select at least one available item.")
    ];
    private WebApplication? _app;
    private WebApplication? _middle;
    private WebApplication? _gateway;
    private HttpClient? _client;
    private HttpClient? _middleClient;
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
        app.MapGet("/bad-request", IResult () => throw new ProblemException("invalid_request", ClientExceptionMessage));
        app.MapGet("/validation", IResult () => throw new ValidationProblemException(OrderErrors));
        app.MapGet("/foreign-validation", () => TypedResults.Problem(statusCode: 422, extensions:
            new Dictionary<string, object?> { ["errors"] = new { quantity = new[] { "Private downstream detail" } } }));
        app.MapPost("/orders", IResult (OrderInput input, bool? explain) =>
        {
            if (input.Items[0].Quantity < 1)
                throw new ValidationProblemException(OrderErrors, explain is true ? "The order has no purchasable items." : null);
            return TypedResults.Ok(input);
        });
        app.MapGet("/unexpected", IResult () => throw new InvalidOperationException(UnexpectedExceptionMessage));
        app.MapGet("/app-problem", () => TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict, instance: AppProblemInstance));
        app.MapGet("/upstream-failure", () => TypedResults.Problem(
            statusCode: StatusCodes.Status500InternalServerError, detail: UnexpectedExceptionMessage));

        var cancellationToken = TestContext.Current.CancellationToken;
        await app.StartAsync(cancellationToken);
        _client = app.GetTestClient();

        _middle = CreateApp();
        _middle.MapGet("/relay-validation", (CancellationToken ct) => RelayValidationAsync(Client, "validation", ct));
        await _middle.StartAsync(cancellationToken);
        var middleClient = _middleClient = _middle.GetTestClient();

        var gateway = CreateApp(builder =>
        {
            builder.Services.AddControllers().AddApplicationPart(typeof(DirectResultsController).Assembly);
            builder.Services.AddHttpClient("downstream", client => client.BaseAddress = Client.BaseAddress)
                .ConfigurePrimaryHttpMessageHandler(() => app.GetTestServer().CreateHandler());
        });
        _gateway = gateway;
        gateway.MapControllers();
        gateway.MapGet("/forward/{endpoint}", async Task<IResult> (string endpoint, CancellationToken ct) =>
            await CallDownstreamAsync(Client, endpoint, ct));
        gateway.MapGet("/relay-validation", (CancellationToken ct) => RelayValidationAsync(Client, "validation", ct));
        gateway.MapGet("/relay-validation-via-middle", (CancellationToken ct) =>
            RelayValidationAsync(middleClient, "relay-validation", ct));
        gateway.MapGet("/relay-foreign-validation", (CancellationToken ct) =>
            RelayValidationAsync(Client, "foreign-validation", ct));
        gateway.MapGet("/trusted-validation-status", async Task<IResult> (CancellationToken ct) =>
        {
            var result = await CallDownstreamAsync(Client, "validation", ct);
            return result is UpstreamProblem problem ? problem.ToProblemResult(forwardClientErrors: true) : result;
        });
        await gateway.StartAsync(cancellationToken);
        _gatewayClient = gateway.GetTestClient();
    }

    private static async Task<IResult> RelayValidationAsync(HttpClient client, string endpoint, CancellationToken ct)
    {
        var result = await CallDownstreamAsync(client, endpoint, ct);
        return result is UpstreamProblem problem && problem.TryGetValidationProblem(out var validation) ? validation : result;
    }

    private static async Task<Result<HttpStatusCode>> CallDownstreamAsync(HttpClient client, string endpoint, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.Accept.ParseAdd("application/problem+json");
        request.Headers.Add("X-Correlation-Id", UpstreamCorrelationId);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        return await response.ToResultAsync(ct);
    }

    public sealed record OrderInput(List<OrderItemInput> Items);
    public sealed record OrderItemInput(int Quantity);

    private static WebApplication CreateApp(Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        builder.Services.AddResults();
        configure?.Invoke(builder);
        var app = builder.Build();
        app.UseResults();
        return app;
    }

    public async ValueTask DisposeAsync()
    {
        _gatewayClient?.Dispose();
        if (_gateway is not null)
            await _gateway.DisposeAsync();
        _middleClient?.Dispose();
        if (_middle is not null)
            await _middle.DisposeAsync();
        _client?.Dispose();
        if (_app is not null)
            await _app.DisposeAsync();
    }
}
