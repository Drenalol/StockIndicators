using StockIndicators.Application.AgentAccess;
using Xunit;

namespace StockIndicators.Indicators.Tests.AgentAccess;

public class AgentTokenSecretTests
{
  [Fact]
  public void Create_ProducesRecognizableHighEntropySecrets()
  {
    var first = AgentTokenSecret.Create();
    var second = AgentTokenSecret.Create();

    Assert.StartsWith(AgentTokenSecret.Prefix, first);
    Assert.NotEqual(first, second);

    // 30 bytes of entropy, base64url without padding: a token is guessable only by brute force
    Assert.Equal(AgentTokenSecret.Prefix.Length + 40, first.Length);
    Assert.DoesNotContain('+', first);
    Assert.DoesNotContain('/', first);
    Assert.DoesNotContain('=', first);
  }

  [Fact]
  public void Hash_IsStableAndNotTheSecret()
  {
    var secret = AgentTokenSecret.Create();

    var hash = AgentTokenSecret.Hash(secret);

    Assert.Equal(hash, AgentTokenSecret.Hash(secret));
    Assert.DoesNotContain(secret, hash);
    Assert.NotEqual(secret, hash);

    // the stored form is base64 of the digest, which is what MatchesDigest parses
    Assert.Equal(32, Convert.FromBase64String(hash).Length);
  }

  [Fact]
  public async Task Create_ProducesSecretsThatDoNotCollide()
  {
    var secrets = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(AgentTokenSecret.Create)));

    Assert.Equal(secrets.Length, secrets.Distinct().Count());
  }

  [Fact]
  public void MatchesDigest_AcceptsOnlyTheMatchingSecret()
  {
    var secret = AgentTokenSecret.Create();
    var hash = AgentTokenSecret.Hash(secret);

    Assert.True(AgentTokenSecret.MatchesDigest(secret, hash));
    Assert.False(AgentTokenSecret.MatchesDigest(AgentTokenSecret.Create(), hash));
    Assert.False(AgentTokenSecret.MatchesDigest(secret[..^1], hash));
    Assert.False(AgentTokenSecret.MatchesDigest("", hash));
    Assert.False(AgentTokenSecret.MatchesDigest(secret, ""));
  }

  [Fact]
  public void MatchesDigest_RefusesAStoredValueThatIsNotADigest()
  {
    // A corrupt row must lock the door rather than degrade into a weaker comparison
    Assert.False(AgentTokenSecret.MatchesDigest(AgentTokenSecret.Create(), "not-base64-at-all"));
    Assert.False(AgentTokenSecret.MatchesDigest(AgentTokenSecret.Create(), Convert.ToBase64String([1, 2, 3])));
  }

  [Fact]
  public void Matches_ComparesTheEnvironmentTokenToItself()
  {
    var secret = AgentTokenSecret.Create();

    Assert.True(AgentTokenSecret.Matches(secret, secret));
    Assert.False(AgentTokenSecret.Matches(secret, AgentTokenSecret.Create()));
    Assert.False(AgentTokenSecret.Matches(secret, secret.ToLowerInvariant()));
  }

  [Fact]
  public void Hint_ShowsEnoughToTellTwoTokensApartAndNotEnoughToUseOne()
  {
    var secret = AgentTokenSecret.Create();

    var hint = AgentTokenSecret.Hint(secret);

    Assert.Contains("...", hint);
    Assert.StartsWith(AgentTokenSecret.Prefix, hint);
    Assert.EndsWith(secret[^4..], hint);
    Assert.DoesNotContain(secret, hint);
  }

  [Fact]
  public void Hint_NeverLeaksAShortSecret()
  {
    // A hand-written credential is allowed: nothing in authentication requires the minted shape
    Assert.Equal("********", AgentTokenSecret.Hint("hunter2!"));
    Assert.Equal("***", AgentTokenSecret.Hint("abc"));
  }
}
