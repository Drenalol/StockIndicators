using System.ComponentModel;
using MediatR;
using ModelContextProtocol.Server;
using StockIndicators.Application.Rules.CreateRule;
using StockIndicators.Application.Rules.DeleteRule;
using StockIndicators.Application.Rules.GetRules;
using StockIndicators.Application.Rules.UpdateRule;
using StockIndicators.Contracts.Rules;

namespace StockIndicators.Mcp.Tools;

/// <summary>
/// The condition trees: what a signal is, in the shape both this surface and the web API use.
/// </summary>
[McpServerToolType]
public static class RuleTools
{
  [McpServerTool(Name = AgentToolSurface.RulesList, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.RulesListSummary)]
  public static async Task<List<RuleDto>> List(
    AgentCaller caller,
    IMediator mediator,
    CancellationToken cancellationToken) =>
    await mediator.Send(new GetRulesQuery(caller.UserId), cancellationToken);

  [McpServerTool(Name = AgentToolSurface.RuleCreate, Destructive = false)]
  [Description(AgentToolSurface.RuleCreateSummary)]
  public static async Task<Guid> Create(
    AgentCaller caller,
    IMediator mediator,
    AgentRuleInput rule,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.RuleCreate);

    var request = rule.ToCreateRequest();

    return await mediator.Send(
      new CreateRuleCommand(caller.UserId, request.Name, request.When, request.ThenTrue, request.ThenFalse),
      cancellationToken);
  }

  [McpServerTool(Name = AgentToolSurface.RuleUpdate, Destructive = true)]
  [Description(AgentToolSurface.RuleUpdateSummary)]
  public static async Task Update(
    AgentCaller caller,
    IMediator mediator,
    [Description("Rule id, from rules_list or from the subscription's ruleId.")]
    Guid id,
    AgentRuleInput rule,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.RuleUpdate);

    var request = rule.ToCreateRequest();

    await mediator.Send(
      new UpdateRuleCommand(caller.UserId, id, request.Name, request.When, request.ThenTrue, request.ThenFalse),
      cancellationToken);
  }

  [McpServerTool(Name = AgentToolSurface.RuleDelete, Destructive = true)]
  [Description(AgentToolSurface.RuleDeleteSummary)]
  public static async Task Delete(
    AgentCaller caller,
    IMediator mediator,
    [Description("Rule id, from rules_list.")]
    Guid id,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.RuleDelete);

    await mediator.Send(new DeleteRuleCommand(caller.UserId, id), cancellationToken);
  }
}
