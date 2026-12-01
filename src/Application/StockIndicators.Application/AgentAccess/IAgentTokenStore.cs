namespace StockIndicators.Application.AgentAccess;

/// <summary>
/// The machine credentials of this installation. The whole list is the interface on purpose: an
/// installation has a handful of tokens at most, so every operation reads the list, and there is no
/// lookup that could turn "which token does this secret belong to" into a probe of what exists.
/// </summary>
public interface IAgentTokenStore
{
  Task<IReadOnlyList<AgentToken>> GetAllAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates one token. The secret comes back from this call and from nowhere else, which is why
  /// the settings page can only show it once, right after creating.
  /// </summary>
  Task<CreatedAgentToken> CreateAsync(string? name, bool readOnly, CancellationToken cancellationToken = default);

  /// <summary>False when no token carried the id: already revoked, or never this installation's.</summary>
  Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);

  /// <summary>
  /// Stamps a token as used. Allowed to fail silently and to coarsen: this is the difference
  /// between "an agent touched this token today" and a database write per agent request.
  /// </summary>
  Task MarkUsedAsync(string id, DateTimeOffset used, CancellationToken cancellationToken = default);
}

/// <summary>A stored token plus the secret behind it, which only the creation ever sees.</summary>
public sealed record CreatedAgentToken(AgentToken Token, string Secret);
