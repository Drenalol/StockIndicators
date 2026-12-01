using System.ComponentModel;
using MediatR;
using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Operations;
using ModelContextProtocol.Server;
using Newtonsoft.Json.Serialization;
using Newtonsoft.Json.Linq;
using StockIndicators.Application.Configuration.Validation;
using StockIndicators.Application.Instruments.GetInstruments;
using StockIndicators.Application.Subscriptions.CreateSubscription;
using StockIndicators.Application.Subscriptions.DeleteSubscription;
using StockIndicators.Application.Subscriptions.GetSubscriptionSnapshot;
using StockIndicators.Application.Subscriptions.GetSubscriptions;
using StockIndicators.Application.Subscriptions.GetTriggerHistory;
using StockIndicators.Application.Subscriptions.MarkSubscriptionRead;
using StockIndicators.Application.Subscriptions.PatchSubscription;
using StockIndicators.Application.Subscriptions.RefreshSubscriptionSnapshot;
using StockIndicators.Application.Subscriptions.SetSubscriptionActive;
using StockIndicators.Application.Subscriptions.GetSubscription;
using StockIndicators.Domain.Models.Notifications;

namespace StockIndicators.Mcp.Tools;

/// <summary>
/// The things the operator actually has: an instrument watched by a rule, delivering to their
/// channels, with the history of what it already said.
/// </summary>
[McpServerToolType]
public static class SubscriptionTools
{
  /// <summary>The cooldown the subscription form starts with, so "just create it" means the same thing here as in the browser.</summary>
  private const int DefaultCooldownSeconds = 3600;

  [McpServerTool(Name = AgentToolSurface.SubscriptionsList, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.SubscriptionsListSummary)]
  public static async Task<PaginatedResult<SubscriptionDto>> List(
    AgentCaller caller,
    IMediator mediator,
    [Description("Filter by ticker: \"aapl\". Omit it for every subscription.")]
    string? search = null,
    [Description("1-based page, newest subscriptions first.")]
    int page = 1,
    [Description("How many subscriptions to answer, 1..100.")]
    int pageSize = 20,
    CancellationToken cancellationToken = default) =>
    await mediator.Send(new GetSubscriptionsPageQuery(caller.UserId, search, page, pageSize), cancellationToken);

  [McpServerTool(Name = AgentToolSurface.SubscriptionCreate, Destructive = false)]
  [Description(AgentToolSurface.SubscriptionCreateSummary)]
  public static async Task<Guid> Create(
    AgentCaller caller,
    IMediator mediator,
    [Description("Instrument and rule to start watching; the instrument must come from instruments_search.")]
    AgentSubscriptionInput subscription,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.SubscriptionCreate);

    var request = subscription.Rule.ToCreateRequest();

