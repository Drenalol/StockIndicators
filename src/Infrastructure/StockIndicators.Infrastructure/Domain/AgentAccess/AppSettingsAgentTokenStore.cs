using System.Text.Json;
using LazyCache;
using Serilog;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Application.Onboarding;

namespace StockIndicators.Infrastructure.Domain.AgentAccess;

/// <summary>
/// The machine credentials, in the shared key/value table under one jsonb document
/// (<see cref="StateKey"/>). A table of its own would be the right shape for credentials that belong
/// to many accounts; this installation has one account and a handful of tokens, so the document
/// stays on the writing side of the same store the settings guide's dismissal flag uses, and the
/// feature needs no migration of its own.
/// <para>
/// Reads are cached for <see cref="CacheTtl"/> and the cache is dropped on every write, in this
/// process, immediately: an installation is one process, so "revoked" means "revoked" rather than
/// "revoked within a TTL", while an agent authenticating a hundred times a minute costs no queries.
/// </para>
/// </summary>
public class AppSettingsAgentTokenStore : IAgentTokenStore
{
  /// <summary>The <c>AppSettings</c> row this feature owns.</summary>
  public const string StateKey = "agent.tokens";

  private const string CacheKey = "agent.tokens";
  private const int MaxNameLength = 60;
  private const string DefaultName = "agent";

  private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

  /// <summary>How coarsely "last used" is recorded; see <see cref="MarkUsedAsync"/>.</summary>
  private static readonly TimeSpan LastUsedGranularity = TimeSpan.FromMinutes(1);

  private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

  // Every mutation is a read-modify-write of one document, so two of them racing would lose one.
  // Static because the document is one per installation while the store is scoped like anything
  // else that talks to the database.
  private static readonly SemaphoreSlim MutationGate = new(1, 1);

  private readonly IAppSettingsStore _settings;
  private readonly IAppCache _cache;
  private readonly ILogger _logger;

  public AppSettingsAgentTokenStore(IAppSettingsStore settings, IAppCache cache, ILogger logger)
  {
    _settings = settings;
    _cache = cache;
    _logger = logger.ForContext<AppSettingsAgentTokenStore>();
  }

  public async Task<IReadOnlyList<AgentToken>> GetAllAsync(CancellationToken cancellationToken = default)
  {
    if (_cache.TryGetValue<List<AgentToken>>(CacheKey, out var cached) && cached is not null)
      return cached;

    var tokens = await ReadAsync(cancellationToken);

    _cache.Add(CacheKey, tokens, DateTimeOffset.UtcNow.Add(CacheTtl));

    return tokens;
  }

  public async Task<CreatedAgentToken> CreateAsync(string? name, bool readOnly, CancellationToken cancellationToken = default)
  {
    var secret = AgentTokenSecret.Create();

    var token = new AgentToken
    {
      Id = Guid.CreateVersion7().ToString("N"),
      Name = Label(name),
      SecretHash = AgentTokenSecret.Hash(secret),
      Hint = AgentTokenSecret.Hint(secret),
      ReadOnly = readOnly,
      Created = DateTimeOffset.UtcNow,
    };

    await MutateAsync(
      tokens =>
      {
        tokens.Add(token);
        return true;
      },
      cancellationToken);

    return new CreatedAgentToken(token, secret);
  }

  public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
  {
    var revoked = false;

    await MutateAsync(
      tokens =>
      {
        revoked = tokens.RemoveAll(token => token.Id == id) > 0;
        return revoked;
      },
      cancellationToken);

    return revoked;
  }

  public async Task MarkUsedAsync(string id, DateTimeOffset used, CancellationToken cancellationToken = default)
  {
    try
    {
      // Coarsened: the field answers "is this credential still in use", so an agent polling once a
      // second must not cost a rewrite of the document per second.
      if ((await GetAllAsync(cancellationToken)).FirstOrDefault(token => token.Id == id)?.LastUsed is { } cached
          && used - cached < LastUsedGranularity)
        return;

      await MutateAsync(
        tokens =>
        {
          var token = tokens.FirstOrDefault(candidate => candidate.Id == id);

          if (token is null || (token.LastUsed is { } fresh && used - fresh < LastUsedGranularity))
            return false;

          token.LastUsed = used;

          return true;
        },
        cancellationToken);
    }
    catch (Exception e)
    {
      // This runs after the credential already matched: losing the stamp may cost the operator a
      // stale "last used", it must never cost the request the token authorized.
      _logger.Warning(e, "Could not record agent token {TokenId} as used", id);
    }
  }

  private async Task<List<AgentToken>> ReadAsync(CancellationToken cancellationToken)
  {
    var json = await _settings.GetAsync(StateKey, cancellationToken);

    if (json is null)
      return [];

    try
    {
      return JsonSerializer.Deserialize<List<AgentToken>>(json, JsonOptions) ?? [];
    }
    catch (JsonException e)
    {
      // A document this build cannot read leaves no token to authenticate with, but it must not
      // take the rest of the installation with it; the next write replaces the document wholesale,
      // which is how a corrupt row heals without an operator noticing a broken settings page.
      _logger.Warning(e, "Stored agent tokens under {StateKey} do not parse, answering as if there were none", StateKey);

      return [];
    }
  }

  /// <summary>
  /// Read-modify-write of the stored document. The delegate answers whether anything changed: an
  /// unchanged answer writes nothing and keeps the cache, which is what makes the common
  /// "already revoked" and "already stamped this minute" answers free.
  /// </summary>
  private async Task MutateAsync(Func<List<AgentToken>, bool> mutate, CancellationToken cancellationToken)
  {
    await MutationGate.WaitAsync(cancellationToken);

    try
    {
      var tokens = await ReadAsync(cancellationToken);

      if (!mutate(tokens))
        return;

      await _settings.SetAsync(StateKey, JsonSerializer.Serialize(tokens, JsonOptions), cancellationToken);

      _cache.Remove(CacheKey);
    }
    finally
    {
      MutationGate.Release();
    }
  }

  private static string Label(string? name)
  {
    // The label is the operator's note to themselves: what it says is theirs, only its shape is
    // ours. A newline would break the settings list it is rendered into, so line breaks collapse.
    var trimmed = name?.ReplaceLineEndings(" ").Trim();

    if (string.IsNullOrEmpty(trimmed))
      return DefaultName;

    return trimmed.Length > MaxNameLength
      ? trimmed[..MaxNameLength].TrimEnd()
      : trimmed;
  }
}
