using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Moq;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.AgentAccess.GetAgentTokens;
using StockIndicators.Application.AgentAccess.GetInstanceStatus;
using StockIndicators.Application.Auth;
using StockIndicators.Application.Instruments.GetInstruments;
using StockIndicators.Application.Providers.GetProviders;
using StockIndicators.Application.Subscriptions.GetSubscription;
using StockIndicators.Application.Subscriptions.GetSubscriptions;
using StockIndicators.Contracts.AgentAccess;
using StockIndicators.Contracts.Providers;
using StockIndicators.Domain.Models.Subscriptions;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// The one answer an agent acts on before it changes anything. What matters here is not that each
/// number is right (each comes from a query that has its own owner) but that the document splits the
/// installation the way the operator has to be told about it: market data versus delivery channels,
/// stored versus waiting for a restart, and a database that is down named rather than described.
/// </summary>
public class GetAgentStatusQueryHandlerTests
{
  private static readonly Guid OwnerId = Guid.NewGuid();

  private readonly Mock<IMediator> _mediator = new();
  private readonly Mock<ISubscriptionRepository> _subscriptions = new();
  private readonly LocalAuthOptions _auth = new() { Password = "operator-password" };
  private readonly AgentAccessOptions _agent = new() { Token = "si_live_bootstrap" };

  [Fact]
  public async Task MarketDataAndDeliveryChannelsAreAnsweredApart()
  {
    Arrange(
      [
        Provider("tinkoff", "Data", enabled: true, configured: true),
        Provider("alpaca", "Data", enabled: true, configured: false, restartPending: true),
        Provider("telegram", "Channel", enabled: true, configured: true),
        Provider("smtp", "Channel", enabled: false, configured: true),
        Provider("yahoo", "Enricher", enabled: true, configured: true),
      ]);

    var status = await Handle();

    Assert.True(status.AnyProviderConfigured);
    Assert.Equal(["tinkoff"], status.ConfiguredProviders);
    Assert.Equal(["Telegram"], status.NotificationChannelsReady);
    Assert.Equal(["alpaca"], status.RestartPendingProviders);
  }

  [Fact]
  public async Task AnUnhealthyCheckIsNamedAndBringsTheOverallStatusWithIt()
  {
    Arrange([Provider("tinkoff", "Data", enabled: true, configured: true)]);

    var health = ReportOf(
      ("postgres", () => HealthCheckResult.Healthy()),
      ("redis", () => HealthCheckResult.Unhealthy("connection refused")),
      ("providers", () => HealthCheckResult.Degraded("one provider has no key")));

    var handler = Handler(health);

    var status = await handler.Handle(new GetAgentStatusQuery(OwnerId), CancellationToken.None);

    Assert.Equal(nameof(HealthStatus.Unhealthy), status.Health);
    Assert.Equal(["providers", "redis"], status.UnhealthyChecks.OrderBy(name => name, StringComparer.Ordinal));
  }

  [Fact]
  public async Task AHealthyInstanceSaysSoWithNothingInTheWay()
  {
    Arrange([Provider("tinkoff", "Data", enabled: true, configured: true)]);

    var status = await Handle();

    Assert.True(status.PasswordConfigured);
    Assert.True(status.AgentAccessEnabled);
    Assert.False(status.EnvTokenReadOnly);
    Assert.Equal(nameof(HealthStatus.Healthy), status.Health);
    Assert.Empty(status.UnhealthyChecks);
  }

  [Fact]
  public async Task AnInstallationNobodyHasSignedIntoYetIsReportedAsSuch()
  {
    _auth.Password = string.Empty;
    _agent.Token = string.Empty;

    Arrange([]);

    var status = await Handle();

    Assert.False(status.PasswordConfigured);
    Assert.False(status.AgentAccessEnabled);
    Assert.False(status.AnyProviderConfigured);
    Assert.Empty(status.ConfiguredProviders);
    Assert.Equal(0, status.Subscriptions);
  }

  private async Task<AgentStatusDto> Handle() =>
    await Handler(Healthy()).Handle(new GetAgentStatusQuery(OwnerId), CancellationToken.None);

  private GetAgentStatusQueryHandler Handler(HealthCheckService health) =>
    new(
      _mediator.Object,
      Options.Create(_auth),
      Options.Create(_agent),
      _subscriptions.Object,
      health);

  /// <summary>
  /// The queries the status is assembled from, answered the way the surfaces that use them answer.
  /// The version is deliberately absent here: the API layer stamps it, the use case does not know
  /// which build is running.
  /// </summary>
  private void Arrange(ProviderDto[] providers, int subscriptions = 0)
  {
    _mediator
      .Setup(m => m.Send(It.IsAny<GetProvidersQuery>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(providers);

    _mediator
      .Setup(m => m.Send(It.IsAny<GetAgentTokensQuery>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new AgentAccessDto(_agent.IsConfigured, _agent.IsConfigured, _agent.ReadOnly, []));

    _mediator
      .Setup(m => m.Send(It.IsAny<GetSubscriptionsPageQuery>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new PaginatedResult<SubscriptionDto>([], subscriptions, 1, 1));

    _subscriptions
      .Setup(repository => repository.CountActiveByUserAsync(OwnerId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(0);
  }

  private static HealthCheckService ReportOf(params (string Name, Func<HealthCheckResult> Result)[] checks)
  {
    // The real health-check pipeline rather than a hand-built report: this answer is read by
    // software that decides what to do next, so it is worth knowing that the names an agent is
    // given are the names the deployment registered.
    var services = new ServiceCollection();
    services.AddLogging();
    var builder = services.AddHealthChecks();

    foreach (var (name, result) in checks)
      builder.AddCheck(name, () => result());

    return services.BuildServiceProvider().GetRequiredService<HealthCheckService>();
  }

  private static HealthCheckService Healthy() =>
    ReportOf(("postgres", () => HealthCheckResult.Healthy()), ("redis", () => HealthCheckResult.Healthy()));

  private static ProviderDto Provider(string code, string kind, bool enabled, bool configured, bool restartPending = false) =>
    new(code, code, kind, $"https://example.test/{code}", [], false, enabled, configured, false, restartPending, []);
}
