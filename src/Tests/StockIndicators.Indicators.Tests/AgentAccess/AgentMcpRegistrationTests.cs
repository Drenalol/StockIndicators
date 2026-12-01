using System.Text.Json;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using StockIndicators.Mcp;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// The surface as an MCP client sees it: the tools the protocol library could build from this
/// assembly, and the schemas it generated for them. This is the half of the machine surface a unit
/// test of a use case never touches and the half an agent discovers by itself - a tool whose schema
/// says nothing, or whose injected services leak into its arguments, is a tool nobody can call
/// correctly.
/// </summary>
public class AgentMcpRegistrationTests : IDisposable
{
  private readonly ServiceProvider _provider;

  public AgentMcpRegistrationTests()
  {
    var services = new ServiceCollection();

    // What a tool takes from the installation instead of from its caller, registered as the
    // application registers it: "can this parameter be satisfied from DI" is the question that keeps
    // a use-case dispatcher - and a caller's identity - out of an agent's argument list.
    services.AddSingleton(new Mock<IMediator>().Object);
    services.AddScoped(_ => new AgentCaller(Guid.NewGuid(), "token-1", "claude code", false));

    services
      .AddMcpServer()
      .WithToolsFromAssembly(typeof(AgentToolSurface).Assembly, AgentJson.Options);

    _provider = services.BuildServiceProvider();
  }

  public void Dispose() => _provider.Dispose();

  [Fact]
  public void EveryCataloguedToolIsOffered()
  {
    var offered = Tools().Select(tool => tool.Name).ToList();

    Assert.Equal(AgentToolSurface.All.Count, offered.Count);
    Assert.Equal(AgentToolSurface.All.Select(tool => tool.Name).Order(StringComparer.Ordinal), offered.Order(StringComparer.Ordinal));
  }

  [Fact]
  public void AToolAdvertisesTheCataloguesOwnDescription()
  {
    var summaries = AgentToolSurface.All.ToDictionary(tool => tool.Name, tool => tool.Summary);

    foreach (var tool in Tools())
      Assert.Equal(summaries[tool.Name], tool.Description);
  }

  [Fact]
  public void TheReadOnlyNatureOfAToolIsAdvertised()
  {
    var catalogued = AgentToolSurface.All.ToDictionary(tool => tool.Name, tool => tool.ReadOnly);

    foreach (var tool in Tools())
      Assert.Equal(catalogued[tool.Name], tool.Annotations?.ReadOnlyHint ?? false);
  }

  [Fact]
  public void AWriteToolIsAdvertisedAsOne()
  {
    Assert.True(Tool(AgentToolSurface.SubscriptionDelete).Annotations?.DestructiveHint ?? false);
    Assert.True(Tool(AgentToolSurface.ProvidersSet).Annotations?.DestructiveHint ?? false);
    Assert.True(Tool(AgentToolSurface.InstanceRestart).Annotations?.DestructiveHint ?? false);

    Assert.False(Tool(AgentToolSurface.SubscriptionCreate).Annotations?.DestructiveHint ?? true);
    Assert.False(Tool(AgentToolSurface.InstanceStatus).Annotations?.DestructiveHint ?? true);
  }

  [Fact]
  public void InjectedServicesStayOutOfAnAgentsArgumentList()
  {
    // A parameter the server fills in by itself must not be one the caller may write: whoever could
    // name a user or a credential here would be acting as somebody else.
    foreach (var tool in Tools())
    {
      foreach (var name in new[] { "caller", "mediator", "cancellationtoken", "context", "services" })
        Assert.DoesNotContain(name, Arguments(tool));
    }
  }

  [Fact]
  public void CreatingASubscriptionAsksForTheInstrumentAndItsRule()
  {
    // One object rather than a handful of loose arguments: the instrument, the rule and the outputs
    // belong together, and an agent that got one of them from instruments_search reads the rest of
    // the shape from the same place.
    Assert.Equal(["subscription"], Arguments(Tool(AgentToolSurface.SubscriptionCreate)));

    var schema = Schema(Tool(AgentToolSurface.SubscriptionCreate)).GetRawText();

    foreach (var field in new[] { "ticker", "exchange", "rule", "cooldownSeconds", "outputs", "instrumentSource", "ignoreExtendedSessions" })
      Assert.Contains(field, schema);
  }

  [Fact]
  public void ATolerantToolSaysWhatItDefaultsTo()
  {
    // Optional arguments are where an agent decides alone, so the schema has to carry the default and
    // the accepted words, not just the name.
    var create = Schema(Tool(AgentToolSurface.SubscriptionCreate)).GetRawText();

    Assert.Contains("instruments_search", create);
    Assert.Contains("3600", create);
    Assert.Contains("Telegram", create);

    var condition = Schema(Tool(AgentToolSurface.RuleCreate)).GetRawText();

    Assert.Contains("CrossesAbove", condition);
    Assert.Contains("indicator_schema", condition);
  }

  [Fact]
  public void AToolWithNoArgumentsSaysSo()
  {
    Assert.Empty(Arguments(Tool(AgentToolSurface.InstanceStatus)));
    Assert.Empty(Arguments(Tool(AgentToolSurface.RulesList)));
    Assert.Empty(Arguments(Tool(AgentToolSurface.ProvidersList)));
  }

  private List<Tool> Tools() =>
    _provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection
      .Select(tool => tool.ProtocolTool)
      .ToList();

  private Tool Tool(string name) =>
    Tools().Single(tool => tool.Name == name);

  private static string[] Arguments(Tool tool)
  {
    var schema = Schema(tool);

    return schema.TryGetProperty("properties", out var properties)
      ? [.. properties.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal)]
      : [];
  }

  private static JsonElement Schema(Tool tool) =>
    JsonDocument
      .Parse(tool.InputSchema.ValueKind is JsonValueKind.Undefined ? "{}" : tool.InputSchema.GetRawText())
      .RootElement;
}
