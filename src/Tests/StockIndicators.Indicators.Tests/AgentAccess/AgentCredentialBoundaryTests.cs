using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.Auth;
using StockIndicators.Application.Users;
using StockIndicators.Domain.Models.Users;
using StockIndicators.Internal;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// Which credential opens which door, driven over HTTP.
/// <para>
/// An installation has one account and two ways to prove it, and the whole design of the machine
/// credential rests on one asymmetry: a token opens everything the operator's own dashboard opens,
/// except the endpoint that hands out tokens. That exception is not visible from the token endpoint's
/// own tests (a cookie opens it, which proves nothing) - it exists only in how authentication is
/// composed, and a composition can be wrong in a way every unit test agrees with. An earlier revision
/// of this wiring expressed "cookie or token" as a default policy naming both schemes, and a live
/// request carrying a token answered 200 from the token controller: a credential that issues
/// credentials is not a limited credential but a skeleton key.
/// </para>
/// </summary>
public class AgentCredentialBoundaryTests : IAsyncLifetime
{
  private const string Token = "si_live_boundarytesttoken0000000000000";

  private WebApplication _app = null!;
  private HttpClient _client = null!;

  [Fact]
  public async Task AMachineCredentialOpensWhatTheOperatorOwns()
  {
    // The point of the bearer token: every ordinary endpoint of the installation, without the caller
    // having to know that a cookie scheme exists.
    Assert.Equal(HttpStatusCode.OK, await Get("/api/agent/status", Token));
  }

  [Fact]
  public async Task AMachineCredentialDoesNotOpenTheEndpointThatIssuesCredentials()
  {
    Assert.Equal(HttpStatusCode.Unauthorized, await Post("/api/agent-token", Token));
  }

  [Theory]
  [InlineData("/api/agent/status")]
  [InlineData("/api/agent-token")]
  public async Task NothingIsOpenToACallerWithoutACredential(string path)
  {
    Assert.Equal(HttpStatusCode.Unauthorized, await Get(path, bearer: null));
  }

  private async Task<HttpStatusCode> Get(string path, string? bearer) => await Send(new HttpRequestMessage(HttpMethod.Get, path), bearer);

  private async Task<HttpStatusCode> Post(string path, string? bearer) => await Send(new HttpRequestMessage(HttpMethod.Post, path), bearer);

  private async Task<HttpStatusCode> Send(HttpRequestMessage request, string? bearer)
  {
    if (bearer is not null)
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

    return (await _client.SendAsync(request)).StatusCode;
  }

  public async Task InitializeAsync()
  {
    var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
    builder.WebHost.UseTestServer();

    builder.Services.AddLogging();
    builder.Services.AddRouting();
    builder.Services.AddDataProtection();
    builder.Services.Configure<AgentAccessOptions>(options => options.Token = string.Empty);
    builder.Services.Configure<LocalAuthOptions>(options => options.Password = "operator-password");
    builder.Services.AddSingleton(MockStore());
    builder.Services.AddSingleton(new LocalUserProvisioner(MockUsers()));

    // The installation's own composition, and the two endpoints in the shape the real ones declare
    // them: the token controller names the cookie scheme, everything else inherits the default.
    builder.Services.AddInstallationAuthentication(TimeSpan.FromHours(1));

    // The authorization data the two controllers carry, in the shape the real ones declare it.
    var tokenEndpoint = new AuthorizeAttribute { AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme };

    _app = builder.Build();
    _app.UseAuthentication();
    _app.UseAuthorization();
    _app.MapGet("/api/agent/status", () => Results.Ok()).RequireAuthorization();
    _app.MapGet("/api/agent-token", () => Results.Ok()).RequireAuthorization(tokenEndpoint);
    _app.MapPost("/api/agent-token", () => Results.Ok()).RequireAuthorization(tokenEndpoint);
    await _app.StartAsync();

    _client = _app.GetTestClient();
  }

  public async Task DisposeAsync()
  {
    _client.Dispose();
    await _app.StopAsync();
    await _app.DisposeAsync();
  }

  private static IAgentTokenStore MockStore()
  {
    var tokens = new[]
    {
      new AgentToken
      {
        Id = "token-1",
        Name = "test",
        SecretHash = AgentTokenSecret.Hash(Token),
        Hint = AgentTokenSecret.Hint(Token),
        Created = DateTimeOffset.UtcNow,
      },
    };

    var store = new Mock<IAgentTokenStore>();
    store.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(tokens);
    return store.Object;
  }

  private static IUserRepository MockUsers()
  {
    var users = new Mock<IUserRepository>();
    users.Setup(u => u.GetAnyAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new User
    {
      Id = Guid.NewGuid(),
      Email = LocalUserProvisioner.LocalEmail,
      DisplayName = "Local",
    });
    return users.Object;
  }
}
