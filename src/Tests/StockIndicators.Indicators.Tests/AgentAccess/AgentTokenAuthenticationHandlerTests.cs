using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.Auth;
using StockIndicators.Application.Users;
using StockIndicators.Domain.Models.Users;
using StockIndicators.Internal;
using System.Text.Encodings.Web;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// What a bearer request has to satisfy to be let in, and what it must not cost when it is not one
/// of ours: the handler runs for every authenticated request of the installation, including the
/// operator's browser, so a request that carries no credential of ours may not reach the database.
/// </summary>
public class AgentTokenAuthenticationHandlerTests
{
  private static readonly Guid OwnerId = Guid.NewGuid();

  private readonly Mock<IAgentTokenStore> _tokens = new();
  private readonly AgentAccessOptions _agent = new();
  private readonly LocalAuthOptions _auth = new() { Password = "operator-password" };

  public AgentTokenAuthenticationHandlerTests()
  {
    _tokens.Setup(store => store.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
  }

  [Fact]
  public async Task RequestWithoutBearerHeader_IsNotOurBusinessAndCostsNoQuery()
  {
    var result = await Authenticate(_ => { });

    AssertNotAuthenticated(result);
    _tokens.Verify(store => store.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData("Basic Zm9vOmJhcg==")]
  [InlineData("Bearer")]
  [InlineData("Bearer   ")]
  [InlineData("bearer")]
  public async Task HeaderThatIsNotUs_IsNotOurBusiness(string header)
  {
    var result = await Authenticate(request => request.Headers.Authorization = header);

    AssertNotAuthenticated(result);
    _tokens.Verify(store => store.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task EnvironmentToken_AuthenticatesTheInstallationOwner()
  {
    _agent.Token = "si_live_bootstrap";

    var result = await Authenticate(request => request.Headers.Authorization = "Bearer si_live_bootstrap");

    var user = Authenticated(result);

    Assert.Equal(OwnerId.ToString(), user.FindFirstValue(ClaimTypes.NameIdentifier));
    Assert.Equal(AgentPrincipal.SchemeName, user.Identity!.AuthenticationType);
    Assert.Equal(AgentPrincipal.EnvironmentTokenId, AgentPrincipal.TokenId(user));
    Assert.Equal("environment", AgentPrincipal.TokenName(user));
    Assert.False(AgentPrincipal.IsReadOnly(user));

    // The bootstrap credential is not a row, so there is nothing here to stamp as used. It is also
    // the credential that works with the database unreachable, which is what it exists for.
    _tokens.Verify(store => store.MarkUsedAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task EnvironmentToken_KeepsTheConfiguredReadOnlyFlag()
  {
    _agent.Token = "si_live_bootstrap";
    _agent.ReadOnly = true;

    var result = await Authenticate(request => request.Headers.Authorization = "Bearer si_live_bootstrap");

    Assert.True(AgentPrincipal.IsReadOnly(Authenticated(result)));
  }

  [Fact]
  public async Task StoredToken_AuthenticatesAndRecordsTheUse()
  {
    const string secret = "si_live_stored-token-value";

    _tokens.Setup(store => store.GetAllAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync([Token("token-1", "claude code", secret, readOnly: true)]);

    var result = await Authenticate(request => request.Headers.Authorization = $"Bearer {secret}");

    var user = Authenticated(result);

    Assert.Equal("token-1", AgentPrincipal.TokenId(user));
    Assert.Equal("claude code", AgentPrincipal.TokenName(user));
    Assert.True(AgentPrincipal.IsReadOnly(user));

    _tokens.Verify(store => store.MarkUsedAsync("token-1", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task AWrongSecret_LeavesTheRequestAnonymousLikeACookieThatDidNotValidate()
  {
    const string secret = "si_live_stored-token-value";

    _tokens.Setup(store => store.GetAllAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync([Token("token-1", "agent", secret, readOnly: false)]);

    var result = await Authenticate(request => request.Headers.Authorization = "Bearer si_live_other-token-valu");

    Assert.False(result.Succeeded);
    Assert.Null(result.Principal);
  }

  [Fact]
  public async Task AnInstanceWithoutAPasswordRefusesMachinesToo()
  {
    // A token is the operator's password in another shape: while nobody has set a password the
    // installation refuses everyone, and an agent must not be the back door around that.
    _auth.Password = string.Empty;
    _agent.Token = "si_live_bootstrap";

    var result = await Authenticate(request => request.Headers.Authorization = "Bearer si_live_bootstrap");

    AssertNotAuthenticated(result);
  }

  [Fact]
  public async Task AStoreThatCannotBeReadRefusesTheRequest()
  {
    // No database means no stored credential, not a way in - the environment token, if the operator
    // configured one, was already tried before the store was asked.
    _tokens.Setup(store => store.GetAllAsync(It.IsAny<CancellationToken>()))
      .ThrowsAsync(new InvalidOperationException("database is gone"));

    var result = await Authenticate(request => request.Headers.Authorization = "Bearer si_live_anything");

    Assert.False(result.Succeeded);
  }

  private static AgentToken Token(string id, string name, string secret, bool readOnly) =>
    new()
    {
      Id = id,
      Name = name,
      SecretHash = AgentTokenSecret.Hash(secret),
      Hint = AgentTokenSecret.Hint(secret),
      ReadOnly = readOnly,
      Created = DateTimeOffset.UtcNow,
    };

  private static ClaimsPrincipal Authenticated(AuthenticateResult result)
  {
    Assert.True(result.Succeeded, "the request was expected to authenticate");

    return result.Principal!;
  }

  /// <summary>
  /// Refused as an anonymous request: no principal and no failure of the handler either, which is
  /// what keeps "no such token" and "revoked" indistinguishable to the caller.
  /// </summary>
  private static void AssertNotAuthenticated(AuthenticateResult result)
  {
    Assert.False(result.Succeeded);
    Assert.Null(result.Principal);
    Assert.Null(result.Failure);
  }

  private async Task<AuthenticateResult> Authenticate(Action<HttpRequest> configure)
  {
    var context = new DefaultHttpContext();
    var scheme = new AuthenticationScheme(AgentPrincipal.SchemeName, null, typeof(TestableHandler));

    var users = new Mock<IUserRepository>();
    users.Setup(repository => repository.GetAnyAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new User { Id = OwnerId, Email = LocalUserProvisioner.LocalEmail, DisplayName = "Local" });

    var handler = new TestableHandler(
      new FixedOptions<AuthenticationSchemeOptions>(new AuthenticationSchemeOptions()),
      NullLoggerFactory.Instance,
      UrlEncoder.Default,
      Options.Create(_agent),
      Options.Create(_auth),
      _tokens.Object,
      new LocalUserProvisioner(users.Object));

    await handler.Initialize(scheme, context);

    configure(context.Request);

    return await handler.AuthenticateAsync();
  }

  private sealed class TestableHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AgentAccessOptions> agentOptions,
    IOptions<LocalAuthOptions> authOptions,
    IAgentTokenStore tokens,
    LocalUserProvisioner users)
    : AgentTokenAuthenticationHandler(options, logger, encoder, agentOptions, authOptions, tokens, users)
  {
    /// <summary>The base's protected handshake, reachable from here and nowhere else.</summary>
    public Task Initialize(AuthenticationScheme scheme, HttpContext context) => InitializeAsync(scheme, context);
  }
}

/// <summary>
/// A monitor with no source of changes: these tests hand the handler one snapshot of its options,
/// which is what a running instance does to it for the lifetime of a request.
/// </summary>
internal sealed class FixedOptions<TOptions>(TOptions value) : IOptionsMonitor<TOptions>
{
  public TOptions CurrentValue => value;

  public TOptions Get(string? name) => value;

  public IDisposable OnChange(Action<TOptions, string> listener) => throw new NotSupportedException();
}
