using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using StockIndicators.Application.AgentAccess;
using StockIndicators.Envelope;

namespace StockIndicators.Internal;

/// <summary>
/// Throttling for machine callers, and only for them.
/// <para>
/// A browser session is one operator with one dashboard that legitimately fires a dozen requests per
/// screen, so it is not limited at all - the limiter answers "no limit" for anything that is not a
/// bearer request. Two ceilings cover the callers that are: a token's own budget, so an agent lost
/// in a retry loop cannot make the installation unavailable to the human in front of it, and a tight
/// per-address budget for requests carrying a credential that did not match, so guessing a 40
/// character secret stays theoretical rather than merely slow.
/// </para>
/// </summary>
public static class AgentAccessRateLimiting
{
  private const string BearerPrefix = "Bearer ";
  private const string BadCredentialPartition = "agent:bad-credential";
  private const int BadCredentialPermitLimit = 20;
  private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

  public static IServiceCollection AddAgentAccessRateLimiting(this IServiceCollection services, int tokenPermitLimit) =>
    services.AddRateLimiter(options =>
    {
      options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

      // The same envelope every other refusal answers with, so a throttled agent reads one shape.
      options.OnRejected = async (context, cancellationToken) =>
        await context.HttpContext.Response.WriteAsJsonAsync(
          ErrorEnvelope.Create(StatusCodes.Status429TooManyRequests, "Too many requests for this access token, slow down"),
          cancellationToken);

      options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
      {
        if (AgentPrincipal.IsAgent(context.User))
          return Partition(AgentPrincipal.TokenId(context.User) ?? "unknown", Math.Clamp(tokenPermitLimit, 1, 10_000));

        // An anonymous request with a bearer header is a credential that just failed, and that is
        // the only anonymous traffic worth a ceiling: a request with no credential of ours at all is
        // either the operator's browser or a probe of an endpoint that is open by design, and the
        // dashboard firing a dozen parallel requests per screen must stay unthrottled.
        return IsBearerRequest(context)
          ? Partition(BadCredentialPartition, BadCredentialPermitLimit)
          : RateLimitPartition.GetNoLimiter(UnlimitedPartition);
      });
    });

  private const string UnlimitedPartition = "unlimited";

  private static RateLimitPartition<string> Partition(string partitionKey, int permitLimit) =>
    RateLimitPartition.GetFixedWindowLimiter(
      partitionKey,
      _ => new FixedWindowRateLimiterOptions
      {
        PermitLimit = permitLimit,
        Window = Window,
        QueueLimit = 0,
      });

  private static bool IsBearerRequest(HttpContext context) =>
    context.Request.Headers.Authorization.ToString().StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase);
}
