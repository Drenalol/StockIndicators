using System.Security.Claims;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.Configuration.Validation;

namespace StockIndicators.Mcp;

/// <summary>
/// The credential behind the call being served, in the form a tool can act on.
/// </summary>
/// <param name="UserId">The installation's account - the same one a browser session acts as.</param>
/// <param name="TokenId">Which credential this is, <see cref="AgentPrincipal.EnvironmentTokenId"/> for the one from the environment.</param>
/// <param name="TokenName">The operator's label of it, for a message they recognize.</param>
/// <param name="ReadOnly">What this credential forbids the call from doing.</param>
public sealed record AgentCaller(Guid UserId, string TokenId, string TokenName, bool ReadOnly)
{
  /// <summary>
  /// The point where a mutating tool stops a read-only credential.
  /// <para>
  /// Thrown rather than answered with a value, and enforced per call rather than by listing fewer
  /// tools: one endpoint answers every credential, so which tools a caller may use is only known once
  /// its credential is known. The reference document says which tools a read-only token cannot use,
  /// so meeting this error means the caller tried something it was told not to.
  /// </para>
  /// </summary>
  public AgentCaller RequireWritable(string tool)
  {
    if (ReadOnly)
      throw new ValidationException($"'{tool}' would change this installation, and the access token it was called with is read-only.", null);

    return this;
  }
}

/// <summary>
/// Reads the caller out of the request the MCP handler is serving.
/// <para>
/// The MCP endpoint is an authorized ASP.NET Core endpoint, so by the time a tool runs the
/// authorization middleware has already decided who the caller is; the accessor is only a way to
/// reach that decision from a tool, never a second authentication.
/// </para>
/// </summary>
public static class AgentCallerFactory
{
  /// <summary>
  /// The caller, or an error that says what is missing. Reaching the error means the endpoint answered
  /// a call it was configured to refuse, so this reports a wiring fault rather than something an
  /// agent can correct by trying differently.
  /// </summary>
  public static AgentCaller From(HttpContext? request)
  {
    var principal = request?.User;

    if (principal?.Identity is not { IsAuthenticated: true })
      throw new InvalidOperationException("This MCP call carries no authenticated machine credential: /mcp answers only Authorization: Bearer <access token>.");

    if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
      throw new InvalidOperationException("The authenticated credential carries no account to act as.");

    return new AgentCaller(
      userId,
      principal.FindFirstValue(AgentPrincipal.TokenIdClaim) ?? "unknown",
      principal.FindFirstValue(AgentPrincipal.TokenNameClaim) ?? "unknown",
      AgentPrincipal.IsReadOnly(principal));
  }
}