    return await mediator.Send(
      new CreateSubscriptionCommand(
        caller.UserId,
        subscription.Ticker,
        subscription.Exchange,
        TimeSpan.FromSeconds(subscription.CooldownSeconds ?? DefaultCooldownSeconds),
        request,
        subscription.Outputs?.Select(ToOutputRequest).ToArray(),
        subscription.InstrumentSource is null
          ? null
          : new InstrumentIdentity(subscription.InstrumentSource, subscription.Exchange),
        subscription.IgnoreExtendedSessions),
      cancellationToken);
  }

  [McpServerTool(Name = AgentToolSurface.SubscriptionUpdate, Destructive = true)]
  [Description(AgentToolSurface.SubscriptionUpdateSummary)]
  public static async Task Update(
    AgentCaller caller,
    IMediator mediator,
    [Description("Subscription id, from subscriptions_list.")]
    Guid subscriptionId,
    [Description("Minimum seconds between two alerts of this subscription.")]
    int? cooldownSeconds = null,
    [Description("Replaces the whole list of alert outputs (the list is replaced, not merged, so send every output that must stay). Omit it to leave delivery alone.")]
    AgentOutputInput[]? outputs = null,
    [Description("Whether candles outside the main session (pre-market, after-hours, overnight) may alert. False means they may.")]
    bool? ignoreExtendedSessions = null,
    CancellationToken cancellationToken = default)
  {
    caller.RequireWritable(AgentToolSurface.SubscriptionUpdate);

    var operations = new List<Operation>();

    if (cooldownSeconds is not null)
      operations.Add(new Operation("replace", "/CooldownSeconds", null, cooldownSeconds.Value));

    if (ignoreExtendedSessions is not null)
      operations.Add(new Operation("replace", "/IgnoreExtendedSessions", null, ignoreExtendedSessions.Value));

    if (outputs is not null)
      operations.Add(new Operation("replace", "/Outputs", null, ToOutputsToken(outputs)));

    if (operations.Count == 0)
      throw new ValidationException("Nothing to change: pass cooldownSeconds, outputs and/or ignoreExtendedSessions.", null);

    // The same JSON Patch document the dashboard sends: the use case already knows how to apply it,
    // including the outputs it reconciles as children instead of patching.
    var patch = new JsonPatchDocument(operations, new DefaultContractResolver());

    await mediator.Send(new PatchSubscriptionCommand(subscriptionId, caller.UserId, patch), cancellationToken);
  }

  [McpServerTool(Name = AgentToolSurface.SubscriptionSetActive, Destructive = true)]
  [Description(AgentToolSurface.SubscriptionSetActiveSummary)]
  public static async Task SetActive(
    AgentCaller caller,
    IMediator mediator,
    [Description("Subscription id, from subscriptions_list.")]
    Guid subscriptionId,
    [Description("True watches again, false stops evaluating without deleting anything.")]
    bool isActive,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.SubscriptionSetActive);

    await mediator.Send(new SetSubscriptionActiveCommand(subscriptionId, caller.UserId, isActive), cancellationToken);
  }

  [McpServerTool(Name = AgentToolSurface.SubscriptionDelete, Destructive = true)]
  [Description(AgentToolSurface.SubscriptionDeleteSummary)]
  public static async Task Delete(
    AgentCaller caller,
    IMediator mediator,
    [Description("Subscription id, from subscriptions_list.")]
    Guid subscriptionId,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.SubscriptionDelete);

    await mediator.Send(new DeleteSubscriptionCommand(subscriptionId, caller.UserId), cancellationToken);
  }

  [McpServerTool(Name = AgentToolSurface.SubscriptionSnapshot, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.SubscriptionSnapshotSummary)]
  public static async Task<string> Snapshot(
    AgentCaller caller,
    IMediator mediator,
    [Description("Subscription id, from subscriptions_list.")]
    Guid subscriptionId,
    CancellationToken cancellationToken)
  {
    var snapshot = await mediator.Send(new GetSubscriptionSnapshotQuery(subscriptionId, caller.UserId), cancellationToken);

    return AgentJson.Compact(snapshot);
  }

  [McpServerTool(Name = AgentToolSurface.SubscriptionRefresh, Destructive = false)]
  [Description(AgentToolSurface.SubscriptionRefreshSummary)]
  public static async Task<string> Refresh(
    AgentCaller caller,
    IMediator mediator,
    [Description("Subscription id, from subscriptions_list.")]
    Guid subscriptionId,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.SubscriptionRefresh);

    var snapshot = await mediator.Send(new RefreshSubscriptionSnapshotCommand(subscriptionId, caller.UserId), cancellationToken);

    return AgentJson.Compact(snapshot);
  }

  [McpServerTool(Name = AgentToolSurface.TriggerHistory, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.TriggerHistorySummary)]
  public static async Task<IReadOnlyList<TriggerHistoryDto>> History(
    AgentCaller caller,
    IMediator mediator,
    [Description("Subscription id, from subscriptions_list.")]
    Guid subscriptionId,
    [Description("How many of the newest alerts to answer.")]
    int take = 20,
    CancellationToken cancellationToken = default)
  {
    var history = await mediator.Send(new GetTriggerHistoryQuery(subscriptionId, caller.UserId), cancellationToken);

    return [.. history.OrderByDescending(trigger => trigger.TriggeredAt).Take(Math.Clamp(take, 1, 100))];
  }

  [McpServerTool(Name = AgentToolSurface.SubscriptionMarkRead, Destructive = false)]
  [Description(AgentToolSurface.SubscriptionMarkReadSummary)]
  public static async Task MarkRead(
    AgentCaller caller,
    IMediator mediator,
    [Description("Subscription id, from subscriptions_list.")]
    Guid subscriptionId,
    CancellationToken cancellationToken)
  {
    caller.RequireWritable(AgentToolSurface.SubscriptionMarkRead);

    await mediator.Send(new MarkSubscriptionReadCommand(subscriptionId, caller.UserId), cancellationToken);
  }

  private static SubscriptionOutputRequest ToOutputRequest(AgentOutputInput output) =>
    new(
      AgentEnums.Required<NotificationChannel>(output.Channel, "outputs[].channel"),
      output.NotificationTemplateId,
      output.PushSubscriptionId,
      output.ChatId,
      output.Target);

  /// <summary>
  /// Outputs as the subscription use case reads them: the same JSON objects the dashboard's patch
  /// sends, including the child ids it reconciles on.
  /// </summary>
  private static JArray ToOutputsToken(AgentOutputInput[] outputs) =>
    new(outputs.Select(output => new JObject
    {
      ["id"] = output.Id ?? Guid.NewGuid(),
      ["channel"] = output.Channel,
      ["notificationTemplateId"] = output.NotificationTemplateId,
      ["pushSubscriptionId"] = output.PushSubscriptionId,
      ["chatId"] = output.ChatId,
      ["target"] = output.Target,
      ["isEnabled"] = true,
    }));
}

