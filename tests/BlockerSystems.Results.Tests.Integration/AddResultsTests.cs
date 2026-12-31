using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using BlockerSystems.Results.Exceptions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class AddResultsTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AddResults_preserves_host_problem_customization_and_adds_diagnostics(
        bool hostRegistersFirst, bool useAddProblemDetails)
    {
        const string instance = "/problems/host-occurrence";
        const string correlationId = "host-registration-test";
        var builder = CreateBuilder();
        var calls = 0;
        void Customize(ProblemDetailsOptions options) => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Instance = instance;
            context.ProblemDetails.Extensions["hostCalls"] = ++calls;
        };
        void RegisterHostCustomization()
        {
            if (useAddProblemDetails)
                builder.Services.AddProblemDetails(Customize);
            else
                builder.Services.Configure<ProblemDetailsOptions>(Customize);
        }

        if (hostRegistersFirst)
            RegisterHostCustomization();
        builder.Services.AddResults();
        if (!hostRegistersFirst)
            RegisterHostCustomization();

        await using var app = builder.Build();
        app.UseResults();
        app.MapGet("/problem", IResult () => throw new ProblemException("problem", "Private detail"));

        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/problem");
        request.Headers.Accept.ParseAdd("application/problem+json");
        request.Headers.Add("X-Correlation-Id", correlationId);
        using var response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which.Should().Be(correlationId);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var problem = body.RootElement;
        problem.GetProperty("instance").GetString().Should().Be(instance);
        problem.GetProperty("hostCalls").GetInt32().Should().Be(1);
        problem.GetProperty("requestId").GetString().Should().NotBeNullOrWhiteSpace();
        problem.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        problem.GetProperty("correlationId").GetString().Should().Be(correlationId);
    }

    [Fact]
    public async Task AddResults_does_not_change_host_json_options_for_unrelated_endpoints()
    {
        var builder = CreateBuilder();
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.ReferenceHandler = ReferenceHandler.Preserve;
            options.SerializerOptions.MaxDepth = 8;
        });
        builder.Services.AddResults();

        await using var app = builder.Build();
        app.UseResults();
        app.MapGet("/unrelated", () => new { State = HttpStatusCode.Accepted });

        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/unrelated", ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        body.RootElement.GetProperty("state").GetInt32().Should().Be((int)HttpStatusCode.Accepted);
        body.RootElement.GetProperty("$id").GetString().Should().Be("1");
        app.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions.MaxDepth.Should().Be(8);
    }

    [Fact]
    public async Task Returning_an_upstream_failure_without_AddResults_uses_a_generic_502()
    {
        await using var app = CreateBuilder().Build();
        app.MapGet("/upstream", async Task<IResult> (CancellationToken ct) =>
        {
            using var response = new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("""{"detail":"Private upstream detail"}""", System.Text.Encoding.UTF8,
                    "application/problem+json")
            };
            return await response.ToResultAsync(ct);
        });

        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/upstream", ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        body.RootElement.GetProperty("status").GetInt32().Should().Be(502);
        body.RootElement.TryGetProperty("detail", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("bad-request", HttpStatusCode.BadRequest)]
    [InlineData("validation", HttpStatusCode.UnprocessableEntity)]
    [InlineData("unexpected", HttpStatusCode.ServiceUnavailable)]
    public async Task Unsupported_accept_does_not_pass_known_exceptions_to_a_later_handler(
        string endpoint, HttpStatusCode expectedStatus)
    {
        var builder = CreateBuilder();
        builder.Services.AddResults();
        builder.Services.AddExceptionHandler<CatchAllHandler>();
        await using var app = builder.Build();
        app.UseResults();
        app.MapGet("/bad-request", IResult () => throw new ProblemException("bad_request", "Private detail"));
        app.MapGet("/validation", IResult () => throw new ValidationProblemException([
            new("required", "Name", "Supply a name.")
        ]));
        app.MapGet("/unexpected", IResult () => throw new InvalidOperationException());

        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/{endpoint}");
        request.Headers.Accept.ParseAdd("text/html");
        using var response = await client.SendAsync(request, ct);

        response.StatusCode.Should().Be(expectedStatus);
        (await response.Content.ReadAsStringAsync(ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_declined_validation_response_is_not_retried_as_a_regular_problem()
    {
        var builder = CreateBuilder();
        builder.Services.AddResults();
        var writer = new DecliningValidationWriter();
        builder.Services.AddSingleton<IProblemDetailsService>(writer);
        await using var app = builder.Build();
        app.UseResults();
        app.MapGet("/validation", () => new ValidationProblem([new("required", "Name", "Supply a name.")]));

        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/validation", ct);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync(ct)).Should().BeEmpty();
        writer.Attempts.Should().Be(1);
    }

    private sealed class DecliningValidationWriter : IProblemDetailsService
    {
        public int Attempts { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context) => throw new NotSupportedException();

        public async ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Attempts++;
            if (context.ProblemDetails.Extensions.ContainsKey("errors"))
                return false;

            await context.HttpContext.Response.WriteAsync("Unexpected regular problem");
            return true;
        }
    }

    private sealed class CatchAllHandler : IExceptionHandler
    {
        public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return ValueTask.FromResult(true);
        }
    }

    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        return builder;
    }
}
