namespace StockIndicators.Contracts.AgentAccess;

/// <summary>
/// What the settings page lists as machine credentials. <see cref="Hint"/> is the whole truth about
/// the secret: it is stored as a digest, so nothing can reveal it again, and a lost token is
/// replaced rather than shown.
/// </summary>
public record AgentTokenDto(
  string Id,
  string Name,
  string Hint,
  bool ReadOnly,
  DateTimeOffset Created,
  DateTimeOffset? LastUsed
);

/// <summary>
/// Machine access as a whole, which is what the page has to explain: a token from the environment
/// is not in the list and cannot be revoked from here, so the list alone would read as "nothing is
/// switched on" on an installation an agent already got into.
/// </summary>
public record AgentAccessDto(
  bool Enabled,
  bool EnvTokenConfigured,
  bool EnvTokenReadOnly,
  IReadOnlyList<AgentTokenDto> Tokens
);

/// <summary>A created token. The only response in this API that ever carries a secret.</summary>
public record CreatedAgentTokenDto(
  string Id,
  string Name,
  string Secret,
  bool ReadOnly,
  DateTimeOffset Created
);

/// <summary>A new credential. <see cref="Name"/> is the operator's own label; blank becomes "agent".</summary>
public record CreateAgentTokenRequest(string? Name, bool ReadOnly);
