using System.ComponentModel;
using MediatR;
using ModelContextProtocol.Server;
using StockIndicators.Application.Charts;
using StockIndicators.Application.Indicators.GetIndicatorCatalog;
using StockIndicators.Application.Indicators.GetIndicatorSchema;
using StockIndicators.Application.Instruments.GetInstrumentChart;
using StockIndicators.Application.Instruments.GetInstruments;
using StockIndicators.Application.Rules.GetRulePresets;
using StockIndicators.Contracts.Rules;
using StockIndicators.Domain.Models.Indicators;
using StockIndicators.Mcp;

namespace StockIndicators.Mcp.Tools;

/// <summary>
/// What can be built: indicators and their parameters, the rule shapes the product ships with, and
/// the instruments the operator's providers can actually watch.
/// </summary>
[McpServerToolType]
public static class CatalogTools
{
  /// <summary>Candles an agent gets to look at: enough to see the last weeks, not a year of history.</summary>
  private const int ChartCandles = 40;

  [McpServerTool(Name = AgentToolSurface.IndicatorsList, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.IndicatorsListSummary)]
  public static async Task<IndicatorCatalogDto[]> Indicators(
    AgentCaller caller,
    IMediator mediator,
    [Description("Language of the descriptions: en, ru, be, uk, de, es, fr, it or pt-BR.")]
    string language = "en",
    CancellationToken cancellationToken = default) =>
    await mediator.Send(new GetIndicatorCatalogQuery(language), cancellationToken);

  [McpServerTool(Name = AgentToolSurface.IndicatorSchema, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.IndicatorSchemaSummary)]
  public static async Task<IndicatorSchemaDto> Schema(
    AgentCaller caller,
    IMediator mediator,
    [Description("Indicator name, exactly as indicators_list names it (\"Ema\", \"Rsi\", \"Close\").")]
    string indicator,
    [Description("Language of the descriptions: en, ru, be, uk, de, es, fr, it or pt-BR.")]
    string language = "en",
    CancellationToken cancellationToken = default) =>
    await mediator.Send(
      new GetIndicatorSchemaQuery(AgentEnums.Required<Indicator>(indicator, "indicator"), language),
      cancellationToken);

  [McpServerTool(Name = AgentToolSurface.RulePresets, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.RulePresetsSummary)]
  public static async Task<IReadOnlyList<RulePresetDto>> Presets(
    AgentCaller caller,
    IMediator mediator,
    [Description("Language of the names and descriptions: en, ru, be, uk, de, es, fr, it or pt-BR.")]
    string language = "en",
    CancellationToken cancellationToken = default) =>
    await mediator.Send(new GetRulePresetsQuery(language), cancellationToken);

  [McpServerTool(Name = AgentToolSurface.InstrumentsSearch, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.InstrumentsSearchSummary)]
  public static async Task<PaginatedResult<InstrumentDto>> Instruments(
    AgentCaller caller,
    IMediator mediator,
    [Description("Ticker, name (transliterated names included) or a fragment of one: \"aapl\", \"Сбер\", \"btc\".")]
    string? search = null,
    [Description("Keep only this exchange, as instruments_search answers it: NASDAQ, NYSE, MOEX, USQUALITY... Empty for crypto venues.")]
    string? exchange = null,
    [Description("Keep only this instrument type: Stock, Bond, Etf, Option, Future.")]
    string? type = null,
    [Description("1-based page.")]
    int page = 1,
    [Description("How many instruments to answer, 1..100. Small on purpose: an agent reads a handful at a time.")]
    int pageSize = 10,
    CancellationToken cancellationToken = default) =>
    await mediator.Send(
      new GetInstrumentsQuery(search, type, page, pageSize, exchangeName: exchange, userId: caller.UserId),
      cancellationToken);

  [McpServerTool(Name = AgentToolSurface.InstrumentChart, ReadOnly = true, Destructive = false)]
  [Description(AgentToolSurface.InstrumentChartSummary)]
  public static async Task<AgentChartSnapshot> Chart(
    AgentCaller caller,
    IMediator mediator,
    [Description("Ticker, as instruments_search answered it.")]
    string ticker,
    [Description("Exchange of that instrument, as instruments_search answered it.")]
    string? exchange = null,
    CancellationToken cancellationToken = default)
  {
    var chart = await mediator.Send(new GetInstrumentChartQuery(ticker, exchange, caller.UserId), cancellationToken);

    if (chart is null)
      throw new Application.Configuration.Validation.ValidationException(
        $"No data for '{ticker}'" + (string.IsNullOrWhiteSpace(exchange) ? "" : $" on '{exchange}'") +
        ": the instrument is unknown to the enabled providers, or a provider key is missing. Check providers_list and instruments_search.",
        null);

    var candles = chart.Candles;
    var newest = candles.Count > ChartCandles ? candles.Skip(candles.Count - ChartCandles).ToArray() : candles.ToArray();

    return new AgentChartSnapshot(
      chart.Title,
      chart.Session,
      chart.LastCandleAt,
      newest.Length == 0 ? null : newest[^1].Close,
      newest);
  }
}

/// <summary>
/// What an instrument looks like right now, in the size of a tool result.
/// <para>
/// <see cref="Candles"/> is the newest window of the series the dashboard plots, oldest first, with
/// <c>Time</c> in unix seconds. Indicator overlays are left out on purpose: the values a rule compares
/// are what <c>indicator_schema</c> and <c>subscription_snapshot</c> describe.
/// </para>
/// </summary>
public sealed record AgentChartSnapshot(
  string Title,
  string? Session,
  DateTime? LastCandleAt,
  double? LastClose,
  IReadOnlyList<ChartCandleData> Candles);