/// <summary>
/// One alert output of a subscription, in the shape the subscription endpoints take.
/// </summary>
public sealed record AgentOutputInput(
  [property: Description("Delivery channel: Telegram, WebPush, Email, Discord, WhatsApp or Webhook. The installation must have that provider configured (providers_list says which it has).")]
  string Channel,

  [property: Description("Where it goes: a webhook URL, an email address, a @username for Discord. Telegram usually needs none (it uses chatId or the operator's own linked chat).")]
  string? Target = null,

  [property: Description("Telegram chat id to deliver to. Omit it to use the chat the operator linked in the settings.")]
  long? ChatId = null,

  [property: Description("Id of a stored notification template to render the message with; omit it for the default message.")]
  Guid? NotificationTemplateId = null,

  [property: Description("Web Push subscription id, from the browser registrations of this installation. Only meaningful for the WebPush channel.")]
  Guid? PushSubscriptionId = null,

  [property: Description("Output id, from subscriptions_list. Only useful when replacing outputs you want to keep the history of; omit it and a new output is created.")]
  Guid? Id = null);

/// <summary>
/// A subscription as an agent creates it: the instrument, the rule it evaluates, and where its
/// alerts go.
/// </summary>
public sealed record AgentSubscriptionInput(
  [property: Description("Ticker of the instrument to watch, exactly as instruments_search answered it.")]
  string Ticker,

  [property: Description("Exchange of that instrument, as instruments_search answered it (empty for crypto).")]
  string? Exchange = null,

  [property: Description("The rule this subscription evaluates, same shape as rule_create; a rule_presets entry copied with the ticker replaced is the usual answer.")]
  AgentRuleInput Rule = null!,

  [property: Description("Minimum seconds between two alerts. Defaults to 3600, the value the subscription form starts with.")]
  int? CooldownSeconds = null,

  [property: Description("Where alerts go. Omit it to deliver to the operator's linked Telegram chat.")]
  AgentOutputInput[]? Outputs = null,

  [property: Description("Provider the instrument's candles come from, as instruments_search answered it (tinkoff, alpaca, binance...). Say it when the same ticker exists on more than one provider.")]
  string? InstrumentSource = null,

  [property: Description("Whether to ignore candles outside the main session (pre-market, after-hours, overnight). True is the default and what almost every subscription uses.")]
  bool IgnoreExtendedSessions = true);
