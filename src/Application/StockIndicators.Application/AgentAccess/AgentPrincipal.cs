using System.Security.Claims;

namespace StockIndicators.Application.AgentAccess;

/// <summary>
/// The shape of an authenticated machine caller: what the bearer handler puts on the identity and
/// everything downstream reads back. The claim names live here rather than next to the handler
/// because the guard, the tools and any later audit all have to agree on them, none of them may
/// depend on the API project's internals, and a typo in a claim name fails silently.
/// </summary>
public static class AgentPrincipal
{
  /// <summary>
  /// Authentication scheme the API registers for bearer tokens, and the authentication type of the
  /// identity it produces. One string, two jobs: the default authorization policy lists it next to
  /// the cookie scheme, and "was this request an agent?" is a comparison against it.
  /// </summary>
  public const string SchemeName = "AgentToken";

  /// <summary>
  /// Which token authenticated the request. What the audit trail and the rate limiter partition by.
  /// </summary>
  public const string TokenIdClaim = "si:token_id";

  /// <summary>
  /// The id the environment's bootstrap token reports itself as. It is not a row in the store, so
  /// nothing in the settings page can revoke it - which is the point of a credential that survives a
  /// database that is not reachable yet.
  /// </summary>
  public const string EnvironmentTokenId = "environment";

  /// <summary>The token's label, so a log line names the thing the operator named.</summary>
  public const string TokenNameClaim = "si:token_name";

  /// <summary>Present (as <c>true</c>) when the token may only read.</summary>
  public const string ReadOnlyClaim = "si:read_only";

  public static bool IsAgent(ClaimsPrincipal principal) =>
    principal.Identity?.AuthenticationType == SchemeName;

  /// <summary>
  /// Whether this identity may only read. Cookie sessions answer false without looking at claims:
  /// the switch is a property of a machine credential, the operator's own browser is never limited.
  /// </summary>
  public static bool IsReadOnly(ClaimsPrincipal principal) =>
    IsAgent(principal) && principal.HasClaim(ReadOnlyClaim, "true");

  public static string? TokenId(ClaimsPrincipal principal) => principal.FindFirstValue(TokenIdClaim);

  public static string? TokenName(ClaimsPrincipal principal) => principal.FindFirstValue(TokenNameClaim);

  /// <summary>
  /// The identity a bearer token authenticates as: the installation's one account, so every use
  /// case downstream keeps reading <c>HttpContext.GetUserId()</c> and knows nothing about how the
  /// caller proved itself.
  /// </summary>
  public static ClaimsIdentity Identity(Guid userId, string? displayName, string tokenId, string? tokenName, bool readOnly)
  {
    var identity = new ClaimsIdentity(
      [
        new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
        new Claim(ClaimTypes.Name, displayName ?? "Agent"),
        new Claim(TokenIdClaim, tokenId),
        new Claim(TokenNameClaim, tokenName ?? tokenId),
      ],
      SchemeName);

    if (readOnly)
      identity.AddClaim(new Claim(ReadOnlyClaim, "true"));

    return identity;
  }
}
