using System.ComponentModel;
using MediatR;
using ModelContextProtocol.Server;
using StockIndicators.Application.AgentAccess.GetInstanceStatus;
using StockIndicators.Application.AgentAccess.RestartInstance;
using StockIndicators.Contracts.AgentAccess;
using StockIndicators.Internal;

namespace StockIndicators.Mcp.Tools;

/// <summary>
/// The installation itself: what it is, what it still needs, and the one thing an agent cannot do
/// from the outside.
/// </summary>
[McpServerToolType]
public static class InstanceTools
{
  [McpServerTool(Name = AgentToolSurface.InstanceStatus, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.InstanceStatusSummary)]
  public static async Task<AgentStatusDto> Status(
    AgentCaller caller,
    IMediator mediator,
    CancellationToken cancellationToken)
  {
    var status = await mediator.Send(new GetAgentStatusQuery(caller.UserId), cancellationToken);

    // Which build is answering is the process's own knowledge, not the data's (see AppVersion)
    return status with { Version = AppVersion.Version, Commit = AppVersion.Commit };
  }

  [McpServerTool(Name = AgentToolSurface.InstanceRestart, Destructive = true)]
  [Description(AgentToolSurface.InstanceRestartSummary)]
  public static async Task<InstanceRestartResult> Restart(
    AgentCaller caller,
    IMediator mediator,
    [Description("Must be true: this is the confirmation that the human agreed to the process stopping.")]
    bool confirm,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.InstanceRestart);

    return await mediator.Send(new RestartInstanceCommand(confirm), cancellationToken);
  }
}
