namespace StockIndicators.Contracts.AgentAccess;

/// <summary>
/// One call that answers "what does this installation still need from me" - the question an agent
/// asks before it changes anything, and the reason the answer is one document rather than six
/// endpoints an agent has to correlate correctly.
/// <para>
/// <see cref="Version"/> and <see cref="Commit"/> are stamped by the API layer, which is what knows
/// which build is answering (see <c>Internal/AppVersion</c>); the query itself reports the state of
/// the data, not of the binary.
/// </para>
/// </summary>
public record AgentStatusDto(
  string? Version,
  string? Commit,
  bool PasswordConfigured,
  bool AgentAccessEnabled,
  bool EnvTokenReadOnly,
  int StoredTokenCount,
  string Health,
  IReadOnlyList<string> UnhealthyChecks,
  bool AnyProviderConfigured,
  IReadOnlyList<string> ConfiguredProviders,
  IReadOnlyList<string> RestartPendingProviders,
  IReadOnlyList<string> NotificationChannelsReady,
  int Subscriptions,
  int ActiveSubscriptions
);
