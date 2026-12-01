using System.Security.Cryptography;
using System.Text;

namespace StockIndicators.Application.AgentAccess;

/// <summary>
/// Minting and checking agent secrets.
/// <para>
/// A token is high-entropy random data by construction, so a plain SHA-256 is the right digest and
/// <see cref="Auth.LocalPasswordHash"/>'s PBKDF2 would be the wrong tool: its work factor defends a
/// human password against guessing, while the only thing here has to be defended is a database dump
/// turning into a usable credential. Both comparisons go through
/// <see cref="CryptographicOperations.FixedTimeEquals"/>, hashing both sides first so a difference
/// in length cannot be read out of how long the comparison took.
/// </para>
/// </summary>
public static class AgentTokenSecret
{
  /// <summary>
  /// Recognizable head of a minted token, so one that ended up in a log line or a shell history is
  /// identifiable as this application's. It is not part of the secret's entropy and an existing
  /// value the operator wrote by hand does not need it: authentication never requires the head.
  /// </summary>
  public const string Prefix = "si_live_";

  /// <summary>30 random bytes, 40 characters base64url: the same shape the Telegram link tokens use.</summary>
  private const int SecretBytes = 30;

  private const int HintHead = 8;
  private const int HintTail = 4;

  public static string Create() =>
    Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretBytes))
      .TrimEnd('=')
      .Replace('+', '-')
      .Replace('/', '_');

  /// <summary>The digest that gets stored, base64.</summary>
  public static string Hash(string secret) => Convert.ToBase64String(Digest(secret));

  /// <summary>
  /// A display-safe form of a secret: the head (which for a minted token is the prefix) and the
  /// last characters, enough to tell two tokens apart in a list of three.
  /// </summary>
  public static string Hint(string secret) =>
    secret.Length <= HintHead + HintTail
      ? new string('*', secret.Length)
      : $"{secret[..HintHead]}...{secret[^HintTail..]}";

  /// <summary>
  /// Whether a presented secret matches a stored digest. A stored value that does not parse as our
  /// digest never matches: a corrupt row must lock the door, not degrade into a weaker comparison.
  /// </summary>
  public static bool MatchesDigest(string secret, string storedHash)
  {
    if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(storedHash))
      return false;

    byte[] expected;

    try
    {
      expected = Convert.FromBase64String(storedHash);
    }
    catch (FormatException)
    {
      return false;
    }

    return CryptographicOperations.FixedTimeEquals(Digest(secret), expected);
  }

  /// <summary>
  /// Whether two presented secrets match - the comparison of the environment's bootstrap token,
  /// which is stored as itself because the environment is where the operator wrote it.
  /// </summary>
  public static bool Matches(string secret, string other) =>
    CryptographicOperations.FixedTimeEquals(
      Encoding.UTF8.GetBytes(secret),
      Encoding.UTF8.GetBytes(other));

  private static byte[] Digest(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));
}
