using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockIndicators.Application.AgentAccess.GetInstanceStatus;
using StockIndicators.Application.AgentAccess.RestartInstance;
using StockIndicators.Contracts.AgentAccess;
using StockIndicators.Infrastructure.Processing;
using StockIndicators.Internal;

namespace StockIndicators.Controllers;

/// <summary>
/// The installation seen from the outside: what it still needs before it can alert, and the one
/// operation an agent cannot do for itself from the outside - start the new configuration.
/// <para>
/// This is the entry point the agent-facing documentation starts from (see web/public/agent-api.md):
/// one authorized GET that answers the questions a first contact with an unfamiliar instance asks, in
/// the order they have to be asked in.
/// </para>
/// </summary>
[Authorize]
[ApiController]
[Route("api/agent")]
public class AgentStatusController : ControllerBase
{
  private readonly IMediator _mediator;

  public AgentStatusController(IMediator mediator) => _mediator = mediator;

  [HttpGet("status")]
  public async Task<ActionResult<AgentStatusDto>> Status(CancellationToken cancellationToken)
  {
    var status = await _mediator.Send(new GetAgentStatusQuery(HttpContext.GetUserId()), cancellationToken);

    // Which build is answering is the process's own knowledge, not the data's (see AppVersion)
    return Ok(status with { Version = AppVersion.Version, Commit = AppVersion.Commit });
  }
}

/// <summary>
/// Restarts the application so stored provider configuration is applied. Reachable with an access
/// token, because "configure the providers and make it live" is one task and making the human do the
/// last step of it is how a self-hosted product ends up with a settings page full of rows waiting for
/// a restart nobody performs. What supervises the process afterwards is not this endpoint's business,
/// and its answer says so.
/// </summary>
[Authorize]
[ApiController]
[Route("api/system")]
public class SystemController : ControllerBase
{
  private readonly IMediator _mediator;

  public SystemController(IMediator mediator) => _mediator = mediator;

  [HttpPost("restart")]
  public async Task<ActionResult<InstanceRestartResult>> Restart([FromQuery] bool confirm, CancellationToken cancellationToken) =>
    Ok(await _mediator.Send(new RestartInstanceCommand(confirm), cancellationToken));
}
