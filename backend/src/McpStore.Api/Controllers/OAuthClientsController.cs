using McpStore.Api.Authentication;
using McpStore.Application.OAuth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>
/// Client applications of the store's OAuth authorization server (admin role required): review dynamically
/// registered clients, approve or block them, sign everyone out of one, or create a client by hand.
/// </summary>
[ApiController]
[Route("api/admin/oauth-clients")]
[Tags("admin")]
[Authorize(Policy = AuthSchemes.AdminPolicy)]
public sealed class OAuthClientsController(IOAuthClientAdminService clients) : ControllerBase
{
    /// <summary>Every client, pending ones first.</summary>
    [HttpGet]
    public Task<IReadOnlyList<OAuthClientDto>> List(CancellationToken cancellationToken) => clients.ListAsync(cancellationToken);

    /// <summary>Creates a client; a confidential client's secret is only returned in this response.</summary>
    [HttpPost]
    public async Task<ActionResult<OAuthClientCreatedDto>> Create(OAuthClientCreateRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await clients.CreateAsync(request, cancellationToken));

    /// <summary>Approves (<c>active</c>), blocks or unblocks a client.</summary>
    [HttpPut("{id:guid}/status")]
    public Task<OAuthClientDto> SetStatus(Guid id, OAuthClientStatusRequest request, CancellationToken cancellationToken) =>
        clients.SetStatusAsync(id, request.Status, cancellationToken);

    /// <summary>Signs every user out of the client (their refresh and access tokens stop working).</summary>
    [HttpPost("{id:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken) =>
        Ok(new { revoked = await clients.RevokeGrantsAsync(id, cancellationToken) });

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await clients.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
