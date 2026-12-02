using StockIndicators.Mcp;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// The reference document an agent reads, checked against the tools it will actually get.
/// <para>
/// <c>web/public/agent-api.md</c> is what a stranger's agent reads before it touches an installation,
/// and it is the one part of this surface nobody executes: a row that no longer matches the tool - a
/// name that was renamed, a summary that stopped being true, a write advertised as safe - is a model
/// acting on a lie, with no test failing and no error anywhere. So the table is compared line by line
/// with <see cref="AgentToolSurface"/>, the same list the tool attributes are built from.
/// </para>
/// </summary>
public class AgentApiDocumentTests
{
  private static readonly string DocumentPath = Path.Combine(
    FindRepositoryRoot(), "web", "public", "agent-api.md");

  [Fact]
  public void TheDocumentExists() => Assert.True(File.Exists(DocumentPath), $"No agent reference at {DocumentPath}");

  [Fact]
  public void TheToolTableIsTheCatalogue()
  {
    var rows = ReadToolTable();

    Assert.Equal(AgentToolSurface.All.Count, rows.Count);

    foreach (var (name, readOnly, summary) in rows)
    {
      var tool = Assert.Single(AgentToolSurface.All, entry => entry.Name == name);

      // "read" is the word a reader - and a model - acts on: it is what tells it whether the call is
      // safe to make without asking, so it has to be the catalogue's answer, not the writer's.
      Assert.Equal(tool.ReadOnly, readOnly);
      Assert.Equal(tool.Summary, summary);
    }
  }

  [Fact]
  public void EveryToolIsDocumentedExactlyOnce()
  {
    var names = ReadToolTable().Select(row => row.Name).ToList();

    Assert.Equal(AgentToolSurface.All.Select(tool => tool.Name).OrderBy(name => name), names.OrderBy(name => name));
  }

  [Fact]
  public void TheCredentialAndTheEndpointAreNamedTheWayTheCodeNamesThem()
  {
    var text = File.ReadAllText(DocumentPath);

    // Things an agent gets wrong expensively: the path it dials, the header it sends, the environment
    // variable that bootstraps the first token, and the fact that a token cannot mint tokens.
    Assert.Contains("POST /mcp", text, StringComparison.Ordinal);
    Assert.Contains(AgentToolSurface.EndpointPath, text, StringComparison.Ordinal);
    Assert.Contains("Authorization: Bearer", text, StringComparison.Ordinal);
    Assert.Contains("SI_AGENT_TOKEN", text, StringComparison.Ordinal);
    Assert.Contains("readOnly", text, StringComparison.Ordinal);
  }

  [Fact]
  public void TheModelFacingIndexPointsAtBothDocuments()
  {
    // llms.txt is what a model reads before it knows this product exists. If it stops naming the
    // reference and the prompt, everything written for agents becomes unfindable without any
    // consumer failing: a model that never sees the link never goes looking for the file.
    var path = Path.Combine(FindRepositoryRoot(), "web", "public", "llms.txt");
    Assert.True(File.Exists(path), $"No model-facing index at {path}");

    var text = File.ReadAllText(path);

    Assert.Contains("/agent-api.md", text, StringComparison.Ordinal);
    Assert.Contains("/agent-prompt.md", text, StringComparison.Ordinal);
    Assert.Contains("Machine access", text, StringComparison.Ordinal);
  }

  [Fact]
  public void ThePromptDocumentIsOneFenceTheLandingCanCut()
  {
    // web/src/lib/agentPrompt.ts copies the fenced block of agent-prompt.md, and the landing shows
    // exactly what it copies. A document whose fences drifted would make the button hand over the
    // prose around the prompt, or nothing at all, with no error anywhere to read.
    var path = Path.Combine(FindRepositoryRoot(), "web", "public", "agent-prompt.md");
    Assert.True(File.Exists(path), $"No agent prompt at {path}");

    var lines = File.ReadAllLines(path);
    var fences = lines
      .Select((line, index) => (line, index))
      .Where(pair => pair.line.Trim().StartsWith("```", StringComparison.Ordinal))
      .Select(pair => pair.index)
      .ToList();

    Assert.Equal(2, fences.Count);

    var body = lines[(fences[0] + 1)..fences[1]];
    Assert.Contains(body, line => line.Contains("Stock Indicators", StringComparison.Ordinal));
  }

  /// <summary>
  /// The rows of the tool table: <c>| `name` | read | summary |</c>, in the order they are written.
  /// </summary>
  private static List<(string Name, bool ReadOnly, string Summary)> ReadToolTable()
  {
    var rows = new List<(string, bool, string)>();

    foreach (var line in File.ReadLines(DocumentPath))
    {
      var trimmed = line.Trim();
      if (!trimmed.StartsWith("| `", StringComparison.Ordinal) || !trimmed.EndsWith("|", StringComparison.Ordinal))
        continue;

      var cells = trimmed[1..^1].Split('|').Select(cell => cell.Trim()).ToArray();
      if (cells.Length != 3 || !cells[0].StartsWith('`') || !cells[0].EndsWith('`'))
        continue;

      var name = cells[0][1..^1];
      var readOnly = cells[1] switch
      {
        "read" => true,
        "write" => false,
        _ => throw new Xunit.Sdk.XunitException($"Row '{name}' must be marked read or write, not '{cells[1]}'."),
      };

      rows.Add((name, readOnly, cells[2]));
    }

    Assert.NotEmpty(rows);
    return rows;
  }

  private static string FindRepositoryRoot()
  {
    // The tests run from a build output under src/Tests/, and the document lives on the frontend side
    // of the repository: walk up to the checkout, identified by having both halves.
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null &&
           !(File.Exists(Path.Combine(directory.FullName, "README.md")) &&
             Directory.Exists(Path.Combine(directory.FullName, "web")) &&
             File.Exists(Path.Combine(directory.FullName, "src", "stock-indicators.sln"))))
      directory = directory.Parent;

    return directory?.FullName
      ?? throw new Xunit.Sdk.XunitException("Could not find the repository root to read web/public/agent-api.md from.");
  }
}
