using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Moq;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.AgentAccess.GetInstanceStatus;
using StockIndicators.Application.Configuration.Validation;
using StockIndicators.Application.Users;
using StockIndicators.Contracts.AgentAccess;
using StockIndicators.Contracts.Providers;
using StockIndicators.Domain.Models.Users;
using StockIndicators.Internal;
using StockIndicators.Mcp;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// The MCP endpoint driven over real HTTP, in process.
/// <para>
/// The unit tests around the tools check names, shapes and the read-only rule; they cannot see the
/// transport, and a transport is where a machine endpoint actually fails: the route not answering
/// POST, an authorization requirement a bearer token does not satisfy, a protocol revision refused, a
/// tool result that never serializes, the read-only guard answering a tool call before the tool can
/// explain itself. Those are faults of the composition, invisible until something is mapped and
/// dialed, so this file maps it and dials it with the same handler, policy, guard and tool
/// registration the application uses.
/// </para>
/// </summary>
public class AgentMcpEndpointTests : IAsyncLifetime
{
  private const string FullToken = "si_live_fullaccesstoretoken000000000000";
  private const string ReadOnlyToken = "si_live_readonlystoretoken0000000000000";

  /// <summary>A revision that carries tool annotations; the least recent one the server supports.</summary>
  private const string ProtocolVersion = "2025-06-18";

  private readonly RecordingMediator _mediator = new();
  private WebApplication _app = null!;
  private HttpClient _client = null!;

  [Fact]
  public async Task TheEndpointAdvertisesExactlyTheCatalogue()
  {
    var tools = await ListTools();
    var catalogue = AgentToolSurface.All.Select(tool => tool.Name).ToList();

    Assert.Equal(catalogue.Count, tools.Count);

    foreach (var tool in tools)
    {
      var name = tool.GetProperty("name").GetString()!;
      Assert.Contains(name, catalogue);
      Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("description").GetString()));

      // The read-only hint is how a client decides a call is safe before making it, so a tool that
      // lost its annotation - or got it backwards - is a tool an agent will misuse.
      var readOnly = tool.TryGetProperty("annotations", out var annotations)
        && annotations.TryGetProperty("readOnlyHint", out var hint)
        && hint.GetBoolean();

