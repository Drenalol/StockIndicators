using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Internal;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// The rule a read-only access token is: reads pass, writes stop in the pipeline rather than in a
/// use case that would have to know how its caller authenticated.
/// </summary>
public class AgentReadOnlyGuardTests
{
  private static readonly Guid OwnerId = Guid.NewGuid();

  [Theory]
  [InlineData("POST")]
  [InlineData("PUT")]
  [InlineData("PATCH")]
  [InlineData("DELETE")]
  public void AWriteWithALimitedToken_IsRefused(string method)
  {
    Assert.False(AgentReadOnlyGuardMiddleware.IsAllowed(ReadOnlyAgent(), method));
  }

  [Theory]
  [InlineData("GET")]
  [InlineData("HEAD")]
  [InlineData("OPTIONS")]
  public void AReadWithALimitedToken_Passes(string method)
  {
    Assert.True(AgentReadOnlyGuardMiddleware.IsAllowed(ReadOnlyAgent(), method));
  }

  [Fact]
  public void AWriteWithAFullToken_Passes()
  {
    Assert.True(AgentReadOnlyGuardMiddleware.IsAllowed(Agent(readOnly: false), "POST"));
  }

  [Fact]
  public void TheOperatorInABrowserIsNeverLimitedByThis()
  {
    // The switch is a property of a machine credential; the dashboard firing a POST is not what the
    // guard exists to stop, and a session carries no read-only claim to be read wrong about.
    var session = new ClaimsPrincipal(new ClaimsIdentity(
      [new Claim(ClaimTypes.NameIdentifier, OwnerId.ToString())],
      CookieAuthenticationDefaults.AuthenticationScheme));

    Assert.True(AgentReadOnlyGuardMiddleware.IsAllowed(session, "DELETE"));

    Assert.True(AgentReadOnlyGuardMiddleware.IsAllowed(new ClaimsPrincipal(new ClaimsIdentity()), "POST"));
  }

  private static ClaimsPrincipal ReadOnlyAgent() => Agent(readOnly: true);

  private static ClaimsPrincipal Agent(bool readOnly) =>
    new(AgentPrincipal.Identity(OwnerId, "Local", "token-1", "claude code", readOnly));
}
