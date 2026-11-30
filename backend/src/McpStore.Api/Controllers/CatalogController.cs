using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>Categories and tags.</summary>
[ApiController]
[Route("api")]
[Tags("catalog")]
[AllowAnonymous]
public sealed class CatalogController(ICatalogService catalog) : ControllerBase
{
    /// <summary>All categories with the number of approved servers and skills in each.</summary>
    [HttpGet("categories")]
    public Task<IReadOnlyList<CategoryDto>> Categories(CancellationToken cancellationToken) => catalog.CategoriesAsync(cancellationToken);

    /// <summary>The 50 most used tags across approved servers and skills.</summary>
    [HttpGet("tags")]
    public Task<IReadOnlyList<TagCountDto>> Tags(CancellationToken cancellationToken) => catalog.TagsAsync(cancellationToken);
}