      Assert.Equal(AgentToolSurface.IsReadOnly(name), readOnly);
    }
  }

  [Fact]
  public async Task AnAnonymousRequestIsRefused()
  {
    Assert.Equal(HttpStatusCode.Unauthorized, (await Rpc("tools/list", "{}")).StatusCode);

    var wrongToken = await Rpc("tools/list", "{}", $"Bearer {FullToken[..^1]}x");
    Assert.Equal(HttpStatusCode.Unauthorized, wrongToken.StatusCode);
  }

  [Fact]
  public async Task AReadToolRunsAndReachesTheHandler()
  {
    var (response, answer) = await CallTool("instance_status", "{}", FullToken);

    Assert.True(response.IsSuccessStatusCode, answer.Text);
    Assert.False(answer.IsError);
    Assert.IsType<GetAgentStatusQuery>(Assert.Single(_mediator.Requests));

    // The answer is the status shape an agent plans with, camelCase field names and all. Which build
    // is answering is stamped by the tool from the process itself, so the assertion is about the
    // shape rather than about the values the use case was told to return.
    Assert.Contains("agentAccessEnabled", answer.Text, StringComparison.Ordinal);
    Assert.Contains("configuredProviders", answer.Text, StringComparison.Ordinal);
    Assert.Contains("health", answer.Text, StringComparison.Ordinal);
  }

  [Fact]
  public async Task AStoredCredentialIsNeverRepeatedToACaller()
  {
    // The settings page shows an operator their own keys; a tool answer goes into a model's context
    // and into the transcript of whoever the operator is talking to. So the surface's own answer drops
    // what the registry marks secret, while the row keeps saying whether it is there.
    var (response, answer) = await CallTool("providers_list", "{}", FullToken);

    Assert.True(response.IsSuccessStatusCode, answer.Text);
    Assert.DoesNotContain("t-SECRET-value", answer.Text, StringComparison.Ordinal);
    Assert.Contains("\"hasStored\":true", answer.Text, StringComparison.Ordinal);
    Assert.Contains("Paper", answer.Text, StringComparison.Ordinal);
  }

  [Fact]
  public async Task AReadOnlyCallerIsRefusedBeforeAHandlerRuns()
  {
    var (response, answer) = await CallTool(
      "subscription_create",
      """{"subscription":{"ticker":"AAPL","exchange":"NASDAQ","alertType":"PriceCrossesAbove","threshold":1}}""",
      ReadOnlyToken);

    // Refused as a tool error the model can read, not as an HTTP failure it has to guess about, and
    // refused in front of the use case: the command was never sent.
    Assert.True(response.IsSuccessStatusCode, answer.Text);
    Assert.True(answer.IsError);
    Assert.Contains("read-only", answer.Text, StringComparison.Ordinal);
    Assert.Empty(_mediator.Requests);
  }

  [Fact]
  public async Task ARefusedCallSaysWhyInItsOwnName()
  {
    // The library hides an exception's message from a client on purpose, and a hidden reason is an
    // agent left guessing: the surface's own filter is what keeps the explanation of a refusal, the
    // same explanation REST gives a browser.
    _mediator.RejectWith = new ValidationException("indicator must be one of the names indicators_list answers", null);

    var (response, answer) = await CallTool("instance_status", "{}", FullToken);

    Assert.True(response.IsSuccessStatusCode, answer.Text);
    Assert.True(answer.IsError);
    Assert.Contains("indicator must be one of the names indicators_list answers", answer.Text, StringComparison.Ordinal);
    Assert.Contains("instance_status", answer.Text, StringComparison.Ordinal);
  }

  private async Task<List<JsonElement>> ListTools()
  {
    var response = await Rpc("tools/list", "{}", $"Bearer {FullToken}");
    Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

    var body = await ReadJsonAsync(response);
    return body.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
  }

  private async Task<(HttpResponseMessage Response, ToolAnswer Answer)> CallTool(string tool, string arguments, string bearer)
  {
    var response = await Rpc(
      "tools/call",
      $$"""{"name":"{{tool}}","arguments":{{arguments}}}""",
      $"Bearer {bearer}");

    return (response, ToolAnswer.Read(await ReadJsonAsync(response)));
  }

  private async Task<HttpResponseMessage> Rpc(string method, string @params, string? authorization = null)
  {
    var request = new HttpRequestMessage(HttpMethod.Post, AgentToolSurface.EndpointPath)
    {
      Content = new StringContent(
        $$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{@params}}}""",
        Encoding.UTF8,
        "application/json"),
    };
    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
    request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", ProtocolVersion);
    if (authorization is not null)
      request.Headers.TryAddWithoutValidation("Authorization", authorization);

    return await _client.SendAsync(request);
  }

  /// <summary>
  /// The answer as JSON, whether the transport replied with a JSON body or with one SSE frame: both
  /// are answers a Streamable HTTP server may send for a request.
  /// </summary>
  private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
  {
    var body = await response.Content.ReadAsStringAsync();
    var payload = body
      .Split('\n')
      .Where(line => line.StartsWith("data:", StringComparison.Ordinal))
      .Select(line => line[5..].Trim())
      .LastOrDefault() ?? body;

    return JsonDocument.Parse(payload);
  }

  public async Task InitializeAsync()
  {
    var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
    builder.WebHost.UseTestServer();

    builder.Services.AddLogging();
    builder.Services.AddRouting();
    // No environment credential in these tests: both callers are tokens of the settings page's own
    // shape, which is also what carries the read-only flag.
    builder.Services.Configure<AgentAccessOptions>(options => options.Token = string.Empty);
    builder.Services.Configure<StockIndicators.Application.Auth.LocalAuthOptions>(options => options.Password = "operator-password");

    // The same composition as the application's machine surface: the bearer handler that decides who
    // the caller is, the read-only guard that answers for REST writes, the caller built from the
    // request, and the tools registered once for the assembly.
    builder.Services
      .AddAuthentication()
      .AddScheme<AuthenticationSchemeOptions, AgentTokenAuthenticationHandler>(AgentPrincipal.SchemeName, _ => { });
    builder.Services.AddAuthorization();
    builder.Services.AddSingleton(MockStore());
    builder.Services.AddSingleton(new LocalUserProvisioner(MockUserRepository()));
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped(calls =>
      AgentCallerFactory.From(calls.GetRequiredService<IHttpContextAccessor>().HttpContext));
    builder.Services.AddSingleton<IMediator>(_mediator);
    builder.Services
      .AddMcpServer()
      .WithHttpTransport()
      .WithToolsFromAssembly(typeof(AgentToolSurface).Assembly, AgentJson.Options)
      .WithRequestFilters(AgentToolErrorFilter.Add);

    _app = builder.Build();
    _app.UseAuthentication();
    _app.UseAgentReadOnlyGuard();
    _app.UseAuthorization();
    _app.MapMcp(AgentToolSurface.EndpointPath)
      .RequireAuthorization(policy => policy.AddAuthenticationSchemes(AgentPrincipal.SchemeName).RequireAuthenticatedUser());
    await _app.StartAsync();

    _client = _app.GetTestClient();
  }

  public async Task DisposeAsync()
  {
    _client.Dispose();
    await _app.StopAsync();
    await _app.DisposeAsync();
  }

  /// <summary>
  /// Two credentials of the settings page's own shape, so a test says "the read-only token" rather
  /// than "a principal with a claim": what the environment token is, and what a wrong secret costs,
  /// are the bearer handler's own tests.
  /// </summary>
  private static IAgentTokenStore MockStore()
  {
    var tokens = new[]
    {
      Stored(FullToken, readOnly: false),
      Stored(ReadOnlyToken, readOnly: true),
    };

    var store = new Mock<IAgentTokenStore>();
    store.Setup(s => s.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(tokens);
    store.Setup(s => s.MarkUsedAsync(It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()));
    return store.Object;
  }

  private static AgentToken Stored(string secret, bool readOnly) => new()
  {
    Id = $"token-{readOnly}",
    Name = readOnly ? "reader" : "writer",
    SecretHash = AgentTokenSecret.Hash(secret),
    Hint = AgentTokenSecret.Hint(secret),
    ReadOnly = readOnly,
    Created = DateTimeOffset.UtcNow.AddDays(-1),
  };

  private static IUserRepository MockUserRepository()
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

  /// <summary>
  /// A mediator that keeps the use cases out of the picture: what these tests assert is which request
  /// a tool produced, never what a handler did with it.
  /// </summary>
  private sealed class RecordingMediator : IMediator
  {
    public List<object> Requests { get; } = [];

    /// <summary>
    /// When set, every request that is not the one status test answers fails with it: the way a use
    /// case refuses a bad argument, without a handler to throw it.
    /// </summary>
    public Exception? RejectWith { get; set; }

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
      Requests.Add(request);

      if (RejectWith is not null)
        throw RejectWith;

      return request switch
      {
        // The provider row of the settings page, with one field the registry marks secret: the secret
        // test reads this answer back to see what a caller is really given.
        IRequest<IReadOnlyList<ProviderDto>> => Task.FromResult((TResponse)(object)new[]
        {
          new ProviderDto(
            Code: "tinkoff",
            DisplayName: "Tinkoff",
            Kind: "data",
            DocsUrl: "https://tinkoff.github.io/investAPI/",
            Markets: ["MOEX"],
            AutoConfigured: false,
            Enabled: true,
            Configured: true,
            HasStoredSettings: true,
            RestartPending: false,
            Fields: [
              new ProviderFieldDto("Token", "API token", "secret", Required: true, HasStored: true, HasEnv: false, Value: "t-SECRET-value"),
              new ProviderFieldDto("Environment", "Environment", "choice", Required: false, HasStored: true, HasEnv: false, Value: "Paper", Options: ["Paper", "Live"]),
            ]),
        }),
        GetAgentStatusQuery => Task.FromResult((TResponse)(object)new AgentStatusDto(
          Version: "1.2.3",
          Commit: "deadbeef",
          PasswordConfigured: true,
          AgentAccessEnabled: true,
          EnvTokenReadOnly: false,
          StoredTokenCount: 1,
          Health: "Healthy",
          UnhealthyChecks: [],
          AnyProviderConfigured: true,
          ConfiguredProviders: ["tinkoff"],
          RestartPendingProviders: [],
          NotificationChannelsReady: ["Telegram"],
          Subscriptions: 1,
          ActiveSubscriptions: 1)),
        _ => Task.FromResult((TResponse)(object?)null!),
      };
    }

    public Task<object?> Send(object request, CancellationToken cancellationToken = default)
    {
      Requests.Add(request);
      return Task.FromResult<object?>(null);
    }

    public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default)
      where TRequest : IRequest
    {
      Requests.Add(request);
      return Task.CompletedTask;
    }

    public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
      where TNotification : INotification => Task.CompletedTask;

    public Task Publish(object notification, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default)
      => throw new NotSupportedException();

    public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default)
      => throw new NotSupportedException();
  }
}

/// <summary>
/// A tool result as the protocol carries it: text content blocks plus the flag for "the tool refused".
/// </summary>
internal sealed record ToolAnswer(bool IsError, string Text)
{
  public static ToolAnswer Read(JsonDocument body)
  {
    var result = body.RootElement.GetProperty("result");
    var text = result.GetProperty("content").EnumerateArray()
      .Aggregate(string.Empty, (current, block) => current + block.GetProperty("text").GetString());

    return new ToolAnswer(result.TryGetProperty("isError", out var isError) && isError.GetBoolean(), text);
  }
}
