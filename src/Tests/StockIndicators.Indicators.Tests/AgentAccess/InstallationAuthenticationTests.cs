using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.DependencyInjection;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Internal;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// How the two credentials are composed, asserted on the wiring rather than on a request: the
/// difference between "a default policy that lists both schemes" and "a composite authenticate
/// scheme" is invisible until somebody writes <c>[Authorize(AuthenticationSchemes = ...)]</c> and
/// finds out it did not restrict anything. A machine credential that can reach the endpoint which
/// issues machine credentials is not a limited credential at all, so this is the test that keeps
/// read-only and "the human does the granting" true.
/// </summary>
public class InstallationAuthenticationTests
{
  private readonly ServiceProvider _provider = new ServiceCollection()
    .AddLogging()
    .AddInstallationAuthentication(TimeSpan.FromDays(1))
    .BuildServiceProvider();

  [Fact]
  public async Task TheDefaultPolicyNamesNoScheme()
  {
    // A default policy that carries schemes is copied into every endpoint that inherits it, and from
    // there they cannot be taken away again.
    var policy = await Policies().GetDefaultPolicyAsync();

    Assert.Empty(policy.AuthenticationSchemes);
    Assert.NotEmpty(policy.Requirements);
  }

  [Fact]
  public async Task AnEndpointThatNamesTheCookieRefusesAMachineCredential()
  {
    // What [Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
    // compiles down to - the token controller's own restriction.
    var policy = await AuthorizationPolicy.CombineAsync(
      Policies(),
      [new AuthorizeAttribute { AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme }]);

    Assert.Equal([CookieAuthenticationDefaults.AuthenticationScheme], policy.AuthenticationSchemes);
    Assert.DoesNotContain(AgentPrincipal.SchemeName, policy.AuthenticationSchemes);
  }

  [Fact]
  public async Task AnOrdinaryAuthorizedEndpointAcceptsWhicheverCredentialArrives()
  {
    var policy = await AuthorizationPolicy.CombineAsync(Policies(), [new AuthorizeAttribute()]);

    // No scheme named: authentication falls to the default scheme, which is the composite that picks
    // the cookie or the token by what the request carries.
    Assert.Empty(policy.AuthenticationSchemes);
  }

  [Fact]
  public async Task AuthenticationIsComposedAndChallengesStayWithTheCookie()
  {
    var schemes = await SchemeProvider().GetAllSchemesAsync();

    Assert.Contains(InstallationAuthentication.CompositeScheme, schemes.Select(scheme => scheme.Name));
    Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, schemes.Select(scheme => scheme.Name));
    Assert.Contains(AgentPrincipal.SchemeName, schemes.Select(scheme => scheme.Name));

    Assert.Equal(InstallationAuthentication.CompositeScheme, (await SchemeProvider().GetDefaultAuthenticateSchemeAsync())!.Name);
    Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, (await SchemeProvider().GetDefaultChallengeSchemeAsync())!.Name);
  }

  private IAuthorizationPolicyProvider Policies() =>
    _provider.GetRequiredService<IAuthorizationPolicyProvider>();

  private IAuthenticationSchemeProvider SchemeProvider() =>
    _provider.GetRequiredService<IAuthenticationSchemeProvider>();
}
