using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.Auth;
using StockIndicators.Application.Users;

namespace StockIndicators.Internal;

/// <summary>
/// Bearer access for machines: <c>Authorization: Bearer &lt;token&gt;</c>, accepted next to the
/// browser's session cookie (the default authorization policy lists this scheme alongside it, so
/// every <c>[Authorize]</c> endpoint answers both without knowing either exists).
/// <para>
/// This runs for every authenticated request, including the browser's, so the first thing it does
/// is look for a bearer header and get out. Nothing here may reach the database for a request that
/// carries no credential of ours.
/// </para>
/// </summary>
public class AgentTokenAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
  private const string BearerPrefix = "Bearer ";

  private readonly IOptions<AgentAccessOptions> _agentOptions;
  private readonly IOptions<LocalAuthOptions> _authOptions;
  private readonly IAgentTokenStore _tokens;
  private readonly LocalUserProvisioner _users;

  public AgentTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder,
    IOptions<AgentAccessOptions> agentOptions,
    IOptions<LocalAuthOptions> authOptions,
    IAgentTokenStore tokens,
    LocalUserProvisioner users
  ) : base(options, logger, encoder)
  {
    _agentOptions = agentOptions;
    _authOptions = authOptions;
    _tokens = tokens;
    _users = users;
  }

  protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
  {
    if (!TryBearerSecret(Request.Headers.Authorization.ToString(), out var secret))
      return AuthenticateResult.NoResult();

    // A token is the operator's password in another shape, so an installation that refuses every
    // sign-in because nobody set a password must not let a machine in either.
    if (!_authOptions.Value.IsConfigured)
    {
      Logger.LogInformation("Bearer request refused: this instance has no LocalAuth password configured");
      return AuthenticateResult.NoResult();
    }

    var credential = await ResolveAsync(secret, Context.RequestAborted);

    if (credential is null)
      return AuthenticateResult.NoResult();

    // The account behind a token is the installation's one account, provisioned exactly like a
    // successful password sign-in provisions it: an agent that arrives before anybody has signed in
    // in a browser still has an owner to attribute its work to.
    var user = await _users.EnsureAsync(Context.RequestAborted);

    var identity = AgentPrincipal.Identity(user.Id, user.DisplayName, credential.Id, credential.Name, credential.ReadOnly);

    return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
  }

  /// <summary>
  /// Which credential (if any) the presented secret matches: the environment's bootstrap token
  /// first, then the stored ones. Returns null for "not one of ours" - a wrong token is answered by
  /// the endpoint as an anonymous request, exactly like a cookie that does not validate, so nothing
  /// here distinguishes "no such token" from "revoked" for the caller to probe against.
  /// </summary>
  private async Task<MatchedCredential?> ResolveAsync(string secret, CancellationToken cancellationToken)
  {
    var options = _agentOptions.Value;

    if (options.IsConfigured && AgentTokenSecret.Matches(secret, options.Token))
      return new MatchedCredential(AgentPrincipal.EnvironmentTokenId, "environment", options.ReadOnly);

    IReadOnlyList<AgentToken> stored;

    try
    {
      stored = await _tokens.GetAllAsync(cancellationToken);
    }
    catch (Exception e) when (e is not OperationCanceledException)
    {
      // No database means no stored credential, not a way in. The environment token, if there is
      // one, was already tried above: that is the credential this path exists for.
      Logger.LogWarning(e, "Could not read agent tokens: the bearer request is refused");
      return null;
    }

    foreach (var token in stored)
    {
      if (!AgentTokenSecret.MatchesDigest(secret, token.SecretHash))
        continue;

      await _tokens.MarkUsedAsync(token.Id, DateTimeOffset.UtcNow, cancellationToken);

      return new MatchedCredential(token.Id, token.Name, token.ReadOnly);
    }

    return null;
  }

  private static bool TryBearerSecret(string? header, out string secret)
  {
    secret = string.Empty;

    if (string.IsNullOrWhiteSpace(header) || !header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
      return false;

    secret = header[BearerPrefix.Length..].Trim();

    return secret.Length > 0;
  }

  private sealed record MatchedCredential(string Id, string Name, bool ReadOnly);
}
