using MediatR;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using StockIndicators.Application.AgentAccess.GetAgentTokens;
using StockIndicators.Application.Auth;
using StockIndicators.Application.Configuration.Queries;
using StockIndicators.Application.Providers.GetProviders;
using StockIndicators.Application.Subscriptions.GetSubscriptions;
using StockIndicators.Application.Users;
using StockIndicators.Contracts.AgentAccess;
using StockIndicators.Contracts.Providers;
using StockIndicators.Domain.Models.Notifications;
using StockIndicators.Domain.Models.Subscriptions;

namespace StockIndicators.Application.AgentAccess.GetInstanceStatus;

/// <summary>
/// The installation's own opinion about its readiness, for a caller that did not grow up with its
/// settings page. Everything in it is derived from queries other surfaces already use, because a
/// status an agent acts on and a settings page that contradicts it is worse than no status.
/// </summary>
public sealed record GetAgentStatusQuery(Guid UserId) : IQuery<AgentStatusDto>, IHasUserId;

public class GetAgentStatusQueryHandler : IRequestHandler<GetAgentStatusQuery, AgentStatusDto>
{
  // The provider kinds this answer splits by (ProviderKind as it reaches the DTO). An agent needs
  // "which market data can I read" and "where can an alert be delivered", and those are the two
  // kinds of a provider row. Fields of a row are not this answer's business: they carry keys.
  private const string DataKind = "Data";
  private const string ChannelKind = "Channel";

  private readonly IMediator _mediator;
  private readonly IOptions<LocalAuthOptions> _auth;
  private readonly IOptions<AgentAccessOptions> _agent;
  private readonly ISubscriptionRepository _subscriptions;
  private readonly HealthCheckService _health;

  public GetAgentStatusQueryHandler(
    IMediator mediator,
    IOptions<LocalAuthOptions> auth,
    IOptions<AgentAccessOptions> agent,
    ISubscriptionRepository subscriptions,
    HealthCheckService health
  )
  {
    _mediator = mediator;
    _auth = auth;
    _agent = agent;
    _subscriptions = subscriptions;
    _health = health;
  }

  public async Task<AgentStatusDto> Handle(GetAgentStatusQuery request, CancellationToken cancellationToken)
  {
    var providers = await _mediator.Send(new GetProvidersQuery(), cancellationToken);
    var storedTokens = await _mediator.Send(new GetAgentTokensQuery(), cancellationToken);

    // One item is enough: the page answer's total is the count, its items are not read.
    var page = await _mediator.Send(new GetSubscriptionsPageQuery(request.UserId, page: 1, pageSize: 1), cancellationToken);

    var (health, unhealthy) = await ProbeAsync(cancellationToken);

    var ready = providers
      .Where(provider => provider.Enabled && provider.Configured)
      .ToList();

    return new AgentStatusDto(
      null,
      null,
      _auth.Value.IsConfigured,
      storedTokens.Enabled,
      _agent.Value.ReadOnly,
      storedTokens.Tokens.Count,
      health,
      unhealthy,
      ready.Any(provider => IsKind(provider, DataKind)),
      ready.Where(provider => IsKind(provider, DataKind)).Select(provider => provider.Code).ToList(),
      providers.Where(provider => provider.RestartPending).Select(provider => provider.Code).ToList(),
      ready.Where(provider => IsKind(provider, ChannelKind)).Select(DescribeChannel).ToList(),
      page.TotalCount,
      await _subscriptions.CountActiveByUserAsync(request.UserId, cancellationToken));
  }

  /// <summary>
  /// The same report <c>GET /api/health</c> serializes. An unhealthy check is named rather than
  /// described: an agent acts on "postgres is down", it does not read a stack trace, and the
  /// description of a check is free text the health-check author owns.
  /// </summary>
  private async Task<(string Status, IReadOnlyList<string> Unhealthy)> ProbeAsync(CancellationToken cancellationToken)
  {
    var report = await _health.CheckHealthAsync(cancellationToken);

    var unhealthy = report.Entries
      .Where(entry => entry.Value.Status != HealthStatus.Healthy)
      .Select(entry => entry.Key)
      .ToList();

    return (report.Status.ToString(), unhealthy);
  }

  private static bool IsKind(ProviderDto provider, string kind) =>
    string.Equals(provider.Kind, kind, StringComparison.OrdinalIgnoreCase);

  /// <summary>
  /// A delivery channel as the agent has to repeat it in a subscription: the channel name an output
  /// takes, not the provider code (which for discord is the same word, but for the telegram bot and
  /// for web push it is not).
  /// </summary>
  private static string DescribeChannel(ProviderDto provider) =>
    provider.Code.ToLowerInvariant() switch
    {
      "telegram" => NotificationChannel.Telegram.ToString(),
      "push" or "webpush" => NotificationChannel.WebPush.ToString(),
      "discord" => NotificationChannel.Discord.ToString(),
      "whatsapp" => NotificationChannel.WhatsApp.ToString(),
      "smtp" or "email" => NotificationChannel.Email.ToString(),
      "webhook" => NotificationChannel.Webhook.ToString(),
      _ => provider.Code,
    };
}
