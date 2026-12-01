using System.Reflection;
using ModelContextProtocol.Server;
using StockIndicators.Mcp;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// The catalogue of machine tools has to stay true to the tools the endpoint actually offers: an
/// agent reads one document, and a tool that exists but is not in it is a tool nobody will call,
/// while a tool in it that does not exist is an agent failing in a way its documentation did not
/// predict. The read-only column is checked for the same reason - it is a security boundary, so it
/// cannot live only in prose.
/// </summary>
public class AgentToolSurfaceTests
{
  private static readonly Assembly Api = typeof(AgentToolSurface).Assembly;

  [Fact]
  public void EveryCataloguedToolIsExposedOnce()
  {
    var exposed = ToolMethods()
      .Select(Name)
      .ToList();

    foreach (var (tool, _, _) in AgentToolSurface.All)
      Assert.Equal(1, exposed.Count(name => name == tool));
  }

  [Fact]
  public void EveryExposedToolIsCatalogued()
  {
    var catalogued = AgentToolSurface.All.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);

    var orphans = ToolMethods()
      .Select(Name)
      .Where(name => !catalogued.Contains(name))
      .ToList();

    Assert.Empty(orphans);
  }

  [Fact]
  public void CatalogueIsWellFormed()
  {
    var names = new HashSet<string>(StringComparer.Ordinal);

    foreach (var tool in AgentToolSurface.All)
    {
      Assert.Matches("^[a-z]+(_[a-z]+)*$", tool.Name);
      Assert.True(names.Add(tool.Name), $" '{tool.Name}' is catalogued twice");

      // The summary is what an agent reads in tools/list: it has to be a sentence, not a stub.
      Assert.True(tool.Summary.Length > 40, $"'{tool.Name}' has no usable summary");
      Assert.EndsWith(".", tool.Summary);
      Assert.DoesNotContain("—", tool.Summary);
      Assert.DoesNotContain("--", tool.Summary);
    }
  }

  [Fact]
  public void ToolDescriptionsComeFromTheCatalogue()
  {
    // The tool's own [Description] is what the protocol answers with, and the catalogue is what the
    // reference document is written from: one of the two has to be the source.
    var summaries = AgentToolSurface.All.ToDictionary(tool => tool.Name, tool => tool.Summary);

    foreach (var method in ToolMethods())
    {
      var description = method.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description;

      Assert.NotNull(description);
      Assert.Equal(summaries[Name(method)], description);
    }
  }

  [Fact]
  public void ReadOnlyFlagIsTheSameInBothPlacesItIsWritten()
  {
    var catalogued = AgentToolSurface.All.ToDictionary(tool => tool.Name, tool => tool.ReadOnly);

    foreach (var method in ToolMethods())
    {
      var name = Name(method);

      Assert.Equal(catalogued[name], method.GetCustomAttribute<McpServerToolAttribute>()!.ReadOnly);
      Assert.Equal(catalogued[name], AgentToolSurface.IsReadOnly(name));
    }
  }

  [Fact]
  public void AToolALimitedCredentialMayCallIsNeverMarkedDestructive()
  {
    foreach (var method in ToolMethods().Where(method => AgentToolSurface.IsReadOnly(Name(method))))
      Assert.False(method.GetCustomAttribute<McpServerToolAttribute>()!.Destructive);
  }

  [Fact]
  public void ANameNobodyRegisteredIsNotSomethingALimitedCredentialMayCall()
  {
    Assert.False(AgentToolSurface.IsReadOnly("rule_create"));
    Assert.False(AgentToolSurface.IsReadOnly("instance_restart"));
    Assert.False(AgentToolSurface.IsReadOnly("not_a_tool"));

    Assert.True(AgentToolSurface.IsReadOnly(AgentToolSurface.InstanceStatus));
    Assert.True(AgentToolSurface.IsReadOnly(AgentToolSurface.SubscriptionSnapshot));
  }

  [Fact]
  public void EveryToolTakesItsCallerSoThatItKnowsWhomToRefuse()
  {
    // A tool that never looks at its caller cannot enforce a read-only credential or attribute its
    // work to the installation's account: both come from the same injected value.
    foreach (var method in ToolMethods())
      Assert.Contains(method.GetParameters(), parameter => parameter.ParameterType == typeof(AgentCaller));
  }

  [Fact]
  public void EveryToolCancelsWithItsRequest()
  {
    foreach (var method in ToolMethods())
      Assert.Contains(method.GetParameters(), parameter => parameter.ParameterType == typeof(CancellationToken));
  }

  private static IEnumerable<MethodInfo> ToolMethods() =>
    Api.GetTypes()
      .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
      .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
      .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null);

  private static string Name(MethodInfo method) =>
    method.GetCustomAttribute<McpServerToolAttribute>()!.Name ?? method.Name;
}
