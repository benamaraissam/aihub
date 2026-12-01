using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Controllers;

/// <summary>Categories, tags and the store's naming defaults.</summary>
[ApiController]
[Route("api")]
[Tags("catalog")]
[AllowAnonymous]
public sealed class CatalogController(ICatalogService catalog, IOptions<StoreOptions> store) : ControllerBase
{
    /// <summary>All categories with the number of approved servers and skills in each.</summary>
    [HttpGet("categories")]
    public Task<IReadOnlyList<CategoryDto>> Categories(CancellationToken cancellationToken) => catalog.CategoriesAsync(cancellationToken);

    /// <summary>The 50 most used tags across approved servers and skills.</summary>
    [HttpGet("tags")]
    public Task<IReadOnlyList<TagCountDto>> Tags(CancellationToken cancellationToken) => catalog.TagsAsync(cancellationToken);

    /// <summary>Store name and organization; new MCP servers are suggested as <c>{server_namespace}/&lt;slug&gt;</c>.</summary>
    [HttpGet("store")]
    public StoreInfoDto Store() => new(store.Value.AppName, store.Value.OrganizationLabel, store.Value.ServerNamespace);
}
