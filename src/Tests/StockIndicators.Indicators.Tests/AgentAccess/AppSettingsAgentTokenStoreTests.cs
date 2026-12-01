using System.Text.Json;
using LazyCache;
using LazyCache.Providers;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Serilog.Core;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.Onboarding;
using StockIndicators.Infrastructure.Domain.AgentAccess;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

/// <summary>
/// The storage rules machine credentials live by: the secret is never stored, a write is visible to
/// the next read in the same process (a revoked token must stay revoked), "last used" is coarse, and
/// a document this build cannot read costs the tokens and nothing else.
/// </summary>
public class AppSettingsAgentTokenStoreTests
{
  private readonly Dictionary<string, string> _rows = [];
  private readonly Mock<IAppSettingsStore> _settings = new();
  private readonly AppSettingsAgentTokenStore _store;

  public AppSettingsAgentTokenStoreTests()
  {
    // The jsonb table behind the real store, kept as the key/value pair it is: what the tests assert
    // about is the document the store writes, so the fake has to show it.
    _settings
      .Setup(s => s.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string key, CancellationToken _) => _rows.GetValueOrDefault(key));

    _settings
      .Setup(s => s.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Returns((string key, string value, CancellationToken _) =>
      {
        _rows[key] = value;
        return Task.CompletedTask;
      });

    // A cache of its own per test: LazyCache's parameterless constructor hands out one shared
    // process-wide memory cache, and these tests are about exactly when a cached read stops
    // answering - a token cached by a neighbouring test would be read as this one's state.
    _store = new AppSettingsAgentTokenStore(
      _settings.Object,
      new CachingService(new Lazy<ICacheProvider>(() => new MemoryCacheProvider(new MemoryCache(new MemoryCacheOptions())))),
      Logger.None);
  }

  [Fact]
  public async Task Create_StoresADigestAndAHintButNeverTheSecret()
  {
    var created = await _store.CreateAsync("claude code", readOnly: false);

    var stored = _rows[AppSettingsAgentTokenStore.StateKey];

    // The secret never reaches the row: the settings page lists tokens and cannot reveal one, and a
    // database dump teaches an attacker nothing it could not already get from a hint.
    Assert.DoesNotContain(created.Secret, stored);

    using var document = JsonDocument.Parse(stored);
    var row = document.RootElement[0];

    Assert.Equal(created.Token.Id, row.GetProperty("id").GetString());
    Assert.Equal(created.Token.SecretHash, row.GetProperty("secretHash").GetString());
    Assert.Equal(created.Token.Hint, row.GetProperty("hint").GetString());
    Assert.Equal(JsonValueKind.String, row.GetProperty("created").ValueKind);

    Assert.True(AgentTokenSecret.MatchesDigest(created.Secret, created.Token.SecretHash));
  }

  [Fact]
  public async Task Create_IsVisibleToTheNextReadAfterACachedRead()
  {
    // The first read is what a bearer request does on every call; a token created after it is
    // usable immediately, because a revocation that arrived within a cache TTL would not be one.
    Assert.Empty(await _store.GetAllAsync());

    var created = await _store.CreateAsync("agent", readOnly: false);

    var tokens = await _store.GetAllAsync();

    var token = Assert.Single(tokens);
    Assert.Equal(created.Token.Id, token.Id);
    Assert.Equal("agent", token.Name);
    Assert.False(token.ReadOnly);
  }

  [Fact]
  public async Task Delete_RemovesTheTokenAndSaysWhetherThereWasAnythingToRemove()
  {
    var created = await _store.CreateAsync("agent", readOnly: false);

    Assert.True(await _store.DeleteAsync(created.Token.Id));
    Assert.Empty(await _store.GetAllAsync());
    Assert.False(await _store.DeleteAsync(created.Token.Id));
  }

  [Fact]
  public async Task ReadOnly_SurvivesTheRoundTrip()
  {
    var created = await _store.CreateAsync("look-only", readOnly: true);

    var token = Assert.Single(await _store.GetAllAsync());

    Assert.True(token.ReadOnly);
    Assert.Equal(created.Token.Id, token.Id);
  }

  [Fact]
  public async Task MarkUsed_WritesOncePerGranuleRatherThanOncePerRequest()
  {
    var created = await _store.CreateAsync("agent", readOnly: false);
    var first = DateTimeOffset.UtcNow;

    await _store.MarkUsedAsync(created.Token.Id, first);
    Assert.Equal(first, Assert.Single(await _store.GetAllAsync()).LastUsed);

    // An agent polling every second must not cost a rewrite of the document per second
    await _store.MarkUsedAsync(created.Token.Id, first.AddSeconds(20));
    await _store.MarkUsedAsync(created.Token.Id, first.AddSeconds(40));

    var later = first.AddMinutes(2);

    await _store.MarkUsedAsync(created.Token.Id, later);

    Assert.Equal(later, Assert.Single(await _store.GetAllAsync()).LastUsed);

    // create + the first stamp + the stamp of the next granule, and nothing for the two calls in
    // between: that is the whole cost of an agent that used this token a hundred times a minute
    _settings.Verify(s => s.SetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
  }

  [Fact]
  public async Task MarkUsed_DoesNotFailTheRequestThatItRecords()
  {
    var created = await _store.CreateAsync("agent", readOnly: false);

    _settings
      .Setup(s => s.SetAsync(AppSettingsAgentTokenStore.StateKey, It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new InvalidOperationException("database is gone"));

    await _store.MarkUsedAsync(created.Token.Id, DateTimeOffset.UtcNow);
  }

  [Fact]
  public async Task GetAll_AnswersAsIfThereWereNoneForADocumentThatDoesNotParse()
  {
    _rows[AppSettingsAgentTokenStore.StateKey] = "{ this is not the shape we write";

    Assert.Empty(await _store.GetAllAsync());

    // and the next write replaces the document wholesale, so the feature heals by itself
    var created = await _store.CreateAsync("agent", readOnly: false);

    var token = Assert.Single(await _store.GetAllAsync());
    Assert.Equal(created.Token.Id, token.Id);
  }

  [Fact]
  public async Task Create_LabelsTheTokenForTheSettingsList()
  {
    Assert.Equal("agent", (await _store.CreateAsync(null, false)).Token.Name);
    Assert.Equal("agent", (await _store.CreateAsync("   ", false)).Token.Name);

    // A label the operator typed with a newline is still one line in the settings list
    Assert.Equal("nas script nightly", (await _store.CreateAsync("  nas\nscript\nnightly ", false)).Token.Name);

    var longName = (await _store.CreateAsync(new string('x', 200), false)).Token.Name;

    Assert.Equal(60, longName.Length);
  }
}
