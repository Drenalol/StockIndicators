using System.Text.Json;
using Newtonsoft.Json.Linq;
using StockIndicators.Domain.Models.Notifications;
using StockIndicators.Mcp;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// How a tool's answer is written: the JSON a machine reads, the Newtonsoft document types a rule
/// carries inside it, and the size an answer is allowed to reach.
/// </summary>
public class AgentJsonTests
{
  [Fact]
  public void ANewtonsoftDocumentIsWrittenAsTheJsonItHolds()
  {
    // A rule's indicator parameters and an action's payload are stored as Newtonsoft documents. An
    // agent has to read them as the JSON they contain - the object graph behind them is this server's
    // business, and writing it would answer "Type": "Object" where a period was meant.
    var rule = new
    {
      templateData = (JToken)JObject.Parse("""{"period":20,"source":"close"}"""),
      payload = (JObject)JObject.Parse("""{"notificationTemplateId":null}"""),
      missing = (JToken?)null,
    };

    Assert.Equal(
      """{"templateData":{"period":20,"source":"close"},"payload":{"notificationTemplateId":null},"missing":null}""",
      JsonSerializer.Serialize(rule, AgentJson.Options));
  }

  [Fact]
  public void EnumsAreWrittenAsTheWordsTheWebApiUses()
  {
    // The same spellings a caller read from the REST API or from the reference document, so one word
    // means one thing wherever an agent met it.
    var json = JsonSerializer.Serialize(new { channel = NotificationChannel.WebPush }, AgentJson.Options);

    Assert.Equal("""{"channel":"WebPush"}""", json);
  }

  [Fact]
  public void PropertyNamesMatchTheWebApi()
  {
    var json = JsonSerializer.Serialize(new InstrumentSample("AAPL", "NASDAQ"), AgentJson.Options);

    Assert.Equal("""{"ticker":"AAPL","exchangeName":"NASDAQ"}""", json);
  }

  [Fact]
  public void LongSeriesAreCutToTheirNewestPoints()
  {
    // A snapshot is indicator series over hundreds of candles per instrument; the newest points are
    // the ones that say what a rule is looking at, and an agent's context is not a chart cache.
    var compact = AgentJson.Compact(new { candles = Enumerable.Range(1, 500).ToArray() });

    using var document = JsonDocument.Parse(compact);

    var candles = document.RootElement.GetProperty("candles");

    Assert.Equal(AgentJson.KeepLastPoints, candles.GetArrayLength());
    Assert.Equal(500 - AgentJson.KeepLastPoints + 1, candles[0].GetInt32());
    Assert.Equal(500, candles[candles.GetArrayLength() - 1].GetInt32());
    Assert.True(document.RootElement.TryGetProperty("_trim", out _));
  }

  [Fact]
  public void AShortAnswerIsPassedThroughUntouched()
  {
    var compact = AgentJson.Compact(new { candles = new[] { 1, 2, 3 } });

    Assert.DoesNotContain("_trim", compact);
    Assert.Equal("""{"candles":[1,2,3]}""", compact);
  }

  private sealed record InstrumentSample(string Ticker, string? ExchangeName);
}
