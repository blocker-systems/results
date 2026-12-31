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

    public sealed record Image(string Name);
}
