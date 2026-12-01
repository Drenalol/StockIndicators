using System.ComponentModel.DataAnnotations;

namespace StockIndicators.Application.AgentAccess;

/// <summary>
/// Machine access to an installation, next to the browser session: an AI agent (an MCP client, a
/// script, the prompt the landing page hands out) authenticates with <c>Authorization: Bearer</c>
/// instead of the session cookie. There is no second account behind it - a token belongs to the
/// installation's one account, exactly like the cookie does.
/// <para>
/// Nothing is reachable while no credential exists, so this surface is closed by default. A token
/// in the environment is the bootstrap path (it exists before anything is written to the database,
/// which is what an installing agent needs); a token created under Settings -&gt; Integrations is
/// the managed one, revocable without touching the environment.
/// </para>
/// </summary>
public class AgentAccessOptions
{
  /// <summary>Configuration section this options object binds to.</summary>
  public const string SectionName = "AgentAccess";

  /// <summary>
  /// Bootstrap credential, accepted next to the tokens stored in the database. Deliberately not
  /// rotatable from the UI: it is the credential that still works when the database is not there
  /// yet, and changing it is an edit of the environment plus a restart, like any other setting in
  /// this file.
  /// </summary>
  public string Token { get; set; } = string.Empty;

  /// <summary>
  /// Keeps <see cref="Token"/> to reads. Managed tokens carry the same flag per token, so an
  /// operator can hand an agent a look-only credential without going near the environment.
  /// </summary>
  public bool ReadOnly { get; set; }

  /// <summary>
  /// Ceiling for one token, so an agent lost in a retry loop cannot take the installation down on
  /// itself. Browser sessions are not limited: the dashboard fires a dozen parallel requests per
  /// screen, and a session is only ever held by the operator's own browser.
  /// </summary>
  [Range(1, 10_000)]
  public int MaxRequestsPerMinute { get; set; } = 120;

  /// <summary>Whether the environment carries a token at all.</summary>
  public bool IsConfigured => !string.IsNullOrWhiteSpace(Token);
}
