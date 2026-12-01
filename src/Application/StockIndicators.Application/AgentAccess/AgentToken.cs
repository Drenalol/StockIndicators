namespace StockIndicators.Application.AgentAccess;

/// <summary>
/// One machine credential of the installation, as it is stored: the secret itself is never kept,
/// only its digest, so a database dump teaches an attacker nothing and the settings page can show
/// a list without ever being able to reveal a token again.
/// </summary>
public class AgentToken
{
  public required string Id { get; init; }

  /// <summary>The operator's own label ("claude code", "nas script"): what the list is scanned by.</summary>
  public required string Name { get; init; }

  /// <summary>SHA-256 of the secret, base64. Never the secret.</summary>
  public required string SecretHash { get; init; }

  /// <summary>
  /// What the settings page shows in place of the secret: head and tail only, never enough to use
  /// the token. Same reasoning as a provider key's masked field, except that here the full value is
  /// unrecoverable even with the reveal toggle.
  /// </summary>
  public required string Hint { get; init; }

  /// <summary>Reads only: every state-changing call made with this token is refused.</summary>
  public bool ReadOnly { get; init; }

  public DateTimeOffset Created { get; init; }

  /// <summary>
  /// Last request this token authenticated. Coarse on purpose (<see cref="IAgentTokenStore.MarkUsedAsync"/>):
  /// the field answers "is this token still in use", and an exact per-request stamp would cost a
  /// write per request for a fact nobody acts on.
  /// </summary>
  public DateTimeOffset? LastUsed { get; set; }
}
