using BlockerSystems.Results.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BlockerSystems.Results.Tests.Integration.Fixtures;

[ApiController]
[Route("direct-results")]
public sealed class DirectResultsController(IHttpClientFactory clients) : ControllerBase
{
    [HttpGet("{endpoint}")]
    public async Task<IResult> Index(string endpoint, CancellationToken ct)
    {
        using var client = clients.CreateClient("downstream");
        using var response = await client.GetAsync(endpoint, ct);
        var result = await response.ToResultAsync<List<Image>>(ct);
        return result;
    }

    [HttpPost("orders")]
    public IResult CreateOrder(ApiFixture.OrderInput input, bool? explain)
        => SaveOrder(input, explain).ToCreatedResult("/orders/1");

    private static Result<ApiFixture.OrderInput> SaveOrder(ApiFixture.OrderInput input, bool? explain)
    {
        if (input.Items[0].Quantity < 1)
            return new ValidationProblem(ApiFixture.OrderErrors, explain is true ? "The order has no purchasable items." : null);
        return input;
    }

    [HttpGet("local/{status:int}")]
    public IResult Local(int status) => FindImage(status);

    [HttpGet("missing")]
    public IResult Missing() => new NotFoundError();

    [HttpPost("images/{status:int}")]
    public IResult CreateImage(int status)
        => FindImage(status).ToCreatedResult(image => $"/images/{image.Name}");

    [HttpDelete("images/{status:int}")]
    public IResult DeleteImage(int status) => FindImage(status).ToNoContentResult();

    [HttpDelete("downstream/{endpoint}")]
    public async Task<IResult> DeleteDownstream(string endpoint, CancellationToken ct)
    {
        using var client = clients.CreateClient("downstream");
        using var response = await client.GetAsync(endpoint, ct);
        var result = await response.ToResultAsync(ct);
        return result.ToNoContentResult();
    }

    private static Result<Image> FindImage(int status) => status switch
    {
        400 => new BadRequestError(),
        401 => new UnauthorizedError(),
        403 => new ForbiddenError(),
        404 => new NotFoundError(),
        409 => new ConflictError("An image with this name already exists."),
        410 => new CustomError(410),
        418 => new CustomError(418, "Try the other endpoint.", "Wrong endpoint", "https://example.com/problems/wrong-endpoint"),
        500 => new InternalServerError(),
        _ => new Image("cover")
    };

    public sealed record Image(string Name);
}
