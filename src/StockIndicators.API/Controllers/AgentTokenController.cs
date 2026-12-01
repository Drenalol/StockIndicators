using MediatR;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockIndicators.Application.AgentAccess.CreateAgentToken;
using StockIndicators.Application.AgentAccess.GetAgentTokens;
using StockIndicators.Application.AgentAccess.RevokeAgentToken;
using StockIndicators.Contracts.AgentAccess;

namespace StockIndicators.Controllers;

/// <summary>
/// The credentials an AI agent or a script dials this installation with: what the settings page
/// lists, creates and revokes. The token itself is handed back once, at creation - what a later
/// read carries is a hint, because the database keeps only a digest.
/// <para>
/// Reachable with the session cookie only, on purpose. A bearer token is a credential handed to
/// something that runs unattended, and letting it mint or revoke credentials of its own is how a
/// read-only agent becomes an administrator: issuing and taking away access stays a human act done
/// in a browser.
/// </para>
/// </summary>
[Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
[ApiController]
[Route("api/agent-token")]
public class AgentTokenController : ControllerBase
{
  private readonly IMediator _mediator;

  public AgentTokenController(IMediator mediator) => _mediator = mediator;

  [HttpGet]
  public async Task<ActionResult<AgentAccessDto>> Get(CancellationToken cancellationToken) =>
    Ok(await _mediator.Send(new GetAgentTokensQuery(), cancellationToken));

  [HttpPost]
  public async Task<ActionResult<CreatedAgentTokenDto>> Create([FromBody] CreateAgentTokenRequest request, CancellationToken cancellationToken) =>
    Ok(await _mediator.Send(new CreateAgentTokenCommand(request.Name, request.ReadOnly), cancellationToken));

  [HttpDelete("{id}")]
  public async Task<IActionResult> Revoke(string id, CancellationToken cancellationToken)
  {
    await _mediator.Send(new RevokeAgentTokenCommand(id), cancellationToken);

    return NoContent();
  }
}
