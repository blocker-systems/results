using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BlockerSystems.Results.Errors;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class FrameworkProblemDetailsTests
{
    [Theory]
    [InlineData("/minimal", "{")]
    [InlineData("/minimal", """{"quantity":"invalid"}""")]
    [InlineData("/framework-mvc/input", "{")]
    [InlineData("/framework-mvc/input", """{"quantity":"invalid"}""")]
    public async Task Invalid_json_uses_the_regular_400_contract(string path, string json)
    {
        await using var app = await StartAppAsync();
        using var client = app.GetTestClient();
        using var response = await SendAsync(client, path, json: json);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Bad Request");
    }

    [Theory]
    [InlineData("/minimal-query?quantity=invalid", HttpStatusCode.BadRequest, "Bad Request")]
    [InlineData("/framework-mvc/query?quantity=invalid", HttpStatusCode.BadRequest, "Bad Request")]
    [InlineData("/unmatched", HttpStatusCode.NotFound, "Not Found")]
    [InlineData("/framework-mvc/missing", HttpStatusCode.NotFound, "Not Found")]
    [InlineData("/unavailable", HttpStatusCode.ServiceUnavailable, "Service Unavailable")]
    public async Task Status_only_responses_use_the_regular_contract(string path, HttpStatusCode status, string title)
    {
        await using var app = await StartAppAsync();
        using var client = app.GetTestClient();
        using var response = await SendAsync(client, path);

        await AssertProblemAsync(response, status, title);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized, "Unauthorized", "WWW-Authenticate", "FrameworkTest")]
    [InlineData(true, HttpStatusCode.Forbidden, "Forbidden", "X-Authorization-Result", "forbidden")]
    public async Task Authorization_errors_keep_their_headers(bool authenticated, HttpStatusCode status, string title,
        string header, string value)
    {
        await using var app = await StartAppAsync();
        using var client = app.GetTestClient();
        if (authenticated)
            client.DefaultRequestHeaders.Add("X-Test-Authenticated", "true");
        using var response = await SendAsync(client, "/restricted");

        await AssertProblemAsync(response, status, title);
        response.Headers.GetValues(header).Should().ContainSingle().Which.Should().Be(value);
    }

    [Fact]
    public async Task Method_not_allowed_preserves_allow_header()
    {
        await using var app = await StartAppAsync();
        using var client = app.GetTestClient();
        using var response = await SendAsync(client, "/minimal");

        await AssertProblemAsync(response, HttpStatusCode.MethodNotAllowed, "Method Not Allowed");
        response.Content.Headers.Allow.Should().ContainSingle().Which.Should().Be("POST");
    }

    [Theory]
    [InlineData("/unmatched", HttpStatusCode.NotFound, "text/html", null)]
    [InlineData("/framework-mvc/missing", HttpStatusCode.NotFound, "application/xml", null)]
    [InlineData("/framework-mvc/query?quantity=invalid", HttpStatusCode.BadRequest, "text/html", null)]
    [InlineData("/unmatched", HttpStatusCode.NotFound, "application/*", "Not Found")]
    [InlineData("/unmatched", HttpStatusCode.NotFound, "application/json", "Not Found")]
    public async Task Framework_errors_follow_normal_problem_details_negotiation(string path, HttpStatusCode status,
        string accept, string? title)
    {
        await using var app = await StartAppAsync();
        using var client = app.GetTestClient();
        using var response = await SendAsync(client, path, accept);

        response.StatusCode.Should().Be(status);
        if (title is null)
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
        else
            await AssertProblemAsync(response, status, title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Native_json_binding_passes_only_regular_problem_to_writers_and_does_not_retry(bool hostRegistersFirst)
    {
        var writer = new DecliningProblemDetailsWriter();
        await using var app = await StartAppAsync(hostRegistersFirst, services => services.AddSingleton<IProblemDetailsWriter>(writer));
        using var client = app.GetTestClient();
        using var invalid = await SendAsync(client, "/minimal", accept: "text/html", json: "{");
        var ct = TestContext.Current.CancellationToken;

        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await invalid.Content.ReadAsStringAsync(ct)).Should().BeEmpty();
        var context = writer.Attempts.Should().ContainSingle().Which;
        context.ProblemDetails.Should().BeOfType<ProblemDetails>().Which.Status.Should().Be(400);
        context.Exception.Should().BeNull();

        using var missing = await SendAsync(client, "/framework-mvc/missing", accept: "text/html");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await missing.Content.ReadAsStringAsync(ct)).Should().BeEmpty();
        writer.Attempts.Should().HaveCount(2);
    }

    [Fact]
    public async Task Binding_configured_to_throw_keeps_its_status_and_regular_contract()
    {
        await using var app = await StartAppAsync(configure: services =>
            services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true));
        using var client = app.GetTestClient();
        using var invalidJson = await SendAsync(client, "/minimal", json: "{");
        await AssertProblemAsync(invalidJson, HttpStatusCode.BadRequest, "Bad Request");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/minimal")
        {
            Content = new StringContent("invalid content type", Encoding.UTF8, "text/plain")
        };
        using var wrongType = await client.SendAsync(request, TestContext.Current.CancellationToken);
        await AssertProblemAsync(wrongType, HttpStatusCode.UnsupportedMediaType, "Unsupported Media Type");
    }

    [Theory]
    [InlineData("/unmatched", HttpStatusCode.NotFound)]
    [InlineData("/local-problem", HttpStatusCode.Conflict)]
    [InlineData("/framework-mvc/query?quantity=invalid", HttpStatusCode.BadRequest)]
    public async Task Declining_problem_details_service_is_called_once_and_leaves_status_unchanged(
        string path, HttpStatusCode status)
    {
        var service = new DecliningProblemDetailsService();
        await using var app = await StartAppAsync(configure: services => services.AddSingleton<IProblemDetailsService>(service));
        using var client = app.GetTestClient();
        using var response = await SendAsync(client, path);

        response.StatusCode.Should().Be(status);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
        service.StatusCodes.Should().ContainSingle().Which.Should().Be((int)status);
    }

    [Theory]
    [InlineData("/explicit", HttpStatusCode.BadRequest, "explicit body")]
    [InlineData("/framework-mvc/explicit", HttpStatusCode.BadRequest, "{\"message\":\"explicit body\"}")]
    [InlineData("/success", HttpStatusCode.OK, "success")]
    [InlineData("/no-content", HttpStatusCode.NoContent, "")]
    public async Task Explicit_bodies_and_successes_are_not_replaced(string path, HttpStatusCode status, string body)
    {
        await using var app = await StartAppAsync();
        using var client = app.GetTestClient();
        using var response = await SendAsync(client, path, accept: "application/json");

        response.StatusCode.Should().Be(status);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Be(body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Host_mvc_error_factories_are_preserved(bool hostRegistersFirst)
    {
        await using var app = await StartAppAsync(hostRegistersFirst, services =>
        {
            services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = _ =>
                new UnprocessableEntityObjectResult(new { message = "host binding error" }));
            services.AddSingleton<IClientErrorFactory, HostClientErrorFactory>();
        });
        using var client = app.GetTestClient();
        var ct = TestContext.Current.CancellationToken;
        using var invalid = await SendAsync(client, "/framework-mvc/input", accept: "application/json", json: "{");
        using var missing = await SendAsync(client, "/framework-mvc/missing", accept: "application/json");

        invalid.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await invalid.Content.ReadAsStringAsync(ct)).Should().Be("{\"message\":\"host binding error\"}");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await missing.Content.ReadAsStringAsync(ct)).Should().Be("{\"message\":\"host client error\"}");
    }

    private static async Task<WebApplication> StartAppAsync(bool hostRegistersFirst = false,
        Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        if (!hostRegistersFirst)
            builder.Services.AddResults();
        builder.Services.AddControllers().AddApplicationPart(typeof(FrameworkErrorController).Assembly);
        configure?.Invoke(builder.Services);
        if (hostRegistersFirst)
            builder.Services.AddResults();
        builder.Services.AddAuthentication("FrameworkTest")
            .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("FrameworkTest", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("admin", policy => policy.RequireRole("admin")));

        var app = builder.Build();
        app.UseResults();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapPost("/minimal", (FrameworkInput input) => input);
        app.MapGet("/minimal-query", (int quantity) => quantity);
        app.MapGet("/restricted", () => "unreachable").RequireAuthorization("admin");
        app.MapGet("/unavailable", () => TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable));
        app.MapGet("/local-problem", () => new ConflictError());
        app.MapGet("/explicit", () => TypedResults.Text("explicit body", statusCode: StatusCodes.Status400BadRequest));
        app.MapGet("/success", () => "success");
        app.MapGet("/no-content", () => TypedResults.NoContent());
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path,
        string accept = "application/problem+json", string? json = null)
    {
        using var request = new HttpRequestMessage(json is null ? HttpMethod.Get : HttpMethod.Post, path);
        request.Headers.Accept.ParseAdd(accept);
        if (json is not null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string title)
    {
        response.StatusCode.Should().Be(status);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var body = json.RootElement;
        body.EnumerateObject().Select(member => member.Name).Should().BeEquivalentTo(
            ["type", "title", "status", "instance", "requestId", "traceId", "correlationId"]);
        body.GetProperty("status").GetInt32().Should().Be((int)status);
        body.GetProperty("title").GetString().Should().Be(title);
        body.GetProperty("type").GetString().Should().NotBeNullOrWhiteSpace();
        body.GetProperty("instance").GetString().Should().MatchRegex(@"^urn:uuid:[\da-f-]{36}$");
        body.GetProperty("requestId").GetString().Should().NotBeNullOrWhiteSpace();
        body.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        body.GetProperty("correlationId").GetString().Should().Be(response.Headers.GetValues("X-Correlation-Id").Single());
    }

    private sealed class DecliningProblemDetailsService : IProblemDetailsService
    {
        public List<int> StatusCodes { get; } = [];

        public ValueTask WriteAsync(ProblemDetailsContext context) => throw new NotSupportedException();

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            StatusCodes.Add(context.HttpContext.Response.StatusCode);
            return ValueTask.FromResult(false);
        }
    }

    private sealed class DecliningProblemDetailsWriter : IProblemDetailsWriter
    {
        public List<ProblemDetailsContext> Attempts { get; } = [];

        public bool CanWrite(ProblemDetailsContext context)
        {
            Attempts.Add(context);
            return false;
        }

        public ValueTask WriteAsync(ProblemDetailsContext context) => throw new NotSupportedException();
    }

    private sealed class HostClientErrorFactory : IClientErrorFactory
    {
        public IActionResult GetClientError(ActionContext actionContext, IClientErrorActionResult clientError)
            => new NotFoundObjectResult(new { message = "host client error" });
    }

    private sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(Request.Headers.ContainsKey("X-Test-Authenticated")
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(Scheme.Name)), Scheme.Name))
                : AuthenticateResult.NoResult());

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.Headers.WWWAuthenticate = Scheme.Name;
            return base.HandleChallengeAsync(properties);
        }

        protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.Headers["X-Authorization-Result"] = "forbidden";
            return base.HandleForbiddenAsync(properties);
        }
    }
}

[ApiController]
[Route("framework-mvc")]
public sealed class FrameworkErrorController : ControllerBase
{
    [HttpPost("input")]
    public FrameworkInput ReadInput(FrameworkInput input) => input;

    [HttpGet("query")]
    public int ReadQuery(int quantity) => quantity;

    [HttpGet("missing")]
    public IActionResult Missing() => NotFound();

    [HttpGet("explicit")]
    public IActionResult Explicit() => BadRequest(new { message = "explicit body" });
}

public sealed record FrameworkInput(int Quantity);
