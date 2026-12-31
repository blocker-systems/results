using System.Text.Json;
using System.Text.Json.Schema;
using BlockerSystems.Results.Tests.Integration.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace BlockerSystems.Results.Tests.Integration;

public sealed class ValidationProblemApiExplorerTests
{
    [Fact]
    public async Task Explicit_minimal_and_Mvc_declarations_describe_the_local_422_contract()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddResults();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddControllers().AddApplicationPart(typeof(ValidationMetadataController).Assembly);

        await using var app = builder.Build();
        app.UseResults();
        app.MapControllers();
        app.MapGet("/validation-metadata/minimal", () => new ValidationProblem(ApiFixture.OrderErrors))
            .ProducesValidationProblem();
        app.MapGet("/validation-metadata/undeclared", () => new ValidationProblem(ApiFixture.OrderErrors));
        var cancellationToken = TestContext.Current.CancellationToken;
        await app.StartAsync(cancellationToken);

        var descriptions = app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>()
            .ApiDescriptionGroups.Items.SelectMany(group => group.Items).ToArray();
        var undeclared = Assert.Single(descriptions, api => api.RelativePath == "validation-metadata/undeclared");
        Assert.DoesNotContain(undeclared.SupportedResponseTypes, response =>
            response.StatusCode == StatusCodes.Status422UnprocessableEntity);

        using var client = app.GetTestClient();
        foreach (var path in new[] { "validation-metadata/minimal", "validation-metadata/controller" })
        {
            var endpoint = Assert.Single(descriptions, api => api.RelativePath == path);
            var metadata = Assert.Single(endpoint.SupportedResponseTypes, response =>
                response.StatusCode == StatusCodes.Status422UnprocessableEntity);
            Assert.Equal(typeof(ValidationProblemResponse), metadata.Type);
            Assert.Equal("application/problem+json", Assert.Single(metadata.ApiResponseFormats).MediaType);

            var options = app.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
            var schema = options.GetJsonSchemaAsNode(metadata.Type!, new JsonSchemaExporterOptions
            {
                TreatNullObliviousAsNonNullable = true
            });
            var properties = schema["properties"]!.AsObject();
            Assert.Equal(["detail", "errors", "instance", "status", "title", "type"], properties.Select(p => p.Key).Order());
            Assert.Contains("errors", schema["required"]!.AsArray().Select(p => p!.GetValue<string>()));

            var errors = properties["errors"]!;
            Assert.Equal("array", errors["type"]!.GetValue<string>());
            var issue = errors["items"]!;
            Assert.Equal("object", issue["type"]!.GetValue<string>());
            var issueProperties = issue["properties"]!.AsObject();
            Assert.Equal(["code", "detail", "pointer", "title"], issueProperties.Select(p => p.Key).Order());
            Assert.Equal(["code", "detail", "title"], issue["required"]!.AsArray().Select(p => p!.GetValue<string>()).Order());
            Assert.Contains("string", issueProperties["pointer"]!["type"]!.AsArray().Select(p => p!.GetValue<string>()));

            using var response = await client.GetAsync(path, cancellationToken);
            Assert.Equal(metadata.StatusCode, (int)response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(ValidationProblem.TypeUri, body.RootElement.GetProperty("type").GetString());
        }
    }
}

[ApiController]
[Route("validation-metadata/controller")]
public sealed class ValidationMetadataController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ValidationProblemResponse), StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public IResult Get() => new ValidationProblem(ApiFixture.OrderErrors);
}
