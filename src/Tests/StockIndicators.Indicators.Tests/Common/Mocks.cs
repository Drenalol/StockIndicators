using System.Text;
using LazyCache;
using Microsoft.Extensions.FileProviders;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Serilog.Core;
using StockIndicators.Abstract;
using StockIndicators.Domain.Models.Candles;
using StockIndicators.Domain.Models.Indicators;
using StockIndicators.Infrastructure.Domain.Candles;
using StockIndicators.Infrastructure.Domain.Indicators;
using Xunit;

namespace StockIndicators.Indicators.Tests.Common;

[CollectionDefinition(nameof(SharedContext))]
public class SharedContext : ICollectionFixture<IndicatorCacheFixture>, ICollectionFixture<CandleRepositoryFixture>;

public class IndicatorCacheFixture
{
  public readonly IIndicatorCache IndicatorCache;

  public IndicatorCacheFixture()
  {
    IndicatorCache = new IndicatorInMemoryCache(new CachingService());
  }
}

public class CandleRepositoryFixture : IAsyncLifetime
{
  public ICandleRepository CandleRepository = null!;

  private Candle[] _candles = [];
  private Dictionary<TimeFrame, int> _shifts = [];

  public async Task InitializeAsync()
  {
    var candleCache = new CandleInMemoryCache(new CachingService(), new NoopCandleStore(), Logger.None);

    _candles = await GetFromEmbeddedResourceAsync().ToArrayAsync();

    _shifts = _candles
      .GroupBy(candle => candle.TimeFrame)
      .ToDictionary(grouping => grouping.Key, grouping => Anchor(grouping.Key, grouping.Max(candle => candle.Timestamp)));

    foreach (var candle in _candles)
      candle.Timestamp = Shift(candle.TimeFrame, candle.Timestamp);

    await candleCache.AddRangeAsync(_candles, false);

    CandleRepository = new CachedCandleRepository(candleCache, [], Logger.None);

    // The dataset is historical and fixed, while the candle cache reads a rolling window that ends at
    // the clock: the accumulator starts at UtcNow - GetMaxPeriod(timeFrame), so the head of a fixed
    // window silently falls out of what can be read at all as the clock advances, and an indicator
    // computed over the shortened series fails as a wrong decimal and nothing else. The dataset is
    // therefore moved forward by whole units of its own time frame, until its newest candle sits within
    // the last unit before the clock. Whole units keep every candle on the slot the cache asks about -
    // a month candle lands on the first of a month, a day candle keeps its weekday, so the dataset's
    // own weekend markers stay weekends.
    static int Anchor(TimeFrame timeFrame, DateTime newest)
    {
      var now = DateTime.UtcNow;

      return timeFrame == TimeFrame.Month
        ? (now.Year - newest.Year) * 12 + now.Month - newest.Month - 1
        : (int)Math.Floor((now.Date - newest).TotalDays / 7) - 1;
    }

    async IAsyncEnumerable<Candle> GetFromEmbeddedResourceAsync()
    {
      var provider = new EmbeddedFileProvider(typeof(CandleRepositoryFixture).Assembly, "StockIndicators.Indicators.Tests.Common");
      var jsonSerializer = new JsonSerializer
      {
        ContractResolver = new DefaultContractResolver
        {
          NamingStrategy = new SnakeCaseNamingStrategy()
        }
      };

      foreach (var file in provider.GetDirectoryContents("/"))
      {
        await using var stream = file.CreateReadStream();
        using var streamReader = new StreamReader(stream, Encoding.UTF8);

        var dictionary = (Dictionary<DateTime, Candle>?)jsonSerializer.Deserialize(streamReader, typeof(Dictionary<DateTime, Candle>));

        if (dictionary == null)
          continue;

        foreach (var (_, candle) in dictionary)
          yield return candle;
      }
    }
  }

  public Task DisposeAsync() => Task.CompletedTask;

  /// <summary>
  /// Candles of the dataset for a window in the dataset's own dates, which is what a test states its
  /// expectations in. The window is moved by the same shift as the dataset and the answer is checked
  /// against what the dataset holds for it: the candle repository answers a window it cannot cover as
  /// well, just shortly, and the caller's expected values describe the full one.
  /// </summary>
  public async Task<Candle[]> GetCandlesAsync(string ticker, TimeFrame timeFrame, DateTime start, DateTime end)
  {
    var (from, to) = (Shift(timeFrame, start), Shift(timeFrame, end));

    var candles = await CandleRepository.GetCandlesAsync(ticker, null, from, to, timeFrame);

    var expected = _candles
      .Where(candle => candle.Ticker == ticker && candle.TimeFrame == timeFrame && candle.IsNotEmpty)
      .Where(candle => Slot(candle) >= from && Slot(candle) <= to)
      .OrderBy(candle => candle.Timestamp)
      .ToList();

    var served = candles.Select(candle => candle.Timestamp).ToList();

    Assert.True(
      served.Count == expected.Count && served.Zip(expected).All(pair => pair.First == pair.Second.Timestamp),
      $"""
        The dataset holds {expected.Count} {timeFrame} candles of {ticker} for {start:yyyy-MM-dd} - {end:yyyy-MM-dd},
        starting {expected.FirstOrDefault()?.Timestamp.ToString("yyyy-MM-dd") ?? "nothing"}, but the candle repository
        served {candles.Length}, starting {candles.FirstOrDefault()?.Timestamp.ToString("yyyy-MM-dd") ?? "nothing"}.
        The cache reads the rolling window the clock leaves it, so this window reaches further back than
        the dataset's shift carries it - and a window served short is an indicator computed over candles
        other than the ones the expected values came from.
        """);

    return candles;
  }

  private DateTime Shift(TimeFrame timeFrame, DateTime value) =>
    _shifts.TryGetValue(timeFrame, out var units)
      ? timeFrame == TimeFrame.Month ? value.AddMonths(units) : value.AddDays(units * 7L)
      : value;

  /// <summary>
  /// The slot the candle cache keys a candle by: its own instant for the intraday frames, the period
  /// it belongs to for the day-precision ones, whose stored timestamp carries the provider's offset.
  /// </summary>
  private static DateTime Slot(Candle candle) =>
    candle.TimeFrame is TimeFrame.Minute or TimeFrame.Hour ? candle.Timestamp : candle.Timestamp.Date;
}

public sealed class NoopCandleStore : ICandleStore
{
  public Task<Dictionary<DateTime, Candle>?> LoadAsync(string key, CancellationToken cancellationToken = default) =>
    Task.FromResult<Dictionary<DateTime, Candle>?>(null);

  public Task SaveCandlesAsync(string key, IEnumerable<Candle> candles, TimeSpan ttl, CancellationToken cancellationToken = default) =>
    Task.CompletedTask;
}
